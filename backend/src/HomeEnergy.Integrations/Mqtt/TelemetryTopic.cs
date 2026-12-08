namespace HomeEnergy.Integrations.Mqtt;

/// <summary>Topic de telemetría del contrato MQTT v1: <c>energy/v1/telemetry/{hogarId}/{dispositivoId}</c>.</summary>
public static class TelemetryTopic
{
    private const string Prefix = "energy/v1/telemetry/";

    public const string SubscriptionFilter = Prefix + "+/+";

    public static bool TryParse(string topic, out string hogarId, out string dispositivoId)
    {
        hogarId = dispositivoId = string.Empty;
        if (!topic.StartsWith(Prefix, StringComparison.Ordinal))
            return false;
        var partes = topic[Prefix.Length..].Split('/');
        if (partes.Length != 2 || partes[0].Length == 0 || partes[1].Length == 0)
            return false;
        (hogarId, dispositivoId) = (partes[0], partes[1]);
        return true;
    }
}
