using HomeEnergy.Modules.Telemetry.Models;

namespace HomeEnergy.Modules.Telemetry.Repositories;

public interface IEstadoSensorRepository
{
    /// <summary>Pasa a desconectados los sensores activos sin recepción en <paramref name="umbralSegundos"/> (RF-11).</summary>
    Task<IReadOnlyList<CambioEstadoSensor>> MarcarDesconectadosAsync(DateTime ahoraUtc, int umbralSegundos, CancellationToken ct);
}
