using HomeEnergy.Modules.Telemetry.Models;

namespace HomeEnergy.Modules.Telemetry.BusinessLogic;

/// <summary>Comunica a la PWA cambios ya persistidos (implementado con SignalR en la API).</summary>
public interface IConsumoNotifier
{
    Task ConsumoActualizadoAsync(int hogarId, ConsumoActualizadoEvento evento, CancellationToken cancellationToken);

    /// <summary>SensorStatusChanged al grupo del contexto: normal si <paramref name="sesionSimulacionId"/> es nulo.</summary>
    Task EstadoSensorCambiadoAsync(int hogarId, Guid? sesionSimulacionId, EstadoSensorEvento evento, CancellationToken cancellationToken);
}
