using HomeEnergy.Modules.Alerts.Models;
using HomeEnergy.Modules.Simulation.BusinessLogic;
using HomeEnergy.Modules.Simulation.Models;
using HomeEnergy.Modules.Telemetry.BusinessLogic;
using HomeEnergy.Modules.Telemetry.Models;
using Microsoft.AspNetCore.SignalR;

namespace HomeEnergy.Api.Hubs;

/// <summary>Envía los eventos de SignalR al grupo del contexto del hogar (RF-11, RF-15).</summary>
public sealed class SignalRConsumoNotifier(IHubContext<EnergyHub> hub) : IConsumoNotifier, INotificadorSimulacion
{
    public Task ConsumoActualizadoAsync(int hogarId, Guid? sesionSimulacionId, ConsumoActualizadoEvento evento, CancellationToken cancellationToken) =>
        hub.Clients.Group(Grupo(hogarId, sesionSimulacionId)).SendAsync(EnergyHub.ConsumptionUpdated, evento, cancellationToken);

    public Task EstadoSensorCambiadoAsync(int hogarId, Guid? sesionSimulacionId, EstadoSensorEvento evento, CancellationToken cancellationToken) =>
        hub.Clients.Group(Grupo(hogarId, sesionSimulacionId)).SendAsync(EnergyHub.SensorStatusChanged, evento, cancellationToken);

    public Task AlertaCreadaAsync(int hogarId, Guid? sesionSimulacionId, AlertaEvento evento, CancellationToken cancellationToken) =>
        hub.Clients.Group(Grupo(hogarId, sesionSimulacionId)).SendAsync(EnergyHub.AlertCreated, evento, cancellationToken);

    public Task ComandoCambiadoAsync(int hogarId, Guid? sesionSimulacionId, HomeEnergy.Modules.Automation.Models.ComandoEvento evento, CancellationToken cancellationToken) =>
        hub.Clients.Group(Grupo(hogarId, sesionSimulacionId)).SendAsync(EnergyHub.CommandStatusChanged, evento, cancellationToken);

    public Task EstadoSimulacionAsync(int hogarId, EstadoSimulacionEvento evento, CancellationToken ct) =>
        hub.Clients.Group(EnergyHub.GrupoSesion(hogarId, evento.Id)).SendAsync(EnergyHub.SimulationStatusChanged, evento, ct);

    private static string Grupo(int hogarId, Guid? sesion) =>
        sesion is { } s ? EnergyHub.GrupoSesion(hogarId, s) : EnergyHub.GrupoNormal(hogarId);
}
