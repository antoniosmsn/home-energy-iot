using HomeEnergy.DataAccess;
using HomeEnergy.Modules.Alerts.Models;

namespace HomeEnergy.Modules.Alerts.Repositories;

public sealed class AlertaRepository(ISqlConnectionFactory db) : IAlertaRepository
{
    public Task<IReadOnlyList<Alerta>> ListarAsync(int hogarId, Guid? sesionSimulacionId, CancellationToken ct) =>
        db.ListAsync<Alerta>("alerts.PRC_ALERTA_LISTAR", new { HogarId = hogarId, SesionSimulacionId = sesionSimulacionId }, ct);

    public Task<Alerta?> ObtenerAsync(int hogarId, int alertaId, CancellationToken ct) =>
        db.SingleOrDefaultAsync<Alerta>("alerts.PRC_ALERTA_OBTENER", new { HogarId = hogarId, AlertaId = alertaId }, ct);

    public async Task<bool> MarcarLeidaAsync(int hogarId, int alertaId, DateTime ahoraUtc, CancellationToken ct) =>
        await db.SingleAsync<string>("alerts.PRC_ALERTA_MARCAR_LEIDA", new { HogarId = hogarId, AlertaId = alertaId, AhoraUtc = ahoraUtc }, ct) == "OK";
}
