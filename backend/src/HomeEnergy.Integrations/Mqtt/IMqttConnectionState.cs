namespace HomeEnergy.Integrations.Mqtt;

/// <summary>Estado de la conexión del backend con el broker, para el endpoint de salud.</summary>
public interface IMqttConnectionState
{
    bool Conectado { get; }
}
