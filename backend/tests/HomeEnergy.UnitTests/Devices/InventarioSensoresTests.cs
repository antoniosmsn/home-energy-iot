using HomeEnergy.Modules.Devices.BusinessLogic;
using HomeEnergy.Modules.Devices.Models;
using HomeEnergy.Modules.Devices.Repositories;
using HomeEnergy.Modules.Simulation.Models;
using HomeEnergy.UnitTests.Simulation;
using HomeEnergy.Modules.Telemetry.Models;
using HomeEnergy.UnitTests.Telemetry;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace HomeEnergy.UnitTests.Devices;

/// <summary>Propagación del inventario al simulador (RF-32, RNF-15; XVI-G-3): envío, vencimiento, acuses y sincronización.</summary>
public sealed class InventarioSensoresTests
{
    private static readonly DateTime Ahora = new(2026, 12, 8, 18, 0, 0, DateTimeKind.Utc);

    private readonly FakeOperaciones _repo = new();
    private readonly FakeCanal _canal = new();
    private readonly MonitorSensoresTests.FakeNotifier _notifier = new();
    private readonly CoordinadorSimulacionesTests.FakeSimulaciones _simulaciones = new();
    private readonly InventarioSensores _inventario;

    public InventarioSensoresTests()
    {
        _inventario = new InventarioSensores(_repo, _simulaciones, _canal, _notifier, new FakeTimeProvider(new DateTimeOffset(Ahora)),
            NullLogger<InventarioSensores>.Instance);
    }

    private static OperacionSensor Upsert(int dispositivoId = 7, long revision = 2) =>
        new(Guid.NewGuid(), 1, dispositivoId, revision, "upsert", 120.5m, 10m, "06:00-08:00,18:00-22:00", "normal", true, false, false, 1);

    private static OperacionSensor Delete(int dispositivoId = 8) =>
        new(Guid.NewGuid(), 1, dispositivoId, 3, "delete", null, null, null, null, null, null, null, 1);

    [Fact]
    public async Task Publica_cada_operacion_por_enviar_con_su_configuracion_y_el_delete_sin_ella()
    {
        var (upsert, delete) = (Upsert(), Delete());
        _repo.PorEnviar = [upsert, delete];

        await _inventario.PublicarPendientesAsync(CancellationToken.None);

        Assert.Equal((Ahora, 5), _repo.LlamadaPorEnviar);
        Assert.Equal(2, _canal.Configs.Count);
        var c = _canal.Configs[0];
        Assert.Equal((1, upsert.OperacionId!.Value, 1, 7, 2L, "upsert", Ahora), (c.SchemaVersion, c.OperacionId, c.HogarId, c.DispositivoId, c.Revision, c.Accion, c.EnviadoUtc));
        Assert.Equal((120.5m, 10m, "normal", (bool?)true, false, false),
            (c.Config!.PotenciaBaseW, c.Config.VariacionPct, c.Config.Escenario, c.Config.EstadoConfirmado, c.Config.BloqueadoPorLimite, c.Config.Protegido));
        Assert.Equal(["06:00-08:00", "18:00-22:00"], c.Config.PeriodosUso);
        Assert.Equal(("delete", (ConfigSensor?)null), (_canal.Configs[1].Accion, _canal.Configs[1].Config));
        Assert.NotEqual(c.MensajeId, _canal.Configs[1].MensajeId);
    }

    [Fact]
    public async Task Si_falla_una_publicacion_sigue_con_las_demas()
    {
        _repo.PorEnviar = [Upsert(7), Upsert(9)];
        _canal.FallarDispositivo = 7;

        await _inventario.PublicarPendientesAsync(CancellationToken.None);

        Assert.Equal(9, Assert.Single(_canal.Configs).DispositivoId);
    }

    [Fact]
    public async Task Las_operaciones_vencidas_a_los_30_s_avisan_el_error_del_sensor()
    {
        _repo.Vencidas = [new CambioSensorOperacion(1, 7, 2, "error", Ahora)];

        await _inventario.PublicarPendientesAsync(CancellationToken.None);

        Assert.Equal((Ahora, 30), _repo.LlamadaVencer);
        Assert.Equal((1, (Guid?)null, new EstadoSensorEvento(7, "error", 2, "normal", Ahora)), Assert.Single(_notifier.Estados));
    }

    [Fact]
    public async Task Acuse_que_activa_el_sensor_lo_avisa_a_la_PWA()
    {
        var op = Guid.NewGuid();
        _repo.Acuse = new AcuseOperacion("CONFIRMADA", 1, 7, 2, "activo", Ahora);

        await _inventario.ProcesarAcuseAsync(new DeviceAckMensaje(1, Guid.NewGuid(), op, 7, 2, "applied", Ahora), CancellationToken.None);

        Assert.Equal((op, 7, 2L, "applied", (string?)null, Ahora), _repo.LlamadaAcuse);
        Assert.Equal((1, (Guid?)null, new EstadoSensorEvento(7, "activo", 2, "normal", Ahora)), Assert.Single(_notifier.Estados));
    }

    [Fact]
    public async Task Acuse_sin_cambio_de_estado_no_avisa()
    {
        _repo.Acuse = new AcuseOperacion("IGNORADO", null, null, null, null, null);

        await _inventario.ProcesarAcuseAsync(new DeviceAckMensaje(1, Guid.NewGuid(), Guid.NewGuid(), 7, 1, "applied", Ahora), CancellationToken.None);

        Assert.Empty(_notifier.Estados);
    }

