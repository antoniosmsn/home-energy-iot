using HomeEnergy.Modules.Telemetry.BusinessLogic;
using HomeEnergy.Modules.Telemetry.Models;
using HomeEnergy.Modules.Telemetry.Repositories;
using Microsoft.Extensions.Time.Testing;

namespace HomeEnergy.UnitTests.Telemetry;

/// <summary>Barrido de sensores desconectados (RF-11): umbral de 15 s con el reloj real y un evento por cambio.</summary>
public sealed class MonitorSensoresTests
{
    private static readonly DateTimeOffset Ahora = new(2026, 12, 7, 18, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Marca_con_el_umbral_de_15_s_y_notifica_cada_cambio_en_su_contexto()
    {
        var sesion = Guid.NewGuid();
        var repo = new FakeEstadoSensorRepository([new CambioEstadoSensor(1, 7, null, 3, Ahora.UtcDateTime), new CambioEstadoSensor(2, 9, sesion, 1, Ahora.UtcDateTime)]);
        var notifier = new FakeNotifier();
        var monitor = new MonitorSensores(repo, notifier, new FakeTimeProvider(Ahora));

        await monitor.EjecutarAsync(CancellationToken.None);

        Assert.Equal((Ahora.UtcDateTime, 15), repo.Llamada);
        Assert.Equal(
            [(1, (Guid?)null, new EstadoSensorEvento(7, "desconectado", 3, "normal", Ahora.UtcDateTime)), (2, sesion, new EstadoSensorEvento(9, "desconectado", 1, $"sim:{sesion}", Ahora.UtcDateTime))],
            notifier.Estados);
    }

    [Fact]
    public async Task El_desde_que_vuelve_de_SQL_sin_zona_se_avisa_como_UTC()
    {
        var sinZona = DateTime.SpecifyKind(Ahora.UtcDateTime, DateTimeKind.Unspecified);
        var notifier = new FakeNotifier();
        var monitor = new MonitorSensores(new FakeEstadoSensorRepository([new CambioEstadoSensor(1, 7, null, 3, sinZona)]), notifier, new FakeTimeProvider(Ahora));

        await monitor.EjecutarAsync(CancellationToken.None);

        Assert.Equal(DateTimeKind.Utc, notifier.Estados.Single().Item3.DesdeUtc.Kind);
    }

    private sealed class FakeEstadoSensorRepository(IReadOnlyList<CambioEstadoSensor> cambios) : IEstadoSensorRepository
    {
        public (DateTime, int)? Llamada { get; private set; }

        public Task<IReadOnlyList<CambioEstadoSensor>> MarcarDesconectadosAsync(DateTime ahoraUtc, int umbralSegundos, CancellationToken ct)
        {
            Llamada = (ahoraUtc, umbralSegundos);
            return Task.FromResult(cambios);
        }
    }

    internal sealed class FakeNotifier : IConsumoNotifier
    {
        public List<(int HogarId, Guid? Sesion, EstadoSensorEvento Evento)> Estados { get; } = [];
        public List<(int HogarId, Guid? Sesion, ConsumoActualizadoEvento Evento)> Consumos { get; } = [];
        public List<(int HogarId, Guid? Sesion, HomeEnergy.Modules.Alerts.Models.AlertaEvento Evento)> Alertas { get; } = [];
        public List<(int HogarId, Guid? Sesion, HomeEnergy.Modules.Automation.Models.ComandoEvento Evento)> Comandos { get; } = [];

        public Task ComandoCambiadoAsync(int hogarId, Guid? sesionSimulacionId, HomeEnergy.Modules.Automation.Models.ComandoEvento evento, CancellationToken cancellationToken)
        {
            Comandos.Add((hogarId, sesionSimulacionId, evento));
            return Task.CompletedTask;
        }

        public bool FallarConsumo { get; set; }

        public Task ConsumoActualizadoAsync(int hogarId, Guid? sesionSimulacionId, ConsumoActualizadoEvento evento, CancellationToken cancellationToken)
        {
            if (FallarConsumo)
                throw new InvalidOperationException("SignalR no disponible");
            Consumos.Add((hogarId, sesionSimulacionId, evento));
            return Task.CompletedTask;
        }

        public Task EstadoSensorCambiadoAsync(int hogarId, Guid? sesionSimulacionId, EstadoSensorEvento evento, CancellationToken cancellationToken)
        {
            Estados.Add((hogarId, sesionSimulacionId, evento));
            return Task.CompletedTask;
        }

        public Task AlertaCreadaAsync(int hogarId, Guid? sesionSimulacionId, HomeEnergy.Modules.Alerts.Models.AlertaEvento evento, CancellationToken cancellationToken)
        {
            Alertas.Add((hogarId, sesionSimulacionId, evento));
            return Task.CompletedTask;
        }
    }
}
