using System.Buffers;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Threading.Channels;
using System.Globalization;
using HomeEnergy.Modules.Automation.BusinessLogic;
using HomeEnergy.Modules.Automation.Models;
using HomeEnergy.Modules.Devices.BusinessLogic;
using HomeEnergy.Modules.Devices.Models;
using HomeEnergy.Modules.Simulation.BusinessLogic;
using HomeEnergy.Modules.Simulation.Models;
using HomeEnergy.Modules.Telemetry.BusinessLogic;
using HomeEnergy.Modules.Telemetry.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MQTTnet;
using MQTTnet.Formatter;
using MQTTnet.Protocol;

namespace HomeEnergy.Integrations.Mqtt;

/// <summary>
/// Conexión única del backend con el broker (XVI-G). Recibe telemetría (RF-09), acuses de aprovisionamiento y
/// solicitudes de inventario (RF-32), acuses y pasos de las demostraciones (RF-35) y el estado del simulador; publica
/// configuración, inventario y órdenes de demostración con QoS 1.
/// Si el broker no está o se cae, reintenta cada <see cref="MqttOptions.ReconnectDelay"/> y vuelve a suscribirse
/// (RNF-09). Un mensaje inválido se registra y se descarta.
/// </summary>
public sealed partial class MqttBus(
    IOptions<MqttOptions> options,
    IServiceScopeFactory scopes,
    EstadoSimulador estadoSimulador,
    ILogger<MqttBus> logger) : BackgroundService, IMqttConnectionState, ICanalSimulador
{
    private readonly MqttOptions _options = options.Value;

    // Lo que publica como respuesta (inventario, avance de una demostración) se procesa fuera del manejador de recepción:
    // publicar con QoS 1 dentro de él esperaría un PUBACK que el mismo ciclo de recepción tiene que procesar. Si la cola
    // se llena se descarta lo más viejo: Python repite la solicitud de inventario y los pasos sin confirmar.
    private sealed record Trabajo(string Topic, Guid MensajeId, Func<IServiceProvider, CancellationToken, Task> Accion);

    private readonly Channel<Trabajo> _trabajos =
        Channel.CreateBounded<Trabajo>(new BoundedChannelOptions(1024) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });

    private volatile IMqttClient? _client;
    private volatile bool _conectado;

    public bool Conectado { get => _conectado; private set => _conectado = value; }

    public Task PublicarConfigAsync(DeviceConfigMensaje mensaje, CancellationToken ct) => PublicarAsync(Topics.DevicesConfig, mensaje, ct);

    public Task PublicarInventarioAsync(SyncResponseMensaje mensaje, CancellationToken ct) => PublicarAsync(Topics.SyncResponse, mensaje, ct);

    public Task PublicarSimulacionAsync(SimulationConfigMensaje mensaje, CancellationToken ct) => PublicarAsync(Topics.SimulationsConfig, mensaje, ct);

    public Task PublicarComandoAsync(DeviceCommandMensaje mensaje, CancellationToken ct) =>
        PublicarAsync(Topics.DevicesCommand(mensaje.HogarId, mensaje.DispositivoId), mensaje, ct);

    private async Task PublicarAsync<T>(string topic, T mensaje, CancellationToken ct)
    {
        var client = _client;
        if (client is null || !Conectado || !client.IsConnected)
            throw new InvalidOperationException($"Sin conexión con el broker MQTT: no se publicó en {topic}.");
        var resultado = await client.PublishAsync(new MqttApplicationMessageBuilder()
            .WithTopic(topic)
            .WithPayload(JsonSerializer.SerializeToUtf8Bytes(mensaje, MedicionMensaje.JsonOptions))
            .WithContentType("application/json")
            .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
            .Build(), ct);
        if (!resultado.IsSuccess)
            throw new InvalidOperationException($"El broker rechazó la publicación en {topic}: {resultado.ReasonCode}.");
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var ca = CargarCa();
        using var client = new MqttClientFactory().CreateMqttClient();
        client.ApplicationMessageReceivedAsync += e => ProcesarAsync(e, stoppingToken);
        client.DisconnectedAsync += _ =>
        {
            if (Conectado) LogDesconectado(logger);
            Conectado = false;
            return Task.CompletedTask;
        };
        _client = client;
        var connectOptions = CrearOpciones(ca);
        var trabajos = AtenderTrabajosAsync(stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            if (!client.IsConnected)
            {
                try
                {
                    await client.ConnectAsync(connectOptions, stoppingToken);
                    var filtros = new MqttClientSubscribeOptionsBuilder();
                    foreach (var topic in Topics.Suscripciones)
                        filtros.WithTopicFilter(f => f.WithTopic(topic).WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce));
                    var suscripcion = await client.SubscribeAsync(filtros.Build(), stoppingToken);
                    if (suscripcion.Items.Any(i => i.ResultCode > MqttClientSubscribeResultCode.GrantedQoS2))
                        throw new InvalidOperationException("El broker rechazó suscripciones: " +
                            string.Join(", ", suscripcion.Items.Select(i => $"{i.TopicFilter.Topic}={i.ResultCode}")));
                    Conectado = true;
                    LogConectado(logger, _options.Host, _options.Port);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    // Conectado sin suscripciones válidas no recibe nada: se desconecta y el ciclo reintenta.
                    if (client.IsConnected)
                        await client.DisconnectAsync(new MqttClientDisconnectOptionsBuilder().Build(), CancellationToken.None);
                    Conectado = false;
                    LogReintento(logger, _options.Host, _options.Port, _options.ReconnectDelay.TotalSeconds, ex.Message);
                }
            }

            try
            {
                await Task.Delay(client.IsConnected ? TimeSpan.FromSeconds(1) : _options.ReconnectDelay, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        Conectado = false;
        _trabajos.Writer.TryComplete();
        await trabajos;
        _client = null;
        if (client.IsConnected)
            await client.DisconnectAsync(new MqttClientDisconnectOptionsBuilder().Build(), CancellationToken.None);
    }

    private async Task AtenderTrabajosAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var t in _trabajos.Reader.ReadAllAsync(stoppingToken))
            {
                try
                {
                    await EnScopeConReintentosAsync(t.Topic, t.MensajeId, t.Accion, stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    LogErrorProcesando(logger, ex, t.Topic);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private MqttClientOptions CrearOpciones(X509Certificate2? ca)
    {
        var builder = new MqttClientOptionsBuilder()
            .WithTcpServer(_options.Host, _options.Port)
            .WithClientId(_options.ClientId)
            .WithCleanStart(true)
            .WithProtocolVersion(MqttProtocolVersion.V500)
            .WithTimeout(TimeSpan.FromSeconds(10));
        if (!string.IsNullOrEmpty(_options.User))
            builder.WithCredentials(_options.User, _options.Password);
        if (_options.UseTls)
        {
            ArgumentNullException.ThrowIfNull(ca);
            builder.WithTlsOptions(tls => tls
                .UseTls()
                .WithSslProtocols(System.Security.Authentication.SslProtocols.Tls12 | System.Security.Authentication.SslProtocols.Tls13)
                .WithCertificateValidationHandler(args => MqttCertificateValidator.Validate(args.Certificate, args.SslPolicyErrors, ca)));
        }
        return builder.Build();
    }

    private X509Certificate2? CargarCa()
    {
        if (!_options.UseTls)
            return null;
        if (string.IsNullOrWhiteSpace(_options.CaFile) || !File.Exists(_options.CaFile))
            throw new InvalidOperationException(
                $"Mqtt:CaFile no apunta a un certificado de CA ('{_options.CaFile}'). Genere los certificados con infrastructure/certs/generate-dev-certs.sh.");
        return X509CertificateLoader.LoadCertificateFromFile(_options.CaFile);
    }

    private async Task ProcesarAsync(MqttApplicationMessageReceivedEventArgs e, CancellationToken stoppingToken)
    {
        var topic = e.ApplicationMessage.Topic;
        try
        {
            var payload = e.ApplicationMessage.Payload.ToArray();
            switch (topic)
            {
                case Topics.DevicesAck:
                    var acuse = Leer<DeviceAckMensaje>(payload);
                    await EnScopeConReintentosAsync<InventarioSensores>(topic, acuse.MensajeId, (s, ct) => s.ProcesarAcuseAsync(acuse, ct), stoppingToken);
                    break;
                case Topics.SyncRequest:
                    var solicitud = Leer<SyncRequestMensaje>(payload);
                    Encolar<InventarioSensores>(topic, solicitud.MensajeId, (s, ct) => s.ResponderSyncAsync(solicitud, ct));
                    break;
                case Topics.SimulationsTickAck:
                    var paso = Leer<TickAckMensaje>(payload);
                    Encolar<CoordinadorSimulaciones>(topic, paso.MensajeId, (s, ct) => s.ProcesarTickAckAsync(paso, ct));
                    break;
                case Topics.SimulationsAck:
                    var acuseSimulacion = Leer<SimulationAckMensaje>(payload);
                    await EnScopeConReintentosAsync<CoordinadorSimulaciones>(topic, acuseSimulacion.MensajeId,
                        (s, ct) => s.ProcesarAcuseAsync(acuseSimulacion, ct), stoppingToken);
                    break;
                case Topics.SimulatorStatus:
                    estadoSimulador.Actualizar(Leer<SimulatorStatusMensaje>(payload));
                    break;
                case var _ when Topics.EsCommandAck(topic, out var hogarAck, out var dispositivoAck):
                    var acuseComando = Leer<CommandAckMensaje>(payload);
                    // El tópico y el cuerpo deben coincidir: otro hogar no puede acusar órdenes ajenas.
                    if (hogarAck != acuseComando.HogarId.ToString(CultureInfo.InvariantCulture)
                        || dispositivoAck != acuseComando.DispositivoId.ToString(CultureInfo.InvariantCulture))
                    {
                        LogTopicInvalido(logger, topic);
                        return;
                    }
                    await EnScopeConReintentosAsync<ComandosService>(topic, acuseComando.MensajeId,
                        (s, ct) => s.ProcesarAcuseAsync(acuseComando, ct), stoppingToken);
                    break;
                default:
                    if (!TelemetryTopic.TryParse(topic, out var hogarId, out var dispositivoId))
                    {
                        LogTopicInvalido(logger, topic);
                        return;
                    }
                    var medicion = Leer<MedicionMensaje>(payload);
                    await EnScopeConReintentosAsync<ITelemetryService>(topic, medicion.MensajeId,
                        (s, ct) => s.ProcesarAsync(hogarId, dispositivoId, medicion, ct), stoppingToken);
                    break;
            }
        }
        catch (JsonException ex)
        {
            LogPayloadInvalido(logger, topic, ex.Message);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogErrorProcesando(logger, ex, topic);
        }
    }

    private void Encolar<TServicio>(string topic, Guid mensajeId, Func<TServicio, CancellationToken, Task> accion) where TServicio : notnull =>
        _trabajos.Writer.TryWrite(new Trabajo(topic, mensajeId, (sp, ct) => accion(sp.GetRequiredService<TServicio>(), ct)));

    private static T Leer<T>(byte[] payload) =>
        JsonSerializer.Deserialize<T>(payload, MedicionMensaje.JsonOptions) ?? throw new JsonException("payload vacío");

    /// <summary>
    /// MQTTnet confirma (PUBACK) cuando el manejador termina, así que un error transitorio (SQL Server caído un
    /// momento) se reintenta aquí antes de soltar el mensaje. El reproceso es seguro: mensajeId y operacionId deduplican.
    /// </summary>
    private Task EnScopeConReintentosAsync<TServicio>(string topic, Guid mensajeId, Func<TServicio, CancellationToken, Task> accion,
        CancellationToken stoppingToken) where TServicio : notnull =>
        EnScopeConReintentosAsync(topic, mensajeId, (sp, ct) => accion(sp.GetRequiredService<TServicio>(), ct), stoppingToken);

    private async Task EnScopeConReintentosAsync(string topic, Guid mensajeId, Func<IServiceProvider, CancellationToken, Task> accion,
        CancellationToken stoppingToken)
    {
        for (var intento = 0; ; intento++)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await accion(scope.ServiceProvider, stoppingToken);
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException && intento < EsperasReintento.Length)
            {
                LogReintentoProcesando(logger, topic, mensajeId, intento + 1, ex.Message);
                await Task.Delay(EsperasReintento[intento], stoppingToken);
            }
        }
    }

    private static readonly TimeSpan[] EsperasReintento =
        [TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2)];

    [LoggerMessage(Level = LogLevel.Warning, Message = "Error al procesar {MensajeId} de {Topic} (intento {Intento}); se reintenta: {Motivo}")]
    private static partial void LogReintentoProcesando(ILogger logger, string topic, Guid mensajeId, int intento, string motivo);

    [LoggerMessage(Level = LogLevel.Information, Message = "Conectado al broker MQTT {Host}:{Port}")]
    private static partial void LogConectado(ILogger logger, string host, int port);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Desconectado del broker MQTT; se reintentará")]
    private static partial void LogDesconectado(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Broker MQTT {Host}:{Port} no disponible; reintento en {Segundos} s ({Motivo})")]
    private static partial void LogReintento(ILogger logger, string host, int port, double segundos, string motivo);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Topic fuera del contrato descartado: {Topic}")]
    private static partial void LogTopicInvalido(ILogger logger, string topic);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Mensaje inválido en {Topic} descartado: {Motivo}")]
    private static partial void LogPayloadInvalido(ILogger logger, string topic, string motivo);

    [LoggerMessage(Level = LogLevel.Error, Message = "Error al procesar un mensaje de {Topic}")]
    private static partial void LogErrorProcesando(ILogger logger, Exception ex, string topic);
}
