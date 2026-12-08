using HomeEnergy.Modules.Alerts.Models;
using HomeEnergy.Modules.Telemetry.Models;

namespace HomeEnergy.Modules.Telemetry.BusinessLogic;

/// <summary>Comunica a la PWA cambios ya persistidos (implementado con SignalR en la API).</summary>
public interface IConsumoNotifier
{
    /// <summary>Al grupo normal del hogar o, con <paramref name="sesionSimulacionId"/>, al de esa demostración.</summary>
    Task ConsumoActualizadoAsync(int hogarId, Guid? sesionSimulacionId, ConsumoActualizadoEvento evento, CancellationToken cancellationToken);

    /// <summary>SensorStatusChanged al grupo del contexto: normal si <paramref name="sesionSimulacionId"/> es nulo.</summary>
    Task EstadoSensorCambiadoAsync(int hogarId, Guid? sesionSimulacionId, EstadoSensorEvento evento, CancellationToken cancellationToken);

    /// <summary>AlertCreated al grupo del contexto (RF-18; RNF-07).</summary>
    Task AlertaCreadaAsync(int hogarId, Guid? sesionSimulacionId, AlertaEvento evento, CancellationToken cancellationToken);

    /// <summary>CommandStatusChanged al grupo del contexto (RF-24, RF-31).</summary>
    Task ComandoCambiadoAsync(int hogarId, Guid? sesionSimulacionId, Automation.Models.ComandoEvento evento, CancellationToken cancellationToken);
}
