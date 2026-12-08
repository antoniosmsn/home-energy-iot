using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using HomeEnergy.Integrations.Mqtt;
using HomeEnergy.Modules.Telemetry.BusinessLogic;
using HomeEnergy.Modules.Telemetry.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MQTTnet;
using MQTTnet.Protocol;

namespace HomeEnergy.IntegrationTests.Mqtt;

/// <summary>Listener MQTT del backend (RF-09 recepción, RNF-09 reconexión cada 5 s).</summary>
public sealed class MqttTelemetryListenerTests
{
    private sealed class RecordingTelemetryService : ITelemetryService
    {
        public ConcurrentQueue<(string Hogar, string Dispositivo, MedicionMensaje Mensaje)> Recibidos { get; } = new();

        public Task<ResultadoMedicion> ProcesarAsync(string topicHogarId, string topicDispositivoId, MedicionMensaje mensaje, CancellationToken cancellationToken)
        {
            Recibidos.Enqueue((topicHogarId, topicDispositivoId, mensaje));
            return Task.FromResult<ResultadoMedicion>(new ResultadoMedicion.Aceptada(1));
        }
    }

    /// <summary>Falla las primeras <paramref name="fallos"/> veces, como SQL Server caído por un momento.</summary>
    private sealed class FallaTransitoriaTelemetryService(int fallos) : ITelemetryService
    {
        private int _llamadas;
        public ConcurrentQueue<Guid> Aceptados { get; } = new();

