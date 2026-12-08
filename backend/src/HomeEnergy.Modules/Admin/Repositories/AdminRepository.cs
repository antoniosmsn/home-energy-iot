using Dapper;
using HomeEnergy.DataAccess;
using HomeEnergy.Modules.Devices.Models;

namespace HomeEnergy.Modules.Admin.Repositories;

/// <summary>Datos de cuenta visibles para el administrador (RF-34): sin consumos ni datos del hogar.</summary>
public sealed record UsuarioAdmin(int UsuarioId, string Nombre, string Correo, string Rol, bool Activo);

public sealed record DatosTipo(string Nombre, decimal PotenciaBaseW, decimal VariacionPct, string PeriodosUso,
    decimal? LimiteSugeridoKWh, string? Fuente, bool Protegido, bool Controlable);

public interface IAdminRepository
{
    Task<Pagina<UsuarioAdmin>> ListarUsuariosAsync(int page, int pageSize, CancellationToken ct);
    /// <summary>OK | NO_ENCONTRADO | NO_PERMITIDO, con las sesiones revocadas.</summary>
    Task<(string Resultado, IReadOnlyList<Guid> Revocadas)> CambiarEstadoUsuarioAsync(int usuarioId, bool activo, int adminId, CancellationToken ct);
    Task<IReadOnlyList<TipoDispositivo>> ListarTiposAsync(CancellationToken ct);
    /// <summary>OK | NOMBRE_DUPLICADO.</summary>
    Task<(string Resultado, int? TipoId)> InsertarTipoAsync(DatosTipo t, int adminId, CancellationToken ct);
    /// <summary>OK | NO_ENCONTRADO | NOMBRE_DUPLICADO | PROTECCION_FIJA.</summary>
    Task<string> ActualizarTipoAsync(int tipoId, DatosTipo t, int adminId, CancellationToken ct);
    /// <summary>OK | NO_ENCONTRADO.</summary>
    Task<string> CambiarEstadoTipoAsync(int tipoId, bool activo, int adminId, CancellationToken ct);
}

public sealed class AdminRepository(ISqlConnectionFactory db) : IAdminRepository
{
    public Task<Pagina<UsuarioAdmin>> ListarUsuariosAsync(int page, int pageSize, CancellationToken ct) =>
        db.PageAsync<UsuarioAdmin>("[identity].PRC_USUARIO_LIST", page, pageSize, ct);

    public async Task<(string Resultado, IReadOnlyList<Guid> Revocadas)> CambiarEstadoUsuarioAsync(int usuarioId, bool activo, int adminId, CancellationToken ct)
    {
        await using var c = await db.CreateAsync(ct);
        using var grid = await c.QueryMultipleAsync(StoredProcedures.Cmd("[identity].PRC_USUARIO_SET_ESTADO",
            new { UsuarioId = usuarioId, Activo = activo, AdminId = adminId }, ct));
        var resultado = await grid.ReadSingleAsync<string>();
        var revocadas = (await grid.ReadAsync<Guid>()).ToList();
        return (resultado, revocadas);
    }

    public Task<IReadOnlyList<TipoDispositivo>> ListarTiposAsync(CancellationToken ct) =>
        db.ListAsync<TipoDispositivo>("devices.PRC_TIPO_DISPOSITIVO_LIST", new { SoloActivos = false }, ct);

    public async Task<(string Resultado, int? TipoId)> InsertarTipoAsync(DatosTipo t, int adminId, CancellationToken ct) =>
        await db.SingleAsync<(string, int?)>("devices.PRC_TIPO_DISPOSITIVO_INSERT", Parametros(t, adminId), ct);

    public Task<string> ActualizarTipoAsync(int tipoId, DatosTipo t, int adminId, CancellationToken ct)
    {
        var p = Parametros(t, adminId);
        p.Add("TipoId", tipoId);
        return db.SingleAsync<string>("devices.PRC_TIPO_DISPOSITIVO_UPDATE", p, ct);
    }

    public Task<string> CambiarEstadoTipoAsync(int tipoId, bool activo, int adminId, CancellationToken ct) =>
        db.SingleAsync<string>("devices.PRC_TIPO_DISPOSITIVO_SET_ESTADO", new { TipoId = tipoId, Activo = activo, AdminId = adminId }, ct);

    private static DynamicParameters Parametros(DatosTipo t, int adminId) => new(new
    {
        t.Nombre, t.PotenciaBaseW, t.VariacionPct, t.PeriodosUso, t.LimiteSugeridoKWh, t.Fuente, t.Protegido, t.Controlable, AdminId = adminId,
    });
}
