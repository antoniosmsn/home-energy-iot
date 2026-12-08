using HomeEnergy.Modules.Devices.BusinessLogic;
using HomeEnergy.Modules.Devices.Models;
using HomeEnergy.Modules.Simulation.BusinessLogic;
using HomeEnergy.Modules.Simulation.Models;
using HomeEnergy.Modules.Simulation.Repositories;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace HomeEnergy.UnitTests.Simulation;

/// <summary>
/// Coordinación de las demostraciones con Python (RF-35, RNF-16; XVI-G-5; H-020): órdenes start/stop con reenvío,
/// crédito por pasos confirmados (avance), señal de vida, acuses y avisos de estado a la PWA.
/// </summary>
public sealed class CoordinadorSimulacionesTests
{
    private static readonly DateTime Ahora = new(2026, 12, 8, 18, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime InicioVirtual = new(2026, 12, 7, 6, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Sesion = Guid.NewGuid();

    private readonly FakeSimulaciones _repo = new();
    private readonly FakeCanalSimulaciones _canal = new();
    private readonly FakeNotificadorSimulacion _notificador = new();
    private readonly FakeTimeProvider _reloj = new(new DateTimeOffset(Ahora));
    private readonly CoordinadorSimulaciones _coordinador;

    public CoordinadorSimulacionesTests()
    {
        _coordinador = new CoordinadorSimulaciones(_repo, _canal, _notificador, new AvisosSimulacion(), _reloj,
            NullLogger<CoordinadorSimulaciones>.Instance);
    }

    private static ProgresoSimulacion Progreso(long? tick, string estado = "activa") =>
        new("OK", Sesion, 1, estado, tick, tick is { } t ? InicioVirtual.AddSeconds(5 * t) : null, 58.5m);

    private static TickAckMensaje Tick(long tick, int muestras = 2) =>
        new(1, Guid.NewGuid(), Sesion, tick, InicioVirtual.AddSeconds(5 * tick), "activa", 0, muestras, Ahora);

    private static SesionSimulacion Activa(long? tick) =>
        new(Sesion, 1, "activa", 60, 58.5m, InicioVirtual, tick is { } t ? InicioVirtual.AddSeconds(5 * t) : null, Ahora.AddMinutes(-1), null, tick, 1);

    [Fact]
    public async Task Avance_se_publica_al_completar_el_paso()
    {
        _repo.TickAck = Progreso(3);

        await _coordinador.ProcesarTickAckAsync(Tick(3), CancellationToken.None);

        Assert.Equal((Sesion, 3L, InicioVirtual.AddSeconds(15), 2, Ahora), _repo.LlamadaTickAck);
        var m = Assert.Single(_canal.Simulaciones);
        Assert.Equal((1, "avance", Sesion, 1, (long?)3, Ahora), (m.SchemaVersion, m.Accion, m.SesionSimulacionId, m.HogarId, m.TickConfirmado, m.EnviadoUtc));
        Assert.Equal(m.MensajeId, m.OperacionId);
        Assert.Empty(m.DeviceSnapshots);
    }

    [Fact]
    public async Task Paso_sin_muestras_integradas_no_publica_avance()
    {
        _repo.TickAck = Progreso(null);

        await _coordinador.ProcesarTickAckAsync(Tick(0), CancellationToken.None);

        Assert.Empty(_canal.Simulaciones);
    }

    [Theory]
    [InlineData(2, 0, 2)]
    [InlineData(1, -1, 2)]
    [InlineData(1, 0, 7)]
    public async Task Tick_ack_fuera_del_contrato_se_descarta_sin_tocar_la_base(int schemaVersion, long tick, int muestras)
    {
        await _coordinador.ProcesarTickAckAsync(Tick(0, muestras) with { SchemaVersion = schemaVersion, Tick = tick }, CancellationToken.None);

        Assert.Null(_repo.LlamadaTickAck);
    }

    [Fact]
    public async Task Start_pendiente_se_publica_con_las_copias_de_los_dispositivos()
    {
        var op = new OperacionSimulacion(Guid.NewGuid(), Sesion, 1, "start", 360, InicioVirtual, 1, null);
        _repo.PorEnviar = [op];
        _repo.Dispositivos = [new DispositivoSesion(1, 7, 1, 1000m, 0m, "00:00-24:00", "normal", null, false, true, "pendiente", null)];

        await _coordinador.TrabajarAsync(CancellationToken.None);

        Assert.Equal((Ahora, 5), _repo.LlamadaPorEnviar);
        var m = Assert.Single(_canal.Simulaciones);
        Assert.Equal((op.OperacionId, "start", (short?)360, (DateTime?)InicioVirtual, (long?)1, (long?)null),
            (m.OperacionId, m.Accion, m.Velocidad, m.InicioVirtualUtc, m.Revision, m.TickConfirmado));
        var d = Assert.Single(m.DeviceSnapshots);
        Assert.Equal((1, 7, 1L, 1000m, true), (d.HogarId, d.DispositivoId, d.Revision, d.Config.PotenciaBaseW, d.Config.Protegido));
        Assert.Equal(["00:00-24:00"], d.Config.PeriodosUso);
    }

    [Fact]
    public async Task Stop_se_publica_sin_copias_y_un_fallo_no_detiene_las_demas()
    {
        var falla = new OperacionSimulacion(Guid.NewGuid(), Guid.NewGuid(), 2, "stop", 60, InicioVirtual, 1, 4);
        var stop = new OperacionSimulacion(Guid.NewGuid(), Sesion, 1, "stop", 60, InicioVirtual, 1, 4);
        _repo.PorEnviar = [falla, stop];
        _canal.FallarSesion = falla.SesionSimulacionId;

        await _coordinador.TrabajarAsync(CancellationToken.None);

        var m = Assert.Single(_canal.Simulaciones);
        Assert.Equal((stop.OperacionId, "stop", 0), (m.OperacionId, m.Accion, m.DeviceSnapshots.Count));
        Assert.Equal(0, _repo.LlamadasDispositivos);
    }

    [Fact]
    public async Task Cada_segundo_repite_el_avance_de_las_sesiones_con_pasos_confirmados()
    {
        _repo.Activas = [Activa(12), Activa(null) with { Id = Guid.NewGuid() }];

        await _coordinador.TrabajarAsync(CancellationToken.None);

        Assert.Equal((Ahora, 30), _repo.LlamadaAvanzar);
        var m = Assert.Single(_canal.Simulaciones);
        Assert.Equal(("avance", Sesion, (long?)12), (m.Accion, m.SesionSimulacionId, m.TickConfirmado));
    }

    [Fact]
    public async Task Sesion_interrumpida_se_avisa_siempre_y_el_progreso_como_maximo_cada_5_s()
    {
        _repo.Avanzadas = [Progreso(4)];
        await _coordinador.TrabajarAsync(CancellationToken.None);
        _repo.Avanzadas = [Progreso(5)];
        _reloj.Advance(TimeSpan.FromSeconds(4));
        await _coordinador.TrabajarAsync(CancellationToken.None);
        _repo.Avanzadas = [Progreso(5, "interrumpida")];
        await _coordinador.TrabajarAsync(CancellationToken.None);
        _repo.Avanzadas = [Progreso(6)];
        _reloj.Advance(TimeSpan.FromSeconds(1.5));
        await _coordinador.TrabajarAsync(CancellationToken.None);

        Assert.Equal([("activa", (long?)4), ("interrumpida", 5), ("activa", 6)],
            _notificador.Estados.Select(e => (e.Evento.Estado, e.Evento.UltimoTickConfirmado)));
        Assert.All(_notificador.Estados, e => Assert.Equal((1, Sesion), (e.HogarId, e.Evento.Id)));
    }

    [Fact]
    public async Task Acuse_valido_actualiza_la_sesion_y_avisa_su_estado()
    {
        var op = Guid.NewGuid();
        _repo.Acuse = new AcuseSimulacion("CONFIRMADA", 1, "activa");
        _repo.Sesiones[Sesion] = Activa(null);

        await _coordinador.ProcesarAcuseAsync(new SimulationAckMensaje(1, Guid.NewGuid(), op, Sesion, "applied", Ahora), CancellationToken.None);

        Assert.Equal((op, Sesion, "applied", Ahora), _repo.LlamadaAcuse);
        Assert.Equal("activa", Assert.Single(_notificador.Estados).Evento.Estado);
    }

    [Theory]
    [InlineData(2, "applied")]
    [InlineData(1, "ok")]
    public async Task Acuse_fuera_del_contrato_se_descarta(int schemaVersion, string resultado)
    {
        await _coordinador.ProcesarAcuseAsync(new SimulationAckMensaje(schemaVersion, Guid.NewGuid(), Guid.NewGuid(), Sesion, resultado, Ahora), CancellationToken.None);

        Assert.Null(_repo.LlamadaAcuse);
    }

    internal sealed class FakeCanalSimulaciones : ICanalSimulador
    {
        public List<SimulationConfigMensaje> Simulaciones { get; } = [];
        public List<SyncResponseMensaje> Inventarios { get; } = [];
        public Guid? FallarSesion { get; set; }

        public Task PublicarConfigAsync(DeviceConfigMensaje mensaje, CancellationToken ct) => Task.CompletedTask;

        public Task PublicarInventarioAsync(SyncResponseMensaje mensaje, CancellationToken ct)
        {
            Inventarios.Add(mensaje);
            return Task.CompletedTask;
        }

        public Task PublicarComandoAsync(HomeEnergy.Modules.Automation.Models.DeviceCommandMensaje mensaje, CancellationToken ct) => Task.CompletedTask;

        public Task PublicarSimulacionAsync(SimulationConfigMensaje mensaje, CancellationToken ct)
        {
            if (mensaje.SesionSimulacionId == FallarSesion)
                throw new InvalidOperationException("broker no disponible");
            Simulaciones.Add(mensaje);
            return Task.CompletedTask;
        }
    }

    internal sealed class FakeNotificadorSimulacion : INotificadorSimulacion
    {
        public List<(int HogarId, EstadoSimulacionEvento Evento)> Estados { get; } = [];

        public Task EstadoSimulacionAsync(int hogarId, EstadoSimulacionEvento evento, CancellationToken ct)
        {
            Estados.Add((hogarId, evento));
            return Task.CompletedTask;
        }
    }

    internal sealed class FakeSimulaciones : ISimulacionRepository
    {
        public Dictionary<Guid, SesionSimulacion> Sesiones { get; } = [];
        public IReadOnlyList<SesionSimulacion> Activas { get; set; } = [];
        public IReadOnlyList<DispositivoSesion> Dispositivos { get; set; } = [];
        public IReadOnlyList<OperacionSimulacion> PorEnviar { get; set; } = [];
        public IReadOnlyList<ProgresoSimulacion> Avanzadas { get; set; } = [];
        public ProgresoSimulacion TickAck { get; set; } = new("IGNORADO", null, null, null, null, null, null);
        public AcuseSimulacion Acuse { get; set; } = new("IGNORADO", null, null);
        public (Guid, long, DateTime, int, DateTime)? LlamadaTickAck { get; private set; }
        public (DateTime, int)? LlamadaPorEnviar { get; private set; }
        public (DateTime, int)? LlamadaAvanzar { get; private set; }
        public (Guid, Guid, string, DateTime)? LlamadaAcuse { get; private set; }
        public int LlamadasDispositivos { get; private set; }

        public Task<string> CrearAsync(Guid id, int hogarId, IReadOnlyList<int> dispositivos, short velocidad, DateTime inicioVirtualUtc, DateTime ahoraUtc, CancellationToken ct) =>
            Task.FromResult("OK");

        public Task<SesionSimulacion?> ObtenerAsync(int hogarId, Guid id, CancellationToken ct) =>
            Task.FromResult(Sesiones.TryGetValue(id, out var s) && s.HogarId == hogarId ? s : null);

        public Task<SesionSimulacion?> ActivaAsync(int hogarId, CancellationToken ct) => Task.FromResult(Activas.FirstOrDefault(s => s.HogarId == hogarId));

        public Task<IReadOnlyList<SesionSimulacion>> ActivasAsync(CancellationToken ct) => Task.FromResult(Activas);

        public Task<IReadOnlyList<DispositivoSesion>> DispositivosAsync(Guid id, CancellationToken ct)
        {
            LlamadasDispositivos++;
            return Task.FromResult(Dispositivos);
        }

        public Task<string> DetenerAsync(int hogarId, Guid id, DateTime ahoraUtc, CancellationToken ct) => Task.FromResult("OK");

        public Task<string> EliminarAsync(int hogarId, Guid id, CancellationToken ct) => Task.FromResult("OK");

        public Task<ProgresoSimulacion> TickAckAsync(Guid id, long tick, DateTime instanteVirtualUtc, int muestras, DateTime ahoraUtc, CancellationToken ct)
        {
            LlamadaTickAck = (id, tick, instanteVirtualUtc, muestras, ahoraUtc);
            return Task.FromResult(TickAck);
        }

        public Task<IReadOnlyList<ProgresoSimulacion>> AvanzarAsync(DateTime ahoraUtc, int plazoSegundos, CancellationToken ct)
        {
            LlamadaAvanzar = (ahoraUtc, plazoSegundos);
            return Task.FromResult(Avanzadas);
        }

        public Task<IReadOnlyList<OperacionSimulacion>> PorEnviarAsync(DateTime ahoraUtc, int reintentoSegundos, CancellationToken ct)
        {
            LlamadaPorEnviar = (ahoraUtc, reintentoSegundos);
            return Task.FromResult(PorEnviar);
        }

        public Task<AcuseSimulacion> AcuseAsync(Guid operacionId, Guid sesionSimulacionId, string resultado, DateTime ahoraUtc, CancellationToken ct)
        {
            LlamadaAcuse = (operacionId, sesionSimulacionId, resultado, ahoraUtc);
            return Task.FromResult(Acuse);
        }
    }
}
