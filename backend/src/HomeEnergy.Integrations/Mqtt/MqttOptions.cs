namespace HomeEnergy.Integrations.Mqtt;

/// <summary>Conexión del backend al broker (sección <c>Mqtt</c> de la configuración o variables MQTT_*).</summary>
public sealed class MqttOptions
{
    public const string Section = "Mqtt";

    public string Host { get; set; } = "localhost";
    public int Port { get; set; } = 8883;
    public string? User { get; set; }
    public string? Password { get; set; }

    /// <summary>Ruta del certificado de la CA local que firma el certificado del broker.</summary>
    public string? CaFile { get; set; }

    /// <summary>TLS obligatorio; solo las pruebas del listener lo desactivan.</summary>
    public bool UseTls { get; set; } = true;

    public string ClientId { get; set; } = "backend-" + Environment.MachineName.ToLowerInvariant();
    public TimeSpan ReconnectDelay { get; set; } = TimeSpan.FromSeconds(5);
}
