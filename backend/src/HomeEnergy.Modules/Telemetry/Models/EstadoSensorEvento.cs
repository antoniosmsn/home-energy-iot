namespace HomeEnergy.Modules.Telemetry.Models;

/// <summary>Evento SensorStatusChanged de SignalR (XVI-F-7): estado del sensor en un contexto.</summary>
public sealed record EstadoSensorEvento(int DispositivoId, string EstadoSensor, long Revision, string Contexto, DateTime DesdeUtc);

/// <summary>Sensor que acaba de cambiar de estado; <see cref="SesionSimulacionId"/> nulo = contexto normal.</summary>
public sealed record CambioEstadoSensor(int HogarId, int DispositivoId, Guid? SesionSimulacionId, long Revision, DateTime DesdeUtc);
