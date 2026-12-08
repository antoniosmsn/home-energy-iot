namespace HomeEnergy.Integrations.Mqtt;

/// <summary>Topics del contrato MQTT v1 que usa el backend (XVI-G-1; ACL en infrastructure/mosquitto/acl).</summary>
public static class Topics
{
    public const string DevicesConfig = "energy/v1/devices/config";
    public const string DevicesAck = "energy/v1/devices/ack";
    public const string SyncRequest = "energy/v1/devices/sync/request";
    public const string SyncResponse = "energy/v1/devices/sync/response";
    public const string SimulatorStatus = "energy/v1/simulator/status";
    public const string SimulationsConfig = "energy/v1/simulations/config";
    public const string SimulationsAck = "energy/v1/simulations/ack";
    public const string SimulationsTickAck = "energy/v1/simulations/tick-ack";
    private const string CommandPrefix = "energy/v1/devices/command/";
    private const string CommandAckPrefix = "energy/v1/devices/command-ack/";
    public const string CommandAckFilter = CommandAckPrefix + "+/+";

    /// <summary>Orden a un dispositivo (XVI-G-4).</summary>
    public static string DevicesCommand(int hogarId, int dispositivoId) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{CommandPrefix}{hogarId}/{dispositivoId}");

    /// <summary>¿Es un acuse de orden <c>energy/v1/devices/command-ack/{hogarId}/{dispositivoId}</c>? Devuelve los segmentos.</summary>
    public static bool EsCommandAck(string topic, out string hogarId, out string dispositivoId)
    {
        hogarId = dispositivoId = string.Empty;
        if (!topic.StartsWith(CommandAckPrefix, StringComparison.Ordinal))
            return false;
        var partes = topic[CommandAckPrefix.Length..].Split('/');
        if (partes.Length != 2 || partes[0].Length == 0 || partes[1].Length == 0)
            return false;
        (hogarId, dispositivoId) = (partes[0], partes[1]);
        return true;
    }

    /// <summary>Suscripciones del backend, todas con QoS 1.</summary>
    public static readonly string[] Suscripciones = [TelemetryTopic.SubscriptionFilter, DevicesAck, SyncRequest, SimulatorStatus, SimulationsAck, SimulationsTickAck, CommandAckFilter];
}
