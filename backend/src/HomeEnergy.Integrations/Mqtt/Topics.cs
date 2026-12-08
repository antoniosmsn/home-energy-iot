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

    /// <summary>Suscripciones del backend, todas con QoS 1.</summary>
    public static readonly string[] Suscripciones = [TelemetryTopic.SubscriptionFilter, DevicesAck, SyncRequest, SimulatorStatus, SimulationsAck, SimulationsTickAck];
}
