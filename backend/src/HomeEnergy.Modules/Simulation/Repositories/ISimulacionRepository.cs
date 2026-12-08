using HomeEnergy.Modules.Simulation.Models;

namespace HomeEnergy.Modules.Simulation.Repositories;

/// <summary>Sesiones de demostración, sus órdenes y su progreso (0018).</summary>
public interface ISimulacionRepository
{
    /// <summary>OK | CANTIDAD_INVALIDA | DISPOSITIVO_INVALIDO | VELOCIDAD_INVALIDA | ACTIVA_EXISTENTE.</summary>
    Task<string> CrearAsync(Guid id, int hogarId, IReadOnlyList<int> dispositivos, short velocidad, DateTime inicioVirtualUtc, DateTime ahoraUtc, CancellationToken ct);

    Task<SesionSimulacion?> ObtenerAsync(int hogarId, Guid id, CancellationToken ct);

    Task<SesionSimulacion?> ActivaAsync(int hogarId, CancellationToken ct);

    Task<IReadOnlyList<SesionSimulacion>> ActivasAsync(CancellationToken ct);

    Task<IReadOnlyList<DispositivoSesion>> DispositivosAsync(Guid id, CancellationToken ct);

    /// <summary>OK | SIN_CAMBIO | NO_ENCONTRADA.</summary>
    Task<string> DetenerAsync(int hogarId, Guid id, DateTime ahoraUtc, CancellationToken ct);

    /// <summary>OK | VIGENTE | NO_ENCONTRADA.</summary>
    Task<string> EliminarAsync(int hogarId, Guid id, CancellationToken ct);

    Task<ProgresoSimulacion> TickAckAsync(Guid id, long tick, DateTime instanteVirtualUtc, int muestras, DateTime ahoraUtc, CancellationToken ct);

    /// <summary>Confirma pasos pendientes e interrumpe las sesiones sin actividad; devuelve las que cambiaron.</summary>
    Task<IReadOnlyList<ProgresoSimulacion>> AvanzarAsync(DateTime ahoraUtc, int plazoSegundos, CancellationToken ct);

    Task<IReadOnlyList<OperacionSimulacion>> PorEnviarAsync(DateTime ahoraUtc, int reintentoSegundos, CancellationToken ct);

    Task<AcuseSimulacion> AcuseAsync(Guid operacionId, Guid sesionSimulacionId, string resultado, DateTime ahoraUtc, CancellationToken ct);
}