        public Task<ResultadoMedicion> ProcesarAsync(string topicHogarId, string topicDispositivoId, MedicionMensaje mensaje, CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref _llamadas) <= fallos)
                throw new InvalidOperationException("SQL no disponible");
            Aceptados.Enqueue(mensaje.MensajeId);
            return Task.FromResult<ResultadoMedicion>(new ResultadoMedicion.Aceptada(1));
        }
    }

    private static (MqttTelemetryListener Listener, RecordingTelemetryService Service) CrearListener(int port)
    {
        var service = new RecordingTelemetryService();
        return (CrearListener(port, service), service);
    }

    private static MqttTelemetryListener CrearListener(int port, ITelemetryService service)
    {
        var provider = new ServiceCollection().AddSingleton<ITelemetryService>(service).BuildServiceProvider();
        var options = Options.Create(new MqttOptions
        {
            Host = "localhost",
            Port = port,
            UseTls = false,
            ClientId = "test-" + Guid.NewGuid().ToString("N"),
            ReconnectDelay = TimeSpan.FromSeconds(5),
        });
        return new MqttTelemetryListener(options, provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<MqttTelemetryListener>.Instance);
    }

    private static string Payload(Guid mensajeId) => JsonSerializer.Serialize(new
    {
        schemaVersion = 1,
        mensajeId,
        hogarId = 1,
        dispositivoId = 1,
        sesionSimulacionId = (Guid?)null,
        revision = 1,
        instanteUtc = "2026-12-07T18:00:00Z",
        potenciaW = 1000,
        enviadoUtc = "2026-12-07T18:00:00Z",
    });

    private static async Task PublicarAsync(int port, string topic, string payload)
    {
        using var client = new MqttClientFactory().CreateMqttClient();
        await client.ConnectAsync(new MqttClientOptionsBuilder().WithTcpServer("localhost", port)
            .WithProtocolVersion(MQTTnet.Formatter.MqttProtocolVersion.V500).Build());
        await client.PublishAsync(new MqttApplicationMessageBuilder().WithTopic(topic)
            .WithPayload(Encoding.UTF8.GetBytes(payload)).WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce).Build());
        await client.DisconnectAsync();
    }

    private static async Task EsperarAsync(Func<bool> condicion, TimeSpan limite)
    {
        var fin = DateTime.UtcNow + limite;
        while (!condicion())
        {
            if (DateTime.UtcNow > fin) throw new TimeoutException($"La condición no se cumplió en {limite}.");
            await Task.Delay(100);
        }
    }

    [Fact]
    public async Task Listener_recibe_mensaje_y_llama_al_servicio()
    {
        await using var broker = new MosquittoTestBroker();
        await broker.StartAsync();
        var (listener, service) = CrearListener(broker.Port);
        await listener.StartAsync(CancellationToken.None);
        try
        {
            await EsperarAsync(() => listener.Conectado, TimeSpan.FromSeconds(15));
            var id = Guid.NewGuid();

            await PublicarAsync(broker.Port, "energy/v1/telemetry/1/1", Payload(id));

            await EsperarAsync(() => !service.Recibidos.IsEmpty, TimeSpan.FromSeconds(10));
            var (hogar, dispositivo, mensaje) = Assert.Single(service.Recibidos);
            Assert.Equal(("1", "1", id), (hogar, dispositivo, mensaje.MensajeId));
        }
        finally
        {
            await listener.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task Listener_json_malformado_no_detiene_el_listener()
    {
        await using var broker = new MosquittoTestBroker();
        await broker.StartAsync();
        var (listener, service) = CrearListener(broker.Port);
        await listener.StartAsync(CancellationToken.None);
        try
        {
            await EsperarAsync(() => listener.Conectado, TimeSpan.FromSeconds(15));
            var id = Guid.NewGuid();

            await PublicarAsync(broker.Port, "energy/v1/telemetry/1/1", "{esto no es json");
            await PublicarAsync(broker.Port, "energy/v1/telemetry/1/1", """{"schemaVersion":1}""");
            await PublicarAsync(broker.Port, "energy/v1/telemetry/1/1/extra", Payload(Guid.NewGuid()));
            await PublicarAsync(broker.Port, "energy/v1/telemetry/1/1", Payload(id));

            await EsperarAsync(() => !service.Recibidos.IsEmpty, TimeSpan.FromSeconds(10));
            Assert.Equal(id, Assert.Single(service.Recibidos).Mensaje.MensajeId);
            Assert.True(listener.Conectado);
        }
        finally
        {
            await listener.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task Listener_broker_caido_al_inicio_reintenta_cada_5s_y_conecta_al_levantar()
    {
        var port = MosquittoTestBroker.FreePort();
        var (listener, service) = CrearListener(port);
        await listener.StartAsync(CancellationToken.None); // el broker aún no existe: no debe fallar
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);
            Assert.False(listener.Conectado);

            await using var broker = new MosquittoTestBroker(port);
            await broker.StartAsync();

            // RNF-09: reintento cada 5 s; nuevas mediciones registradas en un máximo de 30 s.
            await EsperarAsync(() => listener.Conectado, TimeSpan.FromSeconds(30));
            var id = Guid.NewGuid();
            await PublicarAsync(port, "energy/v1/telemetry/1/1", Payload(id));
            await EsperarAsync(() => !service.Recibidos.IsEmpty, TimeSpan.FromSeconds(10));
        }
        finally
        {
            await listener.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task Listener_error_transitorio_al_procesar_reintenta_y_no_pierde_el_mensaje()
    {
        await using var broker = new MosquittoTestBroker();
        await broker.StartAsync();
        var service = new FallaTransitoriaTelemetryService(fallos: 2);
        var listener = CrearListener(broker.Port, service);
        await listener.StartAsync(CancellationToken.None);
        try
        {
            await EsperarAsync(() => listener.Conectado, TimeSpan.FromSeconds(15));
            var id = Guid.NewGuid();

            await PublicarAsync(broker.Port, "energy/v1/telemetry/1/1", Payload(id));

            await EsperarAsync(() => !service.Aceptados.IsEmpty, TimeSpan.FromSeconds(15));
            Assert.Equal(id, Assert.Single(service.Aceptados));
        }
        finally
        {
            await listener.StopAsync(CancellationToken.None);
        }
    }
}
