using HomeEnergy.Modules.Automation.BusinessLogic;
using HomeEnergy.Modules.Automation.Models;
using HomeEnergy.Modules.Automation.Repositories;
using HomeEnergy.UnitTests.Telemetry;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace HomeEnergy.UnitTests.Automation;

/// <summary>Ejecución de horarios (RF-23): cada comando creado se avisa pendiente y se publica; un fallo no detiene el resto.</summary>
public sealed class HorariosServiceTests
{
    private static readonly DateTime Ahora = new(2026, 12, 7, 18, 0, 10, DateTimeKind.Utc);
    private readonly FakeHorarios _horarios = new();
    private readonly FakePublicador _publicador = new();
    private readonly MonitorSensoresTests.FakeNotifier _notifier = new();
    private readonly HorariosService _service;

    public HorariosServiceTests() =>
        _service = new HorariosService(_horarios, _publicador, _notifier, new FakeTimeProvider(new DateTimeOffset(Ahora)), NullLogger<HorariosService>.Instance);

    [Fact]
    public async Task Ejecutar_avisa_pendiente_y_publica_cada_comando_aunque_uno_falle()
    {
        var (a, b) = (Guid.NewGuid(), Guid.NewGuid());
        _horarios.Ejecutados = [new HorarioEjecutado(a, 1, 7, "apagar"), new HorarioEjecutado(b, 2, 9, "encender")];
        _publicador.Fallar = a;

        await _service.EjecutarPendientesAsync(CancellationToken.None);

        Assert.Equal(Ahora, _horarios.Consultado);
        Assert.Equal([b], _publicador.Publicados);
        Assert.Equal(
            [(1, (Guid?)null, new ComandoEvento(a, 7, "apagar", "horario", "pendiente", null, false, "normal")),
             (2, (Guid?)null, new ComandoEvento(b, 9, "encender", "horario", "pendiente", null, false, "normal"))],
            _notifier.Comandos);
    }

    [Fact]
    public async Task Ejecutar_demostraciones_avisa_en_el_contexto_de_la_sesion()
    {
        var (cmd, sesion) = (Guid.NewGuid(), Guid.NewGuid());
        _horarios.Demostraciones = [new HorarioDemostracionEjecutado(cmd, 1, 7, sesion, "apagar")];

        await _service.EjecutarDemostracionesAsync(CancellationToken.None);

        Assert.Equal(Ahora, _horarios.Consultado);
        Assert.Equal([cmd], _publicador.Publicados);
        Assert.Equal([(1, (Guid?)sesion, new ComandoEvento(cmd, 7, "apagar", "horario", "pendiente", null, false, $"sim:{sesion}"))],
            _notifier.Comandos);
    }

    private sealed class FakePublicador : IPublicadorComandos
    {
        public Guid? Fallar { get; set; }
        public List<Guid> Publicados { get; } = [];

        public Task PublicarAsync(Guid comandoId, CancellationToken ct)
        {
            if (comandoId == Fallar) throw new InvalidOperationException("broker caído");
            Publicados.Add(comandoId);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeHorarios : IHorarioRepository
    {
        public IReadOnlyList<HorarioEjecutado> Ejecutados { get; set; } = [];
        public IReadOnlyList<HorarioDemostracionEjecutado> Demostraciones { get; set; } = [];
        public DateTime? Consultado { get; private set; }

        public Task<IReadOnlyList<HorarioDemostracionEjecutado>> EjecutarDemostracionesAsync(DateTime ahoraUtc, CancellationToken ct)
        {
            Consultado = ahoraUtc;
            return Task.FromResult(Demostraciones);
        }

        public Task<IReadOnlyList<HorarioEjecutado>> EjecutarPendientesAsync(DateTime ahoraUtc, CancellationToken ct)
        {
            Consultado = ahoraUtc;
            return Task.FromResult(Ejecutados);
        }

        public Task<IReadOnlyList<Horario>?> ListarAsync(int hogarId, int dispositivoId, CancellationToken ct) => throw new NotSupportedException();
        public Task<GuardadoHorario> GuardarAsync(int hogarId, int? usuarioId, int dispositivoId, int? horarioId, SolicitudHorario s, DateTime ahoraUtc,
            CancellationToken ct) => throw new NotSupportedException();
        public Task<string> EliminarAsync(int hogarId, int? usuarioId, int dispositivoId, int horarioId, CancellationToken ct) => throw new NotSupportedException();
    }
}
