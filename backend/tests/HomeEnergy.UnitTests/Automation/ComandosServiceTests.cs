using HomeEnergy.Modules;
using HomeEnergy.Modules.Automation.BusinessLogic;
using HomeEnergy.Modules.Automation.Models;
using HomeEnergy.Modules.Automation.Repositories;
using HomeEnergy.Modules.Devices.BusinessLogic;
using HomeEnergy.Modules.Devices.Models;
using HomeEnergy.Modules.Simulation.Models;
using HomeEnergy.UnitTests.Telemetry;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace HomeEnergy.UnitTests.Automation;

/// <summary>Publicación, vencimiento y acuses de comandos (RF-24, RF-31, RNF-08; CP-08 a nivel de lógica).</summary>
public sealed class ComandosServiceTests
{
    private static readonly DateTime Ahora = new(2026, 12, 8, 18, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Id = Guid.Parse("7f8a3c51-1b22-4f0e-9a4c-0d3e2b1a5c66");

    private readonly FakeComandos _repo = new();
    private readonly FakeCanal _canal = new();
    private readonly MonitorSensoresTests.FakeNotifier _notifier = new();
    private readonly ComandosService _service;

    public ComandosServiceTests() =>
        _service = new ComandosService(_repo, _canal, _notifier, new FakeTimeProvider(new DateTimeOffset(Ahora)), NullLogger<ComandosService>.Instance);

    private static ComandoPorEnviar PorEnviar() => new(Id, 1, 7, null, 3, 5, "apagar", "manual", Ahora.AddSeconds(10), false);

    private static CommandAckMensaje Ack(string resultado = "applied", int schema = 1, Guid? comando = null) =>
        new(schema, Guid.NewGuid(), comando ?? Id, 1, 7, null, 3, 5, resultado, false, Ahora, Ahora, null);

    [Fact]
    public async Task Solicitar_creado_publica_enseguida_el_comando_con_su_secuencia()
    {
        _repo.Solicitud = new ResultadoSolicitud("CREADO", Id, 7, "apagar", "manual", "pendiente", 5, Ahora);
        _repo.Envios.Enqueue([PorEnviar()]);

        var r = await _service.SolicitarAsync(1, 7, new SolicitudComando("apagar", false, null, null), CancellationToken.None);

        var ok = Assert.IsType<ResultadoComando.Aceptado>(r);
        Assert.Equal(Id, ok.Comando.ComandoId);
        Assert.Equal(Id, _repo.EnvioPedido);
        var m = Assert.Single(_canal.Comandos);
        Assert.Equal((Id, 1, 7, (Guid?)null, 3L, 5L, "apagar", "manual", Ahora.AddSeconds(10), false),
            (m.ComandoId, m.HogarId, m.DispositivoId, m.SesionSimulacionId, m.Revision, m.Secuencia, m.Accion, m.Origen, m.ExpiraUtc, m.Desbloqueo));
        var aviso = Assert.Single(_notifier.Comandos);
        Assert.Equal("pendiente", aviso.Evento.Estado);
    }

    [Theory]
    [InlineData("NO_ENCONTRADO", typeof(ResultadoComando.NoEncontrado))]
    [InlineData("NO_CONTROLABLE", typeof(ResultadoComando.Rechazado))]
    [InlineData("PENDIENTE", typeof(ResultadoComando.Conflicto))]
    [InlineData("REQUIERE_CONFIRMACION", typeof(ResultadoComando.Conflicto))]
    [InlineData("CONFLICTO_SOLICITUD", typeof(ResultadoComando.Conflicto))]
    public async Task Solicitar_rechazado_no_publica(string resultado, Type esperado)
    {
        _repo.Solicitud = new ResultadoSolicitud(resultado, null, null, null, null, null, null, null);

        var r = await _service.SolicitarAsync(1, 7, new SolicitudComando("encender", false, null, null), CancellationToken.None);

        Assert.IsType(esperado, r);
        Assert.Empty(_canal.Comandos);
        Assert.Null(_repo.EnvioPedido);
    }

    [Fact]
    public async Task Vencidos_avisan_CommandStatusChanged_sin_respuesta()
    {
        _repo.Vencidos = [new ComandoVencido(Id, 1, 7, null, "apagar", "manual", "sin_respuesta", true, false)];

        await _service.PublicarPendientesAsync(CancellationToken.None);

        var (hogar, sesion, e) = Assert.Single(_notifier.Comandos);
        Assert.Equal((1, (Guid?)null), (hogar, sesion));
        Assert.Equal(new ComandoEvento(Id, 7, "apagar", "manual", "sin_respuesta", true, false, "normal"), e);
    }

    [Fact]
    public async Task Publicacion_fallida_no_interrumpe_el_ciclo()
    {
        _repo.Envios.Enqueue([PorEnviar(), PorEnviar() with { ComandoId = Guid.NewGuid(), DispositivoId = 8 }]);
        _canal.FallarPrimero = true;

        await _service.PublicarPendientesAsync(CancellationToken.None);

        Assert.Equal(8, Assert.Single(_canal.Comandos).DispositivoId);
    }

    [Fact]
    public async Task Acuse_confirmado_avisa_el_estado_del_equipo()
    {
        _repo.Acuse = new AcuseComando("CONFIRMADO", Id, 1, 7, null, "apagar", "manual", "confirmado", false, false);

        await _service.ProcesarAcuseAsync(Ack(), CancellationToken.None);

        Assert.Equal((Id, 1, 7, 5L, "applied", (bool?)false), _repo.AcuseRecibido);
        Assert.Equal(new ComandoEvento(Id, 7, "apagar", "manual", "confirmado", false, false, "normal"), Assert.Single(_notifier.Comandos).Evento);
    }

    [Fact]
    public async Task Acuse_ignorado_no_avisa()
    {
        _repo.Acuse = new AcuseComando("IGNORADO", null, null, null, null, null, null, null, null, null);

        await _service.ProcesarAcuseAsync(Ack(), CancellationToken.None);

        Assert.Empty(_notifier.Comandos);
    }

    [Theory]
    [InlineData(2, "applied", false)]
    [InlineData(1, "ignored", false)]
    [InlineData(1, "applied", null)]
    public async Task Acuse_fuera_del_contrato_se_descarta(int schema, string resultado, bool? estado)
    {
        await _service.ProcesarAcuseAsync(Ack(resultado, schema) with { EstadoConfirmado = estado }, CancellationToken.None);

        Assert.Null(_repo.AcuseRecibido);
    }

    private sealed class FakeComandos : IComandoRepository
    {
        public ResultadoSolicitud? Solicitud { get; set; }
        public Queue<IReadOnlyList<ComandoPorEnviar>> Envios { get; } = new();
        public IReadOnlyList<ComandoVencido> Vencidos { get; set; } = [];
        public AcuseComando? Acuse { get; set; }
        public Guid? EnvioPedido { get; private set; }
        public (Guid, int, int, long, string, bool?)? AcuseRecibido { get; private set; }

        public Task<ResultadoSolicitud> SolicitarAsync(Guid comandoId, int hogarId, int dispositivoId, SolicitudComando s, DateTime ahoraUtc, CancellationToken ct) =>
            Task.FromResult(Solicitud!);

        public Task<IReadOnlyList<ComandoVencido>> VencerAsync(DateTime ahoraUtc, CancellationToken ct) => Task.FromResult(Vencidos);

        public Task<IReadOnlyList<ComandoPorEnviar>> PorEnviarAsync(DateTime ahoraUtc, int reintentoSegundos, Guid? comandoId, CancellationToken ct)
        {
            EnvioPedido ??= comandoId;
            return Task.FromResult(Envios.Count > 0 ? Envios.Dequeue() : (IReadOnlyList<ComandoPorEnviar>)[]);
        }

        public Task<AcuseComando> AcuseAsync(CommandAckMensaje a, DateTime ahoraUtc, CancellationToken ct)
        {
            AcuseRecibido = (a.ComandoId, a.HogarId, a.DispositivoId, a.Secuencia, a.Resultado, a.EstadoConfirmado);
            return Task.FromResult(Acuse!);
        }

        public Task<Pagina<Comando>> ListarAsync(int hogarId, FiltroComandos filtro, CancellationToken ct) => throw new NotSupportedException();
        public Task<Comando?> ObtenerAsync(int hogarId, Guid comandoId, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class FakeCanal : ICanalSimulador
    {
        public List<DeviceCommandMensaje> Comandos { get; } = [];
        public bool FallarPrimero { get; set; }

        public Task PublicarComandoAsync(DeviceCommandMensaje mensaje, CancellationToken ct)
        {
            if (FallarPrimero)
            {
                FallarPrimero = false;
                throw new InvalidOperationException("broker caído");
            }
            Comandos.Add(mensaje);
            return Task.CompletedTask;
        }

        public Task PublicarConfigAsync(DeviceConfigMensaje mensaje, CancellationToken ct) => Task.CompletedTask;
        public Task PublicarInventarioAsync(SyncResponseMensaje mensaje, CancellationToken ct) => Task.CompletedTask;
        public Task PublicarSimulacionAsync(SimulationConfigMensaje mensaje, CancellationToken ct) => Task.CompletedTask;
    }
}
