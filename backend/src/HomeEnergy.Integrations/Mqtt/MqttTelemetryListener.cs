using System.Buffers;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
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
/// Suscriptor de telemetría del backend (RF-09): se conecta al broker, se suscribe con QoS 1 y entrega cada
/// mensaje válido a <see cref="ITelemetryService"/>. Si el broker no está o se cae, reintenta cada
/// <see cref="MqttOptions.ReconnectDelay"/> (RNF-09). Un mensaje inválido se registra y se descarta.
/// </summary>
public sealed partial class MqttTelemetryListener(
    IOptions<MqttOptions> options,
    IServiceScopeFactory scopes,
    ILogger<MqttTelemetryListener> logger) : BackgroundService, IMqttConnectionState
{
    private readonly MqttOptions _options = options.Value;

    private volatile bool _conectado;

    public bool Conectado { get => _conectado; private set => _conectado = value; }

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
        var connectOptions = CrearOpciones(ca);

        while (!stoppingToken.IsCancellationRequested)
        {
            if (!client.IsConnected)
            {
                try
                {
                    await client.ConnectAsync(connectOptions, stoppingToken);
                    var suscripcion = await client.SubscribeAsync(new MqttClientSubscribeOptionsBuilder()
                        .WithTopicFilter(f => f.WithTopic(TelemetryTopic.SubscriptionFilter)
                            .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce))
                        .Build(), stoppingToken);
                    if (suscripcion.Items.Any(i => i.ResultCode > MqttClientSubscribeResultCode.GrantedQoS2))
                        throw new InvalidOperationException(
                            $"El broker rechazó la suscripción a {TelemetryTopic.SubscriptionFilter}: " +
                            string.Join(", ", suscripcion.Items.Select(i => i.ResultCode)));
                    Conectado = true;
                    LogConectado(logger, _options.Host, _options.Port);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    // Conectado sin una suscripción válida no recibe nada: se desconecta y el ciclo reintenta.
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
        if (client.IsConnected)
            await client.DisconnectAsync(new MqttClientDisconnectOptionsBuilder().Build(), CancellationToken.None);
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
            if (!TelemetryTopic.TryParse(topic, out var hogarId, out var dispositivoId))
            {
                LogTopicInvalido(logger, topic);
                return;
            }

            var mensaje = JsonSerializer.Deserialize<MedicionMensaje>(e.ApplicationMessage.Payload.ToArray(), MedicionMensaje.JsonOptions);
            if (mensaje is null)
            {
                LogPayloadInvalido(logger, topic, "payload vacío");
                return;
            }

            await ProcesarConReintentosAsync(topic, hogarId, dispositivoId, mensaje, stoppingToken);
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

    /// <summary>
    /// MQTTnet confirma (PUBACK) cuando el manejador termina, así que un error transitorio (SQL Server caído un
    /// momento) se reintenta aquí antes de soltar el mensaje. El reproceso es seguro: el mensajeId deduplica.
    /// </summary>
    private async Task ProcesarConReintentosAsync(string topic, string hogarId, string dispositivoId, MedicionMensaje mensaje, CancellationToken stoppingToken)
    {
        for (var intento = 0; ; intento++)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var service = scope.ServiceProvider.GetRequiredService<ITelemetryService>();
                await service.ProcesarAsync(hogarId, dispositivoId, mensaje, stoppingToken);
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException && intento < EsperasReintento.Length)
            {
                LogReintentoProcesando(logger, topic, mensaje.MensajeId, intento + 1, ex.Message);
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
