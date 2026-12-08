using HomeEnergy.DataAccess;

namespace HomeEnergy.Modules.Households.Repositories;

public sealed record HogarResumen(int HogarId, int Dispositivos);

public interface IHogarRepository
{
    Task<HogarResumen?> ObtenerAsync(int hogarId, CancellationToken ct);
}

public sealed class HogarRepository(ISqlConnectionFactory db) : IHogarRepository
{
    public Task<HogarResumen?> ObtenerAsync(int hogarId, CancellationToken ct) =>
        db.SingleOrDefaultAsync<HogarResumen>("households.PRC_HOGAR_GET", new { HogarId = hogarId }, ct);
}
