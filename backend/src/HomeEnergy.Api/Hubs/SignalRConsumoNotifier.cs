using HomeEnergy.Modules.Telemetry.BusinessLogic;
using HomeEnergy.Modules.Telemetry.Models;
using Microsoft.AspNetCore.SignalR;

namespace HomeEnergy.Api.Hubs;

/// <summary>Envía los eventos de SignalR al grupo del contexto del hogar (RF-11, RF-15).</summary>
public sealed class SignalRConsumoNotifier(IHubContext<EnergyHub> hub) : IConsumoNotifier
{
    public Task ConsumoActualizadoAsync(int hogarId, ConsumoActualizadoEvento evento, CancellationToken cancellationToken) =>
        hub.Clients.Group(EnergyHub.GrupoNormal(hogarId)).SendAsync(EnergyHub.ConsumptionUpdated, evento, cancellationToken);

    public Task EstadoSensorCambiadoAsync(int hogarId, Guid? sesionSimulacionId, EstadoSensorEvento evento, CancellationToken cancellationToken) =>
        hub.Clients.Group(sesionSimulacionId is { } s ? EnergyHub.GrupoSesion(hogarId, s) : EnergyHub.GrupoNormal(hogarId))
            .SendAsync(EnergyHub.SensorStatusChanged, evento, cancellationToken);
}
