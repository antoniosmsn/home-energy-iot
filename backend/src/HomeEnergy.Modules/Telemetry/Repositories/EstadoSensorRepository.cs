using HomeEnergy.DataAccess;
using HomeEnergy.Modules.Telemetry.Models;

namespace HomeEnergy.Modules.Telemetry.Repositories;

public sealed class EstadoSensorRepository(ISqlConnectionFactory connections) : IEstadoSensorRepository
{
    public Task<IReadOnlyList<CambioEstadoSensor>> MarcarDesconectadosAsync(DateTime ahoraUtc, int umbralSegundos, CancellationToken ct) =>
        connections.ListAsync<CambioEstadoSensor>("devices.PRC_SENSOR_MARCAR_DESCONECTADOS",
            new { AhoraUtc = ahoraUtc, UmbralSegundos = umbralSegundos }, ct);
}
