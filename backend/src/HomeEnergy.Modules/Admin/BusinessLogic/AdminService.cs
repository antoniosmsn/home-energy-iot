using HomeEnergy.Modules.Admin.Repositories;
using HomeEnergy.Modules.Devices.Models;
using HomeEnergy.Modules.Identity.BusinessLogic;

namespace HomeEnergy.Modules.Admin.BusinessLogic;

public enum ResultadoAdmin
{
    Ok,
    NoEncontrado,
    NoPermitido,
    Duplicado,
    ProteccionFija,
}

/// <summary>
/// Supervisión administrativa (CU-20, CU-21; RF-33, RF-34). Las operaciones quedan auditadas por los SPs; deshabilitar
/// una cuenta revoca sus sesiones y cierra sus conexiones de tiempo real.
/// </summary>
public sealed class AdminService(IAdminRepository repo, IConexionesTiempoReal conexiones)
{
    public async Task<ResultadoAdmin> CambiarEstadoUsuarioAsync(int usuarioId, bool activo, int adminId, CancellationToken ct)
    {
        var (resultado, revocadas) = await repo.CambiarEstadoUsuarioAsync(usuarioId, activo, adminId, ct);
        conexiones.CerrarSesiones(revocadas);
        return resultado switch
        {
            "OK" => ResultadoAdmin.Ok,
            "NO_PERMITIDO" => ResultadoAdmin.NoPermitido,
            _ => ResultadoAdmin.NoEncontrado,
        };
    }

    /// <summary>Valida los períodos del tipo: vacío significa que la persona usuaria debe indicarlos al registrar.</summary>
    public static string? ValidarPeriodos(DatosTipo t, out DatosTipo normalizado)
    {
        normalizado = t with { Nombre = t.Nombre.Trim() };
        if (string.IsNullOrWhiteSpace(t.PeriodosUso))
        {
            normalizado = normalizado with { PeriodosUso = "" };
            return null;
        }
        if (!PeriodosUso.TryParse(t.PeriodosUso, out var p, out var error))
            return error;
        normalizado = normalizado with { PeriodosUso = p!.Texto };
        return null;
    }

    public async Task<(ResultadoAdmin, int?)> CrearTipoAsync(DatosTipo t, int adminId, CancellationToken ct)
    {
        var (r, id) = await repo.InsertarTipoAsync(t, adminId, ct);
        return (r == "OK" ? ResultadoAdmin.Ok : ResultadoAdmin.Duplicado, id);
    }

    public async Task<ResultadoAdmin> ActualizarTipoAsync(int tipoId, DatosTipo t, int adminId, CancellationToken ct) =>
        await repo.ActualizarTipoAsync(tipoId, t, adminId, ct) switch
        {
            "OK" => ResultadoAdmin.Ok,
            "NOMBRE_DUPLICADO" => ResultadoAdmin.Duplicado,
            "PROTECCION_FIJA" => ResultadoAdmin.ProteccionFija,
            _ => ResultadoAdmin.NoEncontrado,
        };

    public async Task<ResultadoAdmin> CambiarEstadoTipoAsync(int tipoId, bool activo, int adminId, CancellationToken ct) =>
        await repo.CambiarEstadoTipoAsync(tipoId, activo, adminId, ct) == "OK" ? ResultadoAdmin.Ok : ResultadoAdmin.NoEncontrado;
}
