using HomeEnergy.DataAccess;
using HomeEnergy.Modules.Energy.Models;

namespace HomeEnergy.Modules.Energy.Repositories;

public interface IRecomendacionRepository
{
    Task<IReadOnlyList<ReglaActivada>> ListarAsync(int hogarId, Guid? sesionSimulacionId, DateOnly hoyLocal, CancellationToken ct);
}

public sealed class RecomendacionRepository(ISqlConnectionFactory db) : IRecomendacionRepository
{
    public Task<IReadOnlyList<ReglaActivada>> ListarAsync(int hogarId, Guid? sesionSimulacionId, DateOnly hoyLocal, CancellationToken ct) =>
        db.ListAsync<ReglaActivada>("telemetry.PRC_RECOMENDACIONES",
            new { HogarId = hogarId, SesionSimulacionId = sesionSimulacionId, HoyLocal = hoyLocal.ToDateTime(TimeOnly.MinValue) }, ct);
}
