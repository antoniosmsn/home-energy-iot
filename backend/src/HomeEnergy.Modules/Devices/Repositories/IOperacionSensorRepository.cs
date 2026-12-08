using HomeEnergy.Modules.Devices.Models;

namespace HomeEnergy.Modules.Devices.Repositories;

/// <summary>Outbox de operaciones del sensor virtual (0016).</summary>
public interface IOperacionSensorRepository
{
    /// <summary>Pendientes o vencidas cuyo último envío tiene al menos <paramref name="reintentoSegundos"/>; marca el envío.</summary>
    Task<IReadOnlyList<OperacionSensor>> PorEnviarAsync(DateTime ahoraUtc, int reintentoSegundos, CancellationToken ct);

    /// <summary>Pasa a error las pendientes sin acuse en <paramref name="plazoSegundos"/>; devuelve los sensores que cambiaron.</summary>
    Task<IReadOnlyList<CambioSensorOperacion>> VencerAsync(DateTime ahoraUtc, int plazoSegundos, CancellationToken ct);

    Task<AcuseOperacion> AcuseAsync(Guid operacionId, int dispositivoId, long revision, string resultado, string? error, DateTime ahoraUtc, CancellationToken ct);

    /// <summary>Dispositivos vigentes con su revisión y configuración.</summary>
    Task<IReadOnlyList<OperacionSensor>> InventarioAsync(CancellationToken ct);
}
