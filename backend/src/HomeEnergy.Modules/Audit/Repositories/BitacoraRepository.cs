using HomeEnergy.DataAccess;

namespace HomeEnergy.Modules.Audit.Repositories;

public sealed class BitacoraRepository(ISqlConnectionFactory db) : IBitacoraRepository
{
    public Task RegistrarAsync(int? usuarioId, string evento, string origen, string? detalle, CancellationToken ct) =>
        db.ExecuteAsync("audit.PRC_BITACORA_INSERT", new { UsuarioId = usuarioId, Evento = evento, Origen = origen, Detalle = detalle }, ct);

    public Task<Pagina<EventoBitacora>> ListarAsync(int page, int pageSize, CancellationToken ct) =>
        db.PageAsync<EventoBitacora>("audit.PRC_BITACORA_LIST", page, pageSize, ct);
}
