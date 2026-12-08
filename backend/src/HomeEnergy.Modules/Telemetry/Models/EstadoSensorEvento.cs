namespace HomeEnergy.Modules.Telemetry.Models;

/// <summary>
/// Evento SensorStatusChanged de SignalR (XVI-F-7): estado del sensor en un contexto. DesdeUtc suele venir de SQL sin
/// zona; se marca UTC para que se serialice con «Z» y la PWA pueda comparar instantes.
/// </summary>
public sealed record EstadoSensorEvento(int DispositivoId, string EstadoSensor, long Revision, string Contexto, DateTime DesdeUtc)
{
    public DateTime DesdeUtc { get; init; } = DateTime.SpecifyKind(DesdeUtc, DateTimeKind.Utc);
}

/// <summary>Sensor que acaba de cambiar de estado; <see cref="SesionSimulacionId"/> nulo = contexto normal.</summary>
public sealed record CambioEstadoSensor(int HogarId, int DispositivoId, Guid? SesionSimulacionId, long Revision, DateTime DesdeUtc);
