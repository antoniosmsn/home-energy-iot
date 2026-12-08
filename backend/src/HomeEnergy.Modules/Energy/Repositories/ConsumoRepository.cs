using HomeEnergy.DataAccess;
using HomeEnergy.Modules.Energy.Models;

namespace HomeEnergy.Modules.Energy.Repositories;

/// <summary>Consultas de consumo (0017). Todo método filtra por el hogar.</summary>
public interface IConsumoRepository
{
    /// <summary>OK | DISPOSITIVO_NO_ENCONTRADO | SESION_NO_ENCONTRADA.</summary>
    Task<string> ValidarFiltrosAsync(int hogarId, int? dispositivoId, Guid? sesionSimulacionId, CancellationToken ct);
    Task<IReadOnlyList<ConsumoDispositivoActual>> ActualAsync(int hogarId, DateTime ahoraUtc, int vigenciaSegundos, CancellationToken ct);
    Task<IReadOnlyList<TramoConsumo>> SerieAsync(int hogarId, string granularidad, DateTime desdeLocal, DateTime hastaLocal, int? dispositivoId,
        Guid? sesionSimulacionId, CancellationToken ct);
    Task<IReadOnlyList<EnergiaDispositivo>> ComparacionAsync(int hogarId, DateOnly desdeDia, DateOnly hastaDia, Guid? sesionSimulacionId, CancellationToken ct);
}

public sealed class ConsumoRepository(ISqlConnectionFactory db) : IConsumoRepository
{
    public async Task<string> ValidarFiltrosAsync(int hogarId, int? dispositivoId, Guid? sesionSimulacionId, CancellationToken ct) =>
        await db.SingleAsync<string>("telemetry.PRC_CONSUMO_VALIDAR_FILTROS",
            new { HogarId = hogarId, DispositivoId = dispositivoId, SesionSimulacionId = sesionSimulacionId }, ct);

    public Task<IReadOnlyList<ConsumoDispositivoActual>> ActualAsync(int hogarId, DateTime ahoraUtc, int vigenciaSegundos, CancellationToken ct) =>
        db.ListAsync<ConsumoDispositivoActual>("telemetry.PRC_CONSUMO_ACTUAL",
            new { HogarId = hogarId, AhoraUtc = ahoraUtc, VigenciaSegundos = vigenciaSegundos }, ct);

    public Task<IReadOnlyList<TramoConsumo>> SerieAsync(int hogarId, string granularidad, DateTime desdeLocal, DateTime hastaLocal, int? dispositivoId,
        Guid? sesionSimulacionId, CancellationToken ct) =>
        db.ListAsync<TramoConsumo>("telemetry.PRC_CONSUMO_SERIE", new
        {
            HogarId = hogarId,
            Granularidad = granularidad,
            Desde = desdeLocal,
            Hasta = hastaLocal,
            DispositivoId = dispositivoId,
            SesionSimulacionId = sesionSimulacionId,
        }, ct);

    public Task<IReadOnlyList<EnergiaDispositivo>> ComparacionAsync(int hogarId, DateOnly desdeDia, DateOnly hastaDia, Guid? sesionSimulacionId, CancellationToken ct) =>
        db.ListAsync<EnergiaDispositivo>("telemetry.PRC_CONSUMO_COMPARACION", new
        {
            HogarId = hogarId,
            DesdeDia = desdeDia.ToDateTime(TimeOnly.MinValue),
            HastaDia = hastaDia.ToDateTime(TimeOnly.MinValue),
            SesionSimulacionId = sesionSimulacionId,
        }, ct);
}