    [Theory]
    [InlineData(2, "applied")]
    [InlineData(1, "aplicado")]
    public async Task Acuse_fuera_del_contrato_se_descarta_sin_tocar_la_base(int schemaVersion, string resultado)
    {
        await _inventario.ProcesarAcuseAsync(new DeviceAckMensaje(schemaVersion, Guid.NewGuid(), Guid.NewGuid(), 7, 1, resultado, Ahora), CancellationToken.None);

        Assert.Null(_repo.LlamadaAcuse);
    }

    [Fact]
    public async Task Sync_request_responde_la_instantanea_autorizada_con_la_misma_solicitud()
    {
        var solicitud = Guid.NewGuid();
        _repo.Inventario = [Upsert(7, 4) with { OperacionId = null }];

        await _inventario.ResponderSyncAsync(new SyncRequestMensaje(1, Guid.NewGuid(), solicitud, Ahora), CancellationToken.None);

        var r = Assert.Single(_canal.Inventarios);
        Assert.Equal((1, solicitud, Ahora), (r.SchemaVersion, r.SolicitudId, r.EnviadoUtc));
        var d = Assert.Single(r.Devices);
        Assert.Equal((1, 7, 4L, 120.5m, "normal"), (d.HogarId, d.DispositivoId, d.Revision, d.Config.PotenciaBaseW, d.Config.Escenario));
        Assert.Empty(r.ActiveSimulations);
        Assert.True(r.InventarioRevision > 0);
    }

    [Fact]
    public async Task Sync_request_incluye_las_sesiones_activas_con_sus_copias()
    {
        var sesion = Guid.NewGuid();
        var inicio = new DateTime(2026, 12, 7, 6, 0, 0, DateTimeKind.Utc);
        _simulaciones.Activas = [new SesionSimulacion(sesion, 1, "activa", 360, null, inicio, null, Ahora, null, 9, 1)];
        _simulaciones.Dispositivos = [new DispositivoSesion(1, 7, 1, 34m, 10m, "00:00-24:00", "normal", null, false, true, "activo", null)];

        await _inventario.ResponderSyncAsync(new SyncRequestMensaje(1, Guid.NewGuid(), Guid.NewGuid(), Ahora), CancellationToken.None);

        var s = Assert.Single(Assert.Single(_canal.Inventarios).ActiveSimulations);
        Assert.Equal((sesion, 1, (short)360, inicio, 1L, (long?)9), (s.SesionSimulacionId, s.HogarId, s.Velocidad, s.InicioVirtualUtc, s.Revision, s.TickConfirmado));
        Assert.Equal((7, 34m), (Assert.Single(s.DeviceSnapshots).DispositivoId, s.DeviceSnapshots[0].Config.PotenciaBaseW));
    }

    private sealed class FakeOperaciones : IOperacionSensorRepository
    {
        public IReadOnlyList<OperacionSensor> PorEnviar { get; set; } = [];
        public IReadOnlyList<CambioSensorOperacion> Vencidas { get; set; } = [];
        public IReadOnlyList<OperacionSensor> Inventario { get; set; } = [];
        public AcuseOperacion Acuse { get; set; } = new("IGNORADO", null, null, null, null, null);
        public (DateTime, int)? LlamadaPorEnviar { get; private set; }
        public (DateTime, int)? LlamadaVencer { get; private set; }
        public (Guid, int, long, string, string?, DateTime)? LlamadaAcuse { get; private set; }

        public Task<IReadOnlyList<OperacionSensor>> PorEnviarAsync(DateTime ahoraUtc, int reintentoSegundos, CancellationToken ct)
        {
            LlamadaPorEnviar = (ahoraUtc, reintentoSegundos);
            return Task.FromResult(PorEnviar);
        }

        public Task<IReadOnlyList<CambioSensorOperacion>> VencerAsync(DateTime ahoraUtc, int plazoSegundos, CancellationToken ct)
        {
            LlamadaVencer = (ahoraUtc, plazoSegundos);
            return Task.FromResult(Vencidas);
        }

        public Task<AcuseOperacion> AcuseAsync(Guid operacionId, int dispositivoId, long revision, string resultado, string? error, DateTime ahoraUtc, CancellationToken ct)
        {
            LlamadaAcuse = (operacionId, dispositivoId, revision, resultado, error, ahoraUtc);
            return Task.FromResult(Acuse);
        }

        public Task<IReadOnlyList<OperacionSensor>> InventarioAsync(CancellationToken ct) => Task.FromResult(Inventario);
    }

    private sealed class FakeCanal : ICanalSimulador
    {
        public List<DeviceConfigMensaje> Configs { get; } = [];
        public List<SyncResponseMensaje> Inventarios { get; } = [];
        public int? FallarDispositivo { get; set; }

        public Task PublicarConfigAsync(DeviceConfigMensaje mensaje, CancellationToken ct)
        {
            if (mensaje.DispositivoId == FallarDispositivo)
                throw new InvalidOperationException("broker no disponible");
            Configs.Add(mensaje);
            return Task.CompletedTask;
        }

        public Task PublicarInventarioAsync(SyncResponseMensaje mensaje, CancellationToken ct)
        {
            Inventarios.Add(mensaje);
            return Task.CompletedTask;
        }

        public Task PublicarComandoAsync(HomeEnergy.Modules.Automation.Models.DeviceCommandMensaje mensaje, CancellationToken ct) => Task.CompletedTask;

        public Task PublicarSimulacionAsync(SimulationConfigMensaje mensaje, CancellationToken ct) => Task.CompletedTask;
    }
}
