using System.Globalization;
using HomeEnergy.DataAccess;
using HomeEnergy.Modules.Simulation.Models;

namespace HomeEnergy.Modules.Simulation.Repositories;

public sealed class SimulacionRepository(ISqlConnectionFactory db) : ISimulacionRepository
{
    public Task<string> CrearAsync(Guid id, int hogarId, IReadOnlyList<int> dispositivos, short velocidad, DateTime inicioVirtualUtc, DateTime ahoraUtc, CancellationToken ct) =>
        db.SingleAsync<string>("simulation.PRC_SIMULACION_CREAR", new
        {
            SesionSimulacionId = id,
            HogarId = hogarId,
            DispositivoIds = string.Join(',', dispositivos.Select(d => d.ToString(CultureInfo.InvariantCulture))),
            Velocidad = velocidad,
            InicioVirtualUtc = inicioVirtualUtc,
            AhoraUtc = ahoraUtc,
        }, ct);

    public Task<SesionSimulacion?> ObtenerAsync(int hogarId, Guid id, CancellationToken ct) =>
        db.SingleOrDefaultAsync<SesionSimulacion>("simulation.PRC_SIMULACION_GET", new { HogarId = hogarId, SesionSimulacionId = id }, ct);

    public Task<SesionSimulacion?> ActivaAsync(int hogarId, CancellationToken ct) =>
        db.SingleOrDefaultAsync<SesionSimulacion>("simulation.PRC_SIMULACION_ACTIVA", new { HogarId = hogarId }, ct);

    public Task<IReadOnlyList<SesionSimulacion>> ActivasAsync(CancellationToken ct) =>
        db.ListAsync<SesionSimulacion>("simulation.PRC_SIMULACION_ACTIVAS", null, ct);

    public Task<IReadOnlyList<DispositivoSesion>> DispositivosAsync(Guid id, CancellationToken ct) =>
        db.ListAsync<DispositivoSesion>("simulation.PRC_SIMULACION_DISPOSITIVOS", new { SesionSimulacionId = id }, ct);

    public Task<string> DetenerAsync(int hogarId, Guid id, DateTime ahoraUtc, CancellationToken ct) =>
        db.SingleAsync<string>("simulation.PRC_SIMULACION_DETENER", new { HogarId = hogarId, SesionSimulacionId = id, AhoraUtc = ahoraUtc }, ct);

    public Task<string> EliminarAsync(int hogarId, Guid id, CancellationToken ct) =>
        db.SingleAsync<string>("simulation.PRC_SIMULACION_ELIMINAR", new { HogarId = hogarId, SesionSimulacionId = id }, ct);

    public Task<ProgresoSimulacion> TickAckAsync(Guid id, long tick, DateTime instanteVirtualUtc, int muestras, DateTime ahoraUtc, CancellationToken ct) =>
        db.SingleAsync<ProgresoSimulacion>("simulation.PRC_SIMULACION_TICK_ACK", new
        {
            SesionSimulacionId = id,
            Tick = tick,
            InstanteVirtualUtc = instanteVirtualUtc,
            Muestras = muestras,
            AhoraUtc = ahoraUtc,
        }, ct);

    public Task<IReadOnlyList<ProgresoSimulacion>> AvanzarAsync(DateTime ahoraUtc, int plazoSegundos, CancellationToken ct) =>
        db.ListAsync<ProgresoSimulacion>("simulation.PRC_SIMULACION_AVANZAR", new { AhoraUtc = ahoraUtc, PlazoSegundos = plazoSegundos }, ct);

    public Task<IReadOnlyList<OperacionSimulacion>> PorEnviarAsync(DateTime ahoraUtc, int reintentoSegundos, CancellationToken ct) =>
        db.ListAsync<OperacionSimulacion>("simulation.PRC_OPERACION_SIMULACION_POR_ENVIAR", new { AhoraUtc = ahoraUtc, ReintentoSegundos = reintentoSegundos }, ct);

    public Task<AcuseSimulacion> AcuseAsync(Guid operacionId, Guid sesionSimulacionId, string resultado, DateTime ahoraUtc, CancellationToken ct) =>
        db.SingleAsync<AcuseSimulacion>("simulation.PRC_SIMULACION_ACUSE", new
        {
            OperacionId = operacionId,
            SesionSimulacionId = sesionSimulacionId,
            Resultado = resultado,
            AhoraUtc = ahoraUtc,
        }, ct);
}
