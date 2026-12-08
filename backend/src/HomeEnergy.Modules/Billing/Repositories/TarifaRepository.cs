using HomeEnergy.DataAccess;
using HomeEnergy.Modules.Billing.Models;

namespace HomeEnergy.Modules.Billing.Repositories;

public interface ITarifaRepository
{
    Task<Tarifa?> ObtenerAsync(int hogarId, CancellationToken ct);
    Task<Tarifa> GuardarAsync(int hogarId, int? usuarioId, SolicitudTarifa s, DateTime ahoraUtc, CancellationToken ct);
}

public sealed class TarifaRepository(ISqlConnectionFactory db) : ITarifaRepository
{
    public Task<Tarifa?> ObtenerAsync(int hogarId, CancellationToken ct) =>
        db.SingleOrDefaultAsync<Tarifa>("billing.PRC_TARIFA_OBTENER", new { HogarId = hogarId }, ct);

    public Task<Tarifa> GuardarAsync(int hogarId, int? usuarioId, SolicitudTarifa s, DateTime ahoraUtc, CancellationToken ct) =>
        db.SingleAsync<Tarifa>("billing.PRC_TARIFA_GUARDAR", new
        {
            HogarId = hogarId,
            UsuarioId = usuarioId,
            s.Proveedor,
            s.PrecioKWh,
            s.Fuente,
            FechaTarifa = s.FechaTarifa.ToDateTime(TimeOnly.MinValue),
            AhoraUtc = ahoraUtc,
        }, ct);
}
