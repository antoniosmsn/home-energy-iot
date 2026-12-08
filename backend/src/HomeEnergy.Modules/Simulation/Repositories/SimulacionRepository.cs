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

    public async Task<SesionSimulacion?> ObtenerAsync(int hogarId, Guid id, CancellationToken ct) =>
        Utc(await db.SingleOrDefaultAsync<SesionSimulacion>("simulation.PRC_SIMULACION_GET", new { HogarId = hogarId, SesionSimulacionId = id }, ct));

    public async Task<SesionSimulacion?> ActivaAsync(int hogarId, CancellationToken ct) =>
        Utc(await db.SingleOrDefaultAsync<SesionSimulacion>("simulation.PRC_SIMULACION_ACTIVA", new { HogarId = hogarId }, ct));

    public async Task<IReadOnlyList<SesionSimulacion>> ActivasAsync(CancellationToken ct) =>
        [.. (await db.ListAsync<SesionSimulacion>("simulation.PRC_SIMULACION_ACTIVAS", null, ct)).Select(s => Utc(s)!)];

    public async Task<IReadOnlyList<DispositivoSesion>> DispositivosAsync(Guid id, CancellationToken ct) =>
        [.. (await db.ListAsync<DispositivoSesion>("simulation.PRC_SIMULACION_DISPOSITIVOS", new { SesionSimulacionId = id }, ct))
            .Select(d => d with { UltimaLecturaUtc = Utc(d.UltimaLecturaUtc) })];

    public Task<string> DetenerAsync(int hogarId, Guid id, DateTime ahoraUtc, CancellationToken ct) =>
        db.SingleAsync<string>("simulation.PRC_SIMULACION_DETENER", new { HogarId = hogarId, SesionSimulacionId = id, AhoraUtc = ahoraUtc }, ct);

    public Task<string> EliminarAsync(int hogarId, Guid id, CancellationToken ct) =>
        db.SingleAsync<string>("simulation.PRC_SIMULACION_ELIMINAR", new { HogarId = hogarId, SesionSimulacionId = id }, ct);

    public async Task<ProgresoSimulacion> TickAckAsync(Guid id, long tick, DateTime instanteVirtualUtc, int muestras, DateTime ahoraUtc, CancellationToken ct) =>
        Utc(await db.SingleAsync<ProgresoSimulacion>("simulation.PRC_SIMULACION_TICK_ACK", new
        {
            SesionSimulacionId = id,
            Tick = tick,
            InstanteVirtualUtc = instanteVirtualUtc,
            Muestras = muestras,
            AhoraUtc = ahoraUtc,
        }, ct));

    public async Task<IReadOnlyList<ProgresoSimulacion>> AvanzarAsync(DateTime ahoraUtc, int plazoSegundos, CancellationToken ct) =>
        [.. (await db.ListAsync<ProgresoSimulacion>("simulation.PRC_SIMULACION_AVANZAR", new { AhoraUtc = ahoraUtc, PlazoSegundos = plazoSegundos }, ct)).Select(Utc)];

    public async Task<IReadOnlyList<OperacionSimulacion>> PorEnviarAsync(DateTime ahoraUtc, int reintentoSegundos, CancellationToken ct) =>
        [.. (await db.ListAsync<OperacionSimulacion>("simulation.PRC_OPERACION_SIMULACION_POR_ENVIAR", new { AhoraUtc = ahoraUtc, ReintentoSegundos = reintentoSegundos }, ct))
            .Select(o => o with { InicioVirtualUtc = Utc(o.InicioVirtualUtc) })];

    public Task<AcuseSimulacion> AcuseAsync(Guid operacionId, Guid sesionSimulacionId, string resultado, DateTime ahoraUtc, CancellationToken ct) =>
        db.SingleAsync<AcuseSimulacion>("simulation.PRC_SIMULACION_ACUSE", new
        {
            OperacionId = operacionId,
            SesionSimulacionId = sesionSimulacionId,
            Resultado = resultado,
            AhoraUtc = ahoraUtc,
        }, ct);

    // SQL Server no guarda la zona: las columnas *Utc vuelven sin Kind y se serializarían sin «Z».
    private static DateTime Utc(DateTime v) => DateTime.SpecifyKind(v, DateTimeKind.Utc);

    private static DateTime? Utc(DateTime? v) => v is { } x ? Utc(x) : null;

    private static SesionSimulacion? Utc(SesionSimulacion? s) => s is null ? null : s with
    {
        InicioVirtualUtc = Utc(s.InicioVirtualUtc),
        InstanteVirtualUtc = Utc(s.InstanteVirtualUtc),
        InicioRealUtc = Utc(s.InicioRealUtc),
        FinUtc = Utc(s.FinUtc),
    };

    private static ProgresoSimulacion Utc(ProgresoSimulacion p) => p with { InstanteVirtualUtc = Utc(p.InstanteVirtualUtc) };
}
