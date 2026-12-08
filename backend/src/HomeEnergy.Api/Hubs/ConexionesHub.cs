using System.Collections.Concurrent;
using HomeEnergy.Api.Security;
using HomeEnergy.Modules.Identity.BusinessLogic;
using Microsoft.AspNetCore.SignalR;

namespace HomeEnergy.Api.Hubs;

/// <summary>
/// Registro conexión → sesión del hub. Permite cerrar de inmediato las conexiones de una sesión revocada (logout,
/// cuenta deshabilitada o eliminada) y revalidarlas periódicamente (RNF-06).
/// </summary>
public sealed class ConexionesHub : IConexionesTiempoReal
{
    private readonly ConcurrentDictionary<string, (Guid SesionId, int UsuarioId, HubCallerContext Contexto)> _conexiones = new();

    public void Registrar(HubCallerContext contexto) =>
        _conexiones[contexto.ConnectionId] = (contexto.User!.SesionId(), contexto.User!.UsuarioId(), contexto);

    public void Quitar(string connectionId) => _conexiones.TryRemove(connectionId, out _);

    public IReadOnlyCollection<Guid> SesionesActivas() => [.. _conexiones.Values.Select(c => c.SesionId).Distinct()];

    public int Cantidad => _conexiones.Count;

    public void CerrarSesiones(IEnumerable<Guid> sesiones)
    {
        var conjunto = sesiones.ToHashSet();
        Cerrar(c => conjunto.Contains(c.SesionId));
    }

    public void CerrarUsuario(int usuarioId) => Cerrar(c => c.UsuarioId == usuarioId);

    private void Cerrar(Func<(Guid SesionId, int UsuarioId, HubCallerContext Contexto), bool> criterio)
    {
        foreach (var (id, c) in _conexiones)
            if (criterio(c))
            {
                c.Contexto.Abort();
                _conexiones.TryRemove(id, out _);
            }
    }
}
