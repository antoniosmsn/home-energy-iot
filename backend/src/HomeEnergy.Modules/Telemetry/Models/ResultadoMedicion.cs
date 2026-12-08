namespace HomeEnergy.Modules.Telemetry.Models;

/// <summary>Resultado de procesar una muestra recibida por MQTT.</summary>
public abstract record ResultadoMedicion
{
    public sealed record Aceptada(long MedicionId) : ResultadoMedicion;

    /// <summary>El mensajeId ya estaba registrado: no se vuelve a guardar ni a notificar (RNF-08).</summary>
    public sealed record Duplicada : ResultadoMedicion;

    /// <summary>La muestra no pasó la validación de RF-09 y se descartó.</summary>
    public sealed record Descartada(string Motivo) : ResultadoMedicion;
}
