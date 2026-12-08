using HomeEnergy.Modules.Devices.Models;

namespace HomeEnergy.Modules.Devices.Repositories;

public sealed record ResultadoEscritura(string Resultado, long? Revision);

/// <summary>Dispositivos del hogar autenticado (0007). Todo método filtra por el hogar (CP-10).</summary>
public interface IDispositivoRepository
{
    Task<IReadOnlyList<DispositivoDetalle>> ListarAsync(int hogarId, CancellationToken ct);
    Task<DispositivoDetalle?> ObtenerAsync(int hogarId, int dispositivoId, CancellationToken ct);
    /// <summary>OK con el id | TIPO_INVALIDO | HOGAR_INVALIDO.</summary>
    Task<(string Resultado, int? DispositivoId)> InsertarAsync(int hogarId, SolicitudDispositivo s, CancellationToken ct);
    /// <summary>OK | NO_ENCONTRADO | CONFLICTO | TIPO_INVALIDO.</summary>
    Task<ResultadoEscritura> ActualizarAsync(int hogarId, int dispositivoId, long revision, SolicitudDispositivo s, CancellationToken ct);
    /// <summary>Perfil y escenario (RF-07). OK | NO_ENCONTRADO | CONFLICTO.</summary>
    Task<ResultadoEscritura> ActualizarPerfilAsync(int hogarId, int dispositivoId, long revision, PerfilSolicitado perfil, string escenario, CancellationToken ct);
    /// <summary>OK | NO_ENCONTRADO.</summary>
    Task<ResultadoEscritura> EliminarAsync(int hogarId, int dispositivoId, CancellationToken ct);
}

/// <summary>Catálogo de tipos (0007).</summary>
public interface ITipoDispositivoRepository
{
    Task<IReadOnlyList<TipoDispositivo>> ListarAsync(bool soloActivos, CancellationToken ct);
    Task<TipoDispositivo?> ObtenerAsync(int tipoId, CancellationToken ct);
}
