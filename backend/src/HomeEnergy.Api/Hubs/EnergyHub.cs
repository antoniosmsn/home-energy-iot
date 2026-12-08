using HomeEnergy.Api.Security;
using HomeEnergy.Modules.Identity.Repositories;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace HomeEnergy.Api.Hubs;

/// <summary>
/// Hub de tiempo real de la PWA (XV-B, XVI-F-6). Solo cuentas de hogar; cada conexión se une al grupo normal del hogar
/// de su token, nunca a uno indicado por el cliente (RNF-02). Cierra el hallazgo H-010.
/// </summary>
[Authorize(Policy = Politicas.Hogar)]
public sealed class EnergyHub(ConexionesHub conexiones, IIdentityRepository identidad) : Hub
{
    public const string Path = "/hubs/energy";
    public const string ConsumptionUpdated = nameof(ConsumptionUpdated);
    public const string SensorStatusChanged = nameof(SensorStatusChanged);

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

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        conexiones.Quitar(Context.ConnectionId);
        return base.OnDisconnectedAsync(exception);
    }
}
