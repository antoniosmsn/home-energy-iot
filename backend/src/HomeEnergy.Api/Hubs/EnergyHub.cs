using HomeEnergy.Api.Security;
using HomeEnergy.Modules.Energy.Repositories;
using HomeEnergy.Modules.Identity.Repositories;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace HomeEnergy.Api.Hubs;

/// <summary>
/// Hub de tiempo real de la PWA (XV-B, XVI-F-6). Solo cuentas de hogar; cada conexión se une al grupo normal del hogar
/// de su token, nunca a uno indicado por el cliente (RNF-02). Cierra el hallazgo H-010. Una demostración se sigue
/// uniéndose a su grupo, solo si la sesión es del hogar del token.
/// </summary>
[Authorize(Policy = Politicas.Hogar)]
public sealed class EnergyHub(ConexionesHub conexiones, IIdentityRepository identidad, IConsumoRepository consumo) : Hub
{
    public const string Path = "/hubs/energy";
    public const string ConsumptionUpdated = nameof(ConsumptionUpdated);
    public const string SensorStatusChanged = nameof(SensorStatusChanged);
    public const string SimulationStatusChanged = nameof(SimulationStatusChanged);
    public const string AlertCreated = nameof(AlertCreated);
    public const string CommandStatusChanged = nameof(CommandStatusChanged);

    public static string GrupoNormal(int hogarId) => $"hogar:{hogarId}:normal";
    public static string GrupoSesion(int hogarId, Guid sesionSimulacionId) => $"hogar:{hogarId}:sim:{sesionSimulacionId}";

    public override async Task OnConnectedAsync()
    {
        // Registrar antes de revalidar: una revocación concurrente la encuentra en el registro o la detecta esta validación.
        conexiones.Registrar(Context);
        if (!(await identidad.ValidarSesionAsync(Context.User!.SesionId(), tocarActividad: false, Context.ConnectionAborted)).Valida)
        {
            conexiones.Quitar(Context.ConnectionId);
            Context.Abort();
            return;
        }
        await Groups.AddToGroupAsync(Context.ConnectionId, GrupoNormal(Context.User!.HogarId()));
        await base.OnConnectedAsync();
    }

    /// <summary>Recibe los eventos de una sesión de demostración del propio hogar; otra sesión → HubException.</summary>
    public async Task UnirseSimulacion(Guid sesionSimulacionId)
    {
        if (await consumo.ValidarFiltrosAsync(Context.User!.HogarId(), null, sesionSimulacionId, Context.ConnectionAborted) != "OK")
            throw new HubException("Sesión de demostración no encontrada.");
        await Groups.AddToGroupAsync(Context.ConnectionId, GrupoSesion(Context.User!.HogarId(), sesionSimulacionId));
    }

    public Task SalirSimulacion(Guid sesionSimulacionId) =>
        Groups.RemoveFromGroupAsync(Context.ConnectionId, GrupoSesion(Context.User!.HogarId(), sesionSimulacionId));

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        conexiones.Quitar(Context.ConnectionId);
        return base.OnDisconnectedAsync(exception);
    }
}
