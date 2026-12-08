using HomeEnergy.Modules.Automation.Models;
using HomeEnergy.Modules.Devices.Models;
using HomeEnergy.Modules.Simulation.Models;

namespace HomeEnergy.Modules.Devices.BusinessLogic;

/// <summary>Publicación hacia el simulador (MQTT, QoS 1). Falla si el broker no está disponible; el llamador reintenta.</summary>
public interface ICanalSimulador
{
    Task PublicarConfigAsync(DeviceConfigMensaje mensaje, CancellationToken ct);
    Task PublicarInventarioAsync(SyncResponseMensaje mensaje, CancellationToken ct);
    Task PublicarSimulacionAsync(SimulationConfigMensaje mensaje, CancellationToken ct);

    /// <summary>Orden de encendido o apagado en energy/v1/devices/command/{hogarId}/{dispositivoId} (XVI-G-4).</summary>
    Task PublicarComandoAsync(DeviceCommandMensaje mensaje, CancellationToken ct);
}
