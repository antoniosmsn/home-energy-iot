using HomeEnergy.Modules.Telemetry.Models;

namespace HomeEnergy.Modules.Telemetry.BusinessLogic;

/// <summary>Comunica a la PWA una actualización de consumo ya persistida (implementado con SignalR en la API).</summary>
public interface IConsumoNotifier
{
    Task ConsumoActualizadoAsync(int hogarId, ConsumoActualizadoEvento evento, CancellationToken cancellationToken);
}
