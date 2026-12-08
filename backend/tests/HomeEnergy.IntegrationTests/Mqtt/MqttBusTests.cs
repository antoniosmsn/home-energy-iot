using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using HomeEnergy.Integrations.Mqtt;
using HomeEnergy.Modules.Devices.BusinessLogic;
using HomeEnergy.Modules.Devices.Models;
using HomeEnergy.Modules.Devices.Repositories;
using HomeEnergy.Modules.Simulation.BusinessLogic;
using HomeEnergy.Modules.Simulation.Models;
using HomeEnergy.Modules.Simulation.Repositories;
using HomeEnergy.Modules.Telemetry.BusinessLogic;
using HomeEnergy.Modules.Telemetry.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MQTTnet;
using MQTTnet.Protocol;

namespace HomeEnergy.IntegrationTests.Mqtt;

/// <summary>
/// Bus MQTT del backend: una conexión con varias suscripciones y publicación QoS 1 (RF-09, RF-32, RNF-09 reconexión
/// cada 5 s, RNF-15; XVI-G).
/// </summary>
public sealed class MqttBusTests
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

    private sealed class FakeOperaciones : IOperacionSensorRepository
    {
        public ConcurrentQueue<(Guid OperacionId, int DispositivoId, long Revision, string Resultado)> Acuses { get; } = new();

        public Task<IReadOnlyList<OperacionSensor>> PorEnviarAsync(DateTime ahoraUtc, int reintentoSegundos, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<OperacionSensor>>([]);

        public Task<IReadOnlyList<CambioSensorOperacion>> VencerAsync(DateTime ahoraUtc, int plazoSegundos, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<CambioSensorOperacion>>([]);

        public Task<AcuseOperacion> AcuseAsync(Guid operacionId, int dispositivoId, long revision, string resultado, string? error, DateTime ahoraUtc, CancellationToken ct)
        {
            Acuses.Enqueue((operacionId, dispositivoId, revision, resultado));
            return Task.FromResult(new AcuseOperacion("CONFIRMADA", null, null, null, null, null));
        }

        public Task<IReadOnlyList<OperacionSensor>> InventarioAsync(CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<OperacionSensor>>(
                [new OperacionSensor(null, 1, 7, 4, "upsert", 47m, 10m, "19:00-23:00", "normal", null, false, false, 0)]);
    }

    private sealed class SinAvisos : IConsumoNotifier
    {
        public Task ConsumoActualizadoAsync(int hogarId, Guid? sesionSimulacionId, ConsumoActualizadoEvento evento, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task EstadoSensorCambiadoAsync(int hogarId, Guid? sesionSimulacionId, EstadoSensorEvento evento, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task ComandoCambiadoAsync(int hogarId, Guid? sesionSimulacionId, HomeEnergy.Modules.Automation.Models.ComandoEvento evento, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task AlertaCreadaAsync(int hogarId, Guid? sesionSimulacionId, HomeEnergy.Modules.Alerts.Models.AlertaEvento evento, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    /// <summary>Base de demostraciones falsa: todo paso declarado queda confirmado.</summary>
    private sealed class FakeSimulaciones : ISimulacionRepository, INotificadorSimulacion
    {
        public ConcurrentQueue<(Guid Sesion, long Tick, int Muestras)> Pasos { get; } = new();

        public Task<ProgresoSimulacion> TickAckAsync(Guid id, long tick, DateTime instanteVirtualUtc, int muestras, DateTime ahoraUtc, CancellationToken ct)
        {
            Pasos.Enqueue((id, tick, muestras));
            return Task.FromResult(new ProgresoSimulacion("OK", id, 1, "activa", tick, instanteVirtualUtc, null));
        }

        public Task<string> CrearAsync(Guid id, int hogarId, IReadOnlyList<int> dispositivos, short velocidad, DateTime inicioVirtualUtc, DateTime ahoraUtc, CancellationToken ct) => Task.FromResult("OK");
        public Task<SesionSimulacion?> ObtenerAsync(int hogarId, Guid id, CancellationToken ct) => Task.FromResult<SesionSimulacion?>(null);
        public Task<SesionSimulacion?> ActivaAsync(int hogarId, CancellationToken ct) => Task.FromResult<SesionSimulacion?>(null);
        public Task<IReadOnlyList<SesionSimulacion>> ActivasAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<SesionSimulacion>>([]);
        public Task<IReadOnlyList<DispositivoSesion>> DispositivosAsync(Guid id, CancellationToken ct) => Task.FromResult<IReadOnlyList<DispositivoSesion>>([]);
        public Task<string> DetenerAsync(int hogarId, Guid id, DateTime ahoraUtc, CancellationToken ct) => Task.FromResult("OK");
        public Task<string> EliminarAsync(int hogarId, Guid id, CancellationToken ct) => Task.FromResult("OK");
        public Task<IReadOnlyList<ProgresoSimulacion>> AvanzarAsync(DateTime ahoraUtc, int plazoSegundos, CancellationToken ct) => Task.FromResult<IReadOnlyList<ProgresoSimulacion>>([]);
        public Task<IReadOnlyList<OperacionSimulacion>> PorEnviarAsync(DateTime ahoraUtc, int reintentoSegundos, CancellationToken ct) => Task.FromResult<IReadOnlyList<OperacionSimulacion>>([]);
        public Task<AcuseSimulacion> AcuseAsync(Guid operacionId, Guid sesionSimulacionId, string resultado, DateTime ahoraUtc, CancellationToken ct) => Task.FromResult(new AcuseSimulacion("IGNORADO", null, null));
        public Task EstadoSimulacionAsync(int hogarId, EstadoSimulacionEvento evento, CancellationToken ct) => Task.CompletedTask;
    }

    private sealed record Bus(MqttBus Instancia, FakeOperaciones Operaciones, EstadoSimulador Simulador, FakeSimulaciones Simulaciones);

    private static Bus CrearBus(int port, ITelemetryService service)
    {
        var operaciones = new FakeOperaciones();
        var simulaciones = new FakeSimulaciones();
        var services = new ServiceCollection()
            .AddSingleton<ISimulacionRepository>(simulaciones)
            .AddSingleton<INotificadorSimulacion>(simulaciones)
            .AddSingleton<AvisosSimulacion>()
            .AddSingleton<ILogger<CoordinadorSimulaciones>>(NullLogger<CoordinadorSimulaciones>.Instance)
            .AddScoped<CoordinadorSimulaciones>()
            .AddSingleton(service)
            .AddSingleton<IOperacionSensorRepository>(operaciones)
            .AddSingleton<IConsumoNotifier, SinAvisos>()
            .AddSingleton(TimeProvider.System)
            .AddSingleton<ILogger<InventarioSensores>>(NullLogger<InventarioSensores>.Instance)
            .AddSingleton<EstadoSimulador>()
            .AddSingleton(Options.Create(new MqttOptions
            {
                Host = "localhost",
                Port = port,
                UseTls = false,
                ClientId = "test-" + Guid.NewGuid().ToString("N"),
                ReconnectDelay = TimeSpan.FromSeconds(5),
            }))
            .AddSingleton<ILogger<MqttBus>>(NullLogger<MqttBus>.Instance)
            .AddSingleton<MqttBus>()
            .AddSingleton<ICanalSimulador>(sp => sp.GetRequiredService<MqttBus>())
            .AddScoped<InventarioSensores>()
            .BuildServiceProvider();
        return new Bus(services.GetRequiredService<MqttBus>(), operaciones, services.GetRequiredService<EstadoSimulador>(), simulaciones);
    }

    private static (Bus Bus, RecordingTelemetryService Service) CrearBus(int port)
    {
        var service = new RecordingTelemetryService();
        return (CrearBus(port, service), service);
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

    private static async Task PublicarAsync(int port, string topic, string payload, bool retener = false)
    {
        using var client = new MqttClientFactory().CreateMqttClient();
        await client.ConnectAsync(new MqttClientOptionsBuilder().WithTcpServer("localhost", port)
            .WithProtocolVersion(MQTTnet.Formatter.MqttProtocolVersion.V500).Build());
        await client.PublishAsync(new MqttApplicationMessageBuilder().WithTopic(topic).WithRetainFlag(retener)
            .WithPayload(Encoding.UTF8.GetBytes(payload)).WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce).Build());
        await client.DisconnectAsync();
    }

    /// <summary>Cliente que simula a Python escuchando un topic del backend.</summary>
    private static async Task<(IMqttClient Client, ConcurrentQueue<string> Recibidos)> EscucharAsync(int port, string topic)
    {
        var recibidos = new ConcurrentQueue<string>();
        var client = new MqttClientFactory().CreateMqttClient();
        client.ApplicationMessageReceivedAsync += e =>
        {
            recibidos.Enqueue(Encoding.UTF8.GetString(e.ApplicationMessage.Payload));
            return Task.CompletedTask;
        };
        await client.ConnectAsync(new MqttClientOptionsBuilder().WithTcpServer("localhost", port)
            .WithProtocolVersion(MQTTnet.Formatter.MqttProtocolVersion.V500).Build());
        await client.SubscribeAsync(topic, MqttQualityOfServiceLevel.AtLeastOnce);
        return (client, recibidos);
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
    public async Task Bus_recibe_telemetria_y_llama_al_servicio()
    {
        await using var broker = new MosquittoTestBroker();
        await broker.StartAsync();
        var (bus, service) = CrearBus(broker.Port);
        await bus.Instancia.StartAsync(CancellationToken.None);
        try
        {
            await EsperarAsync(() => bus.Instancia.Conectado, TimeSpan.FromSeconds(15));
            var id = Guid.NewGuid();

            await PublicarAsync(broker.Port, "energy/v1/telemetry/1/1", Payload(id));

            await EsperarAsync(() => !service.Recibidos.IsEmpty, TimeSpan.FromSeconds(10));
            var (hogar, dispositivo, mensaje) = Assert.Single(service.Recibidos);
            Assert.Equal(("1", "1", id), (hogar, dispositivo, mensaje.MensajeId));
        }
        finally
        {
            await bus.Instancia.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task Bus_json_malformado_no_detiene_el_bus()
    {
        await using var broker = new MosquittoTestBroker();
        await broker.StartAsync();
        var (bus, service) = CrearBus(broker.Port);
        await bus.Instancia.StartAsync(CancellationToken.None);
        try
        {
            await EsperarAsync(() => bus.Instancia.Conectado, TimeSpan.FromSeconds(15));
            var id = Guid.NewGuid();

            await PublicarAsync(broker.Port, "energy/v1/telemetry/1/1", "{esto no es json");
            await PublicarAsync(broker.Port, "energy/v1/telemetry/1/1", """{"schemaVersion":1}""");
            await PublicarAsync(broker.Port, "energy/v1/telemetry/1/1/extra", Payload(Guid.NewGuid()));
            await PublicarAsync(broker.Port, "energy/v1/devices/ack", "{no");
            await PublicarAsync(broker.Port, "energy/v1/telemetry/1/1", Payload(id));

            await EsperarAsync(() => !service.Recibidos.IsEmpty, TimeSpan.FromSeconds(10));
            Assert.Equal(id, Assert.Single(service.Recibidos).Mensaje.MensajeId);
            Assert.True(bus.Instancia.Conectado);
        }
        finally
        {
            await bus.Instancia.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task Bus_broker_caido_al_inicio_reintenta_cada_5s_y_conecta_al_levantar()
    {
        var port = MosquittoTestBroker.FreePort();
        var (bus, service) = CrearBus(port);
        await bus.Instancia.StartAsync(CancellationToken.None); // el broker aún no existe: no debe fallar
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);
            Assert.False(bus.Instancia.Conectado);

            await using var broker = new MosquittoTestBroker(port);
            await broker.StartAsync();

            // RNF-09: reintento cada 5 s; nuevas mediciones registradas en un máximo de 30 s.
            await EsperarAsync(() => bus.Instancia.Conectado, TimeSpan.FromSeconds(30));
            await PublicarAsync(port, "energy/v1/telemetry/1/1", Payload(Guid.NewGuid()));
            await EsperarAsync(() => !service.Recibidos.IsEmpty, TimeSpan.FromSeconds(10));
        }
        finally
        {
            await bus.Instancia.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task MqttBus_reconecta_y_resuscribe()
    {
        var port = MosquittoTestBroker.FreePort();
        var (bus, service) = CrearBus(port);
        var primero = new MosquittoTestBroker(port);
        await primero.StartAsync();
        await bus.Instancia.StartAsync(CancellationToken.None);
        try
        {
            await EsperarAsync(() => bus.Instancia.Conectado, TimeSpan.FromSeconds(15));
            await primero.DisposeAsync();
            await EsperarAsync(() => !bus.Instancia.Conectado, TimeSpan.FromSeconds(15));

            await using var segundo = new MosquittoTestBroker(port);
            await segundo.StartAsync();
            await EsperarAsync(() => bus.Instancia.Conectado, TimeSpan.FromSeconds(30));

            // Sesión limpia: sin resuscribir, el broker nuevo no entregaría nada.
            await PublicarAsync(port, "energy/v1/telemetry/1/1", Payload(Guid.NewGuid()));
            await EsperarAsync(() => !service.Recibidos.IsEmpty, TimeSpan.FromSeconds(10));
        }
        finally
        {
            await bus.Instancia.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task Bus_error_transitorio_al_procesar_reintenta_y_no_pierde_el_mensaje()
    {
        await using var broker = new MosquittoTestBroker();
        await broker.StartAsync();
        var service = new FallaTransitoriaTelemetryService(fallos: 2);
        var bus = CrearBus(broker.Port, service);
        await bus.Instancia.StartAsync(CancellationToken.None);
        try
        {
            await EsperarAsync(() => bus.Instancia.Conectado, TimeSpan.FromSeconds(15));
            var id = Guid.NewGuid();

            await PublicarAsync(broker.Port, "energy/v1/telemetry/1/1", Payload(id));

            await EsperarAsync(() => !service.Aceptados.IsEmpty, TimeSpan.FromSeconds(15));
            Assert.Equal(id, Assert.Single(service.Aceptados));
        }
        finally
        {
            await bus.Instancia.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task Acuse_en_devices_ack_llega_al_inventario()
    {
        await using var broker = new MosquittoTestBroker();
        await broker.StartAsync();
        var (bus, _) = CrearBus(broker.Port);
        await bus.Instancia.StartAsync(CancellationToken.None);
        try
        {
            await EsperarAsync(() => bus.Instancia.Conectado, TimeSpan.FromSeconds(15));
            var op = Guid.NewGuid();

            await PublicarAsync(broker.Port, "energy/v1/devices/ack", JsonSerializer.Serialize(new
            {
                schemaVersion = 1, mensajeId = Guid.NewGuid(), operacionId = op, dispositivoId = 7, revision = 2,
                resultado = "applied", enviadoUtc = "2026-12-08T18:00:00Z",
            }));

            await EsperarAsync(() => !bus.Operaciones.Acuses.IsEmpty, TimeSpan.FromSeconds(10));
            Assert.Equal((op, 7, 2L, "applied"), Assert.Single(bus.Operaciones.Acuses));
        }
        finally
        {
            await bus.Instancia.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task Sync_request_publica_la_instantanea_en_sync_response()
    {
        await using var broker = new MosquittoTestBroker();
        await broker.StartAsync();
        var (bus, _) = CrearBus(broker.Port);
        await bus.Instancia.StartAsync(CancellationToken.None);
        var (python, respuestas) = await EscucharAsync(broker.Port, "energy/v1/devices/sync/response");
        try
        {
            await EsperarAsync(() => bus.Instancia.Conectado, TimeSpan.FromSeconds(15));
            var solicitud = Guid.NewGuid();

            await PublicarAsync(broker.Port, "energy/v1/devices/sync/request", JsonSerializer.Serialize(new
            {
                schemaVersion = 1, mensajeId = Guid.NewGuid(), solicitudId = solicitud, enviadoUtc = "2026-12-08T18:00:00Z",
            }));

            await EsperarAsync(() => !respuestas.IsEmpty, TimeSpan.FromSeconds(10));
            using var json = JsonDocument.Parse(Assert.Single(respuestas));
            Assert.Equal(solicitud, json.RootElement.GetProperty("solicitudId").GetGuid());
            var device = Assert.Single(json.RootElement.GetProperty("devices").EnumerateArray());
            Assert.Equal((7, 4L, "19:00-23:00"), (device.GetProperty("dispositivoId").GetInt32(), device.GetProperty("revision").GetInt64(),
                device.GetProperty("config").GetProperty("periodosUso")[0].GetString()));
            Assert.EndsWith("Z", json.RootElement.GetProperty("enviadoUtc").GetString());
        }
        finally
        {
            python.Dispose();
            await bus.Instancia.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task Tick_ack_llega_al_coordinador_y_el_avance_sale_por_simulations_config()
    {
        await using var broker = new MosquittoTestBroker();
        await broker.StartAsync();
        var (bus, _) = CrearBus(broker.Port);
        await bus.Instancia.StartAsync(CancellationToken.None);
        var (python, ordenes) = await EscucharAsync(broker.Port, "energy/v1/simulations/config");
        try
        {
            await EsperarAsync(() => bus.Instancia.Conectado, TimeSpan.FromSeconds(15));
            var sesion = Guid.NewGuid();

            await PublicarAsync(broker.Port, "energy/v1/simulations/tick-ack", JsonSerializer.Serialize(new
            {
                schemaVersion = 1, mensajeId = Guid.NewGuid(), sesionSimulacionId = sesion, tick = 3, instanteVirtualUtc = "2026-12-07T06:00:15Z",
                estado = "activa", comandosPendientes = 0, muestras = 2, enviadoUtc = "2026-12-08T18:00:00Z",
            }));

            await EsperarAsync(() => !ordenes.IsEmpty, TimeSpan.FromSeconds(10));
            Assert.Equal((sesion, 3L, 2), Assert.Single(bus.Simulaciones.Pasos));
            using var json = JsonDocument.Parse(Assert.Single(ordenes));
            Assert.Equal(("avance", sesion, 3L), (json.RootElement.GetProperty("accion").GetString(),
                json.RootElement.GetProperty("sesionSimulacionId").GetGuid(), json.RootElement.GetProperty("tickConfirmado").GetInt64()));
        }
        finally
        {
            python.Dispose();
            await bus.Instancia.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task PublicarConfig_publica_en_devices_config()
    {
        await using var broker = new MosquittoTestBroker();
        await broker.StartAsync();
        var (bus, _) = CrearBus(broker.Port);
        await bus.Instancia.StartAsync(CancellationToken.None);
        var (python, configs) = await EscucharAsync(broker.Port, "energy/v1/devices/config");
        try
        {
            await EsperarAsync(() => bus.Instancia.Conectado, TimeSpan.FromSeconds(15));
            var op = Guid.NewGuid();

            await bus.Instancia.PublicarConfigAsync(new DeviceConfigMensaje(1, Guid.NewGuid(), op, 1, 7, 3, "delete", null,
                new DateTime(2026, 12, 8, 18, 0, 0, DateTimeKind.Utc)), CancellationToken.None);

            await EsperarAsync(() => !configs.IsEmpty, TimeSpan.FromSeconds(10));
            using var json = JsonDocument.Parse(Assert.Single(configs));
            Assert.Equal((op, "delete", JsonValueKind.Null), (json.RootElement.GetProperty("operacionId").GetGuid(),
                json.RootElement.GetProperty("accion").GetString(), json.RootElement.GetProperty("config").ValueKind));
        }
        finally
        {
            python.Dispose();
            await bus.Instancia.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task PublicarConfig_sin_broker_falla_para_que_se_reintente()
    {
        var (bus, _) = CrearBus(MosquittoTestBroker.FreePort());

        await Assert.ThrowsAsync<InvalidOperationException>(() => bus.Instancia.PublicarConfigAsync(
            new DeviceConfigMensaje(1, Guid.NewGuid(), Guid.NewGuid(), 1, 7, 3, "delete", null, DateTime.UtcNow), CancellationToken.None));
    }

    [Fact]
    public async Task Estado_retenido_del_simulador_queda_disponible_para_la_salud()
    {
        await using var broker = new MosquittoTestBroker();
        await broker.StartAsync();
        await PublicarAsync(broker.Port, "energy/v1/simulator/status", JsonSerializer.Serialize(new
        {
            schemaVersion = 1, mensajeId = Guid.NewGuid(), instanciasActivas = 3, contextosActivos = 1, estado = "online",
            enviadoUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ"),
        }), retener: true);
        var (bus, _) = CrearBus(broker.Port);
        await bus.Instancia.StartAsync(CancellationToken.None);
        try
        {
            await EsperarAsync(() => bus.Simulador.Describir().Estado == "disponible", TimeSpan.FromSeconds(15));
            Assert.Equal(3, bus.Simulador.Describir().InstanciasActivas);
        }
        finally
        {
            await bus.Instancia.StopAsync(CancellationToken.None);
        }
    }
}
