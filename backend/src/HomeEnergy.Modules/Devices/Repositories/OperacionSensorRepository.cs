using HomeEnergy.DataAccess;
using HomeEnergy.Modules.Devices.Models;

namespace HomeEnergy.Modules.Devices.Repositories;

public sealed class OperacionSensorRepository(ISqlConnectionFactory db) : IOperacionSensorRepository
{
    public Task<IReadOnlyList<OperacionSensor>> PorEnviarAsync(DateTime ahoraUtc, int reintentoSegundos, CancellationToken ct) =>
        db.ListAsync<OperacionSensor>("devices.PRC_OPERACION_SENSOR_POR_ENVIAR", new { AhoraUtc = ahoraUtc, ReintentoSegundos = reintentoSegundos }, ct);

    public Task<IReadOnlyList<CambioSensorOperacion>> VencerAsync(DateTime ahoraUtc, int plazoSegundos, CancellationToken ct) =>
        db.ListAsync<CambioSensorOperacion>("devices.PRC_OPERACION_SENSOR_VENCER", new { AhoraUtc = ahoraUtc, PlazoSegundos = plazoSegundos }, ct);

    public Task<AcuseOperacion> AcuseAsync(Guid operacionId, int dispositivoId, long revision, string resultado, string? error, DateTime ahoraUtc, CancellationToken ct) =>
        db.SingleAsync<AcuseOperacion>("devices.PRC_OPERACION_SENSOR_ACUSE", new
        {
            OperacionId = operacionId,
            DispositivoId = dispositivoId,
            Revision = revision,
            Resultado = resultado,
            Error = error,
            AhoraUtc = ahoraUtc,
        }, ct);

    public Task<IReadOnlyList<OperacionSensor>> InventarioAsync(CancellationToken ct) =>
        db.ListAsync<OperacionSensor>("devices.PRC_INVENTARIO_SENSORES", null, ct);
}
