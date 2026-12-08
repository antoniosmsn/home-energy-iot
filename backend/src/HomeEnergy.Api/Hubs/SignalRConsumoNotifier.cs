using HomeEnergy.Modules.Telemetry.BusinessLogic;
using HomeEnergy.Modules.Telemetry.Models;
using Microsoft.AspNetCore.SignalR;

namespace HomeEnergy.Api.Hubs;

/// <summary>Envía <c>ConsumptionUpdated</c> al grupo normal del hogar (RF-15).</summary>
public sealed class SignalRConsumoNotifier(IHubContext<EnergyHub> hub) : IConsumoNotifier
{
    public Task ConsumoActualizadoAsync(int hogarId, ConsumoActualizadoEvento evento, CancellationToken cancellationToken) =>
        hub.Clients.Group(EnergyHub.GrupoNormal(hogarId)).SendAsync(EnergyHub.ConsumptionUpdated, evento, cancellationToken);
}
