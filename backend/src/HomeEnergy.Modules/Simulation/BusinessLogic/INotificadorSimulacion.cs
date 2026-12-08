using HomeEnergy.Modules.Simulation.Models;

namespace HomeEnergy.Modules.Simulation.BusinessLogic;

/// <summary>SimulationStatusChanged al grupo de la sesión (implementado con SignalR en la API).</summary>
public interface INotificadorSimulacion
{
    Task EstadoSimulacionAsync(int hogarId, EstadoSimulacionEvento evento, CancellationToken ct);
}
