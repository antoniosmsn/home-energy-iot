using HomeEnergy.Modules;
using HomeEnergy.Modules.Alerts.Models;
using HomeEnergy.Modules.Alerts.Repositories;
using HomeEnergy.Modules.Audit.Repositories;
using HomeEnergy.Modules.Automation.BusinessLogic;
using HomeEnergy.Modules.Telemetry.BusinessLogic;
using HomeEnergy.Modules.Telemetry.Models;
using HomeEnergy.Modules.Telemetry.Repositories;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace HomeEnergy.UnitTests.Telemetry;

/// <summary>Validación y procesamiento de una muestra (RF-09, RF-10, RNF-08; CP-03 y CP-04 a nivel de lógica).</summary>
public sealed class TelemetryServiceTests
{
    private static readonly DateTime Ahora = new(2026, 12, 7, 18, 0, 1, DateTimeKind.Utc);

    private readonly FakeMedicionRepository _mediciones = new();
    private readonly FakeBitacora _bitacora = new();
    private readonly MonitorSensoresTests.FakeNotifier _notifier = new();
    private readonly FakeTimeProvider _reloj = new(new DateTimeOffset(Ahora));
    private readonly FakeAlertas _alertas = new();
    private readonly FakePublicador _publicador = new();
    private readonly TelemetryService _service;

    public TelemetryServiceTests()
    {
        _service = new TelemetryService(_mediciones, _bitacora, _notifier, _reloj, NullLogger<TelemetryService>.Instance,
            new HomeEnergy.Modules.Simulation.BusinessLogic.AvisosSimulacion(), _alertas, _publicador);
    }

    private static MedicionMensaje Muestra(decimal potenciaW = 1000m, int hogarId = 1, int dispositivoId = 7, int schemaVersion = 1, Guid? mensajeId = null) =>
        new(schemaVersion, mensajeId ?? Guid.NewGuid(), hogarId, dispositivoId, SesionSimulacionId: null, Revision: 1,
            InstanteUtc: new DateTime(2026, 12, 7, 18, 0, 0, DateTimeKind.Utc), RecibidoVirtualSec: null,
            PotenciaW: potenciaW, EnviadoUtc: new DateTime(2026, 12, 7, 18, 0, 0, DateTimeKind.Utc));

    private Task<ResultadoMedicion> Procesar(MedicionMensaje m, string topicHogar = "1", string topicDispositivo = "7") =>
        _service.ProcesarAsync(topicHogar, topicDispositivo, m, CancellationToken.None);

    [Fact]
    public async Task Procesar_muestra_valida_registra_y_notifica_con_el_consumo_de_hoy()
    {
        _mediciones.Siguiente = new RegistroMedicion("INSERTADA", null, 42, Integrada: true, ConsumoHoyKWh: 0.25m, CambioAActivo: false);
        var m = Muestra(482.5m);

        var r = await Procesar(m);

        var aceptada = Assert.IsType<ResultadoMedicion.Aceptada>(r);
        Assert.Equal(42, aceptada.MedicionId);
        var guardada = Assert.Single(_mediciones.Registradas);
        Assert.Equal(m.MensajeId, guardada.Mensaje.MensajeId);
        Assert.Equal(Ahora, guardada.RecibidoUtc);
        var (hogarId, sesion, evento) = Assert.Single(_notifier.Consumos);
        Assert.Equal((1, (Guid?)null), (hogarId, sesion));
        Assert.Equal(new ConsumoActualizadoEvento(7, 482.5m, 0.25m, m.InstanteUtc, "normal"), evento);
        Assert.Empty(_bitacora.Eventos);
    }

    [Fact]
    public async Task Muestra_que_reactiva_el_sensor_emite_SensorStatusChanged_despues_del_consumo()
    {
        // La muestra trae la revisión 2 pero la vigente es la 4: el evento informa la vigente.
        _mediciones.Siguiente = new RegistroMedicion("INSERTADA", null, 5, Integrada: true, ConsumoHoyKWh: 0m, CambioAActivo: true, Revision: 4);

        await Procesar(Muestra() with { Revision = 2 });

        Assert.Equal((1, (Guid?)null, new EstadoSensorEvento(7, "activo", 4, "normal", Ahora)), Assert.Single(_notifier.Estados));
        Assert.Single(_notifier.Consumos);
    }

    [Fact]
    public async Task Muestra_de_demostracion_que_reactiva_el_sensor_avisa_al_grupo_de_su_sesion()
    {
        var sesion = Guid.NewGuid();
        _mediciones.Siguiente = new RegistroMedicion("INSERTADA", null, 5, Integrada: true, ConsumoHoyKWh: 0m, CambioAActivo: true, Revision: 1);

        await Procesar(Muestra() with { SesionSimulacionId = sesion });

        Assert.Equal((1, (Guid?)sesion, new EstadoSensorEvento(7, "activo", 1, $"sim:{sesion}", Ahora)), Assert.Single(_notifier.Estados));
        Assert.Equal($"sim:{sesion}", Assert.Single(_notifier.Consumos).Evento.Contexto);
    }

    [Fact]
    public async Task Si_falla_el_aviso_de_consumo_igual_se_avisa_el_estado_del_sensor()
    {
        _mediciones.Siguiente = new RegistroMedicion("INSERTADA", null, 5, Integrada: true, ConsumoHoyKWh: 0m, CambioAActivo: true, Revision: 1);
        _notifier.FallarConsumo = true;

        var r = await Procesar(Muestra());

        Assert.IsType<ResultadoMedicion.Aceptada>(r);
        Assert.Single(_notifier.Estados);
    }

    [Fact]
    public async Task Procesar_muestra_de_una_sesion_de_simulacion_avisa_solo_al_grupo_de_su_sesion()
    {
        var sesion = Guid.NewGuid();
        _mediciones.Siguiente = new RegistroMedicion("INSERTADA", null, 3, Integrada: true, ConsumoHoyKWh: 0.5m, CambioAActivo: false);
        var m = Muestra() with { SesionSimulacionId = sesion };

        var r = await Procesar(m);

        Assert.IsType<ResultadoMedicion.Aceptada>(r);
        Assert.Single(_mediciones.Registradas);
        Assert.Equal((1, (Guid?)sesion, new ConsumoActualizadoEvento(7, 1000m, 0.5m, m.InstanteUtc, $"sim:{sesion}")), Assert.Single(_notifier.Consumos));
    }

    [Fact]
    public async Task Consumo_de_una_demostracion_se_avisa_como_maximo_cada_5_s_por_dispositivo_y_el_normal_siempre()
    {
        var sesion = Guid.NewGuid();
        var avisos = new List<Guid?>();
        foreach (var (m, segundos) in new[]
                 {
                     (Muestra() with { SesionSimulacionId = sesion }, 0.0),
                     (Muestra() with { SesionSimulacionId = sesion }, 4.0),
                     (Muestra(dispositivoId: 8) with { SesionSimulacionId = sesion }, 0.0),
                     (Muestra(), 0.0),
                     (Muestra(), 0.0),
                     (Muestra() with { SesionSimulacionId = sesion }, 1.0),
                 })
        {
            _reloj.Advance(TimeSpan.FromSeconds(segundos));
            _mediciones.Siguiente = new RegistroMedicion("INSERTADA", null, 3, Integrada: true, ConsumoHoyKWh: 0.5m, CambioAActivo: false);
            await Procesar(m, topicDispositivo: m.DispositivoId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        Assert.Equal([(sesion, 7), (sesion, 8), (null, 7), (null, 7), (sesion, 7)],
            _notifier.Consumos.Select(c => (c.Sesion, c.Evento.DispositivoId)));
    }

    [Fact]
    public async Task Procesar_duplicada_no_notifica()
    {
        _mediciones.Siguiente = new RegistroMedicion("DUPLICADA", null, null, false, 0m, false);

        var r = await Procesar(Muestra());

        Assert.IsType<ResultadoMedicion.Duplicada>(r);
        Assert.Empty(_notifier.Consumos);
    }

    [Fact]
    public async Task CP04_rechazo_del_SP_se_descarta_y_queda_en_la_bitacora()
    {
        _mediciones.Siguiente = new RegistroMedicion("RECHAZADA", "el dispositivo no pertenece al hogar indicado", null, false, 0m, false);

        var r = await Procesar(Muestra());

        var d = Assert.IsType<ResultadoMedicion.Descartada>(r);
        Assert.Contains("hogar", d.Motivo);
        Assert.Empty(_notifier.Consumos);
        var e = Assert.Single(_bitacora.Eventos);
        Assert.Equal(("MEDICION_DESCARTADA", "mqtt"), (e.Evento, e.Origen));
        Assert.Contains("hogar", e.Detalle);
    }

    [Fact]
    public async Task CP04_potencia_negativa_se_descarta_sin_registrar_y_queda_en_la_bitacora()
    {
        var r = await Procesar(Muestra(potenciaW: -1m));

        Assert.IsType<ResultadoMedicion.Descartada>(r);
        Assert.Empty(_mediciones.Registradas);
        Assert.Empty(_notifier.Consumos);
        Assert.Equal("MEDICION_DESCARTADA", Assert.Single(_bitacora.Eventos).Evento);
    }

    [Fact]
    public async Task Procesar_potencia_mayor_al_maximo_del_contrato_se_descarta()
    {
        var r = await Procesar(Muestra(potenciaW: 1_000_000m));

        Assert.IsType<ResultadoMedicion.Descartada>(r);
        Assert.Empty(_mediciones.Registradas);
    }

    [Fact]
    public async Task Procesar_potencia_con_mas_de_dos_decimales_se_descarta_sin_redondear()
    {
        var r = await Procesar(Muestra(potenciaW: 100.005m));

        Assert.IsType<ResultadoMedicion.Descartada>(r);
        Assert.Empty(_mediciones.Registradas);
    }

    [Theory]
    [InlineData("2", "7")]
    [InlineData("1", "8")]
    [InlineData("x", "7")]
    public async Task Procesar_topic_distinto_al_payload_se_descarta(string topicHogar, string topicDispositivo)
    {
        var r = await Procesar(Muestra(), topicHogar, topicDispositivo);

        Assert.IsType<ResultadoMedicion.Descartada>(r);
        Assert.Empty(_mediciones.Registradas);
    }

    [Fact]
    public async Task Procesar_schemaVersion_distinta_de_1_se_descarta()
    {
        var r = await Procesar(Muestra(schemaVersion: 2));

        Assert.IsType<ResultadoMedicion.Descartada>(r);
        Assert.Empty(_mediciones.Registradas);
    }

    [Fact]
    public async Task Procesar_mensajeId_vacio_se_descarta()
    {
        var r = await Procesar(Muestra(mensajeId: Guid.Empty));

        Assert.IsType<ResultadoMedicion.Descartada>(r);
        Assert.Empty(_mediciones.Registradas);
    }

    [Fact]
    public async Task Muestra_que_supera_el_limite_avisa_AlertCreated_despues_de_registrar()
    {
        _mediciones.Siguiente = new RegistroMedicion("INSERTADA", null, 9, Integrada: true, ConsumoHoyKWh: 0.2m, CambioAActivo: false, Revision: 1, AlertaId: 31);
        _alertas.Alerta = new Alerta
        {
            AlertaId = 31, DispositivoId = 7, Dispositivo = "Televisor", DiaLocal = new DateTime(2026, 12, 7), LimiteKWh = 0.19m,
            ConsumoKWh = 0.2m, CreadaUtc = Ahora,
        };

        await Procesar(Muestra());

        Assert.Equal((1, 31), _alertas.Consultada);
        var (hogarId, sesion, evento) = Assert.Single(_notifier.Alertas);
        Assert.Equal((1, (Guid?)null), (hogarId, sesion));
        Assert.Equal(new AlertaEvento(31, 7, "Televisor", new DateOnly(2026, 12, 7), 0.19m, 0.2m, Ahora, "normal"), evento);
    }

    [Fact]
    public async Task Muestra_sin_alerta_no_consulta_alertas()
    {
        _mediciones.Siguiente = new RegistroMedicion("INSERTADA", null, 9, Integrada: true, ConsumoHoyKWh: 0.1m, CambioAActivo: false);

        await Procesar(Muestra());

        Assert.Null(_alertas.Consultada);
        Assert.Empty(_notifier.Alertas);
    }

    [Fact]
    public async Task CP07_apagado_por_limite_se_avisa_pendiente_y_se_publica_enseguida()
    {
        var comando = Guid.NewGuid();
        _mediciones.Siguiente = new RegistroMedicion("INSERTADA", null, 9, Integrada: true, ConsumoHoyKWh: 0.2m, CambioAActivo: false, Revision: 1,
            ComandoId: comando);

        await Procesar(Muestra());

        var (hogarId, sesion, evento) = Assert.Single(_notifier.Comandos);
        Assert.Equal((1, (Guid?)null), (hogarId, sesion));
        Assert.Equal(new HomeEnergy.Modules.Automation.Models.ComandoEvento(comando, 7, "apagar", "limite", "pendiente", null, false, "normal"), evento);
        Assert.Equal([comando], _publicador.Publicados);
    }

    [Fact]
    public async Task Falla_al_publicar_el_apagado_no_rechaza_la_muestra()
    {
        _publicador.Falla = true;
        _mediciones.Siguiente = new RegistroMedicion("INSERTADA", null, 9, Integrada: true, ConsumoHoyKWh: 0.2m, CambioAActivo: false, Revision: 1,
            ComandoId: Guid.NewGuid());

        var r = await Procesar(Muestra());

        Assert.IsType<ResultadoMedicion.Aceptada>(r); // el trabajador lo reintenta: ya está en el outbox
    }

    [Fact]
    public async Task Muestra_sin_comando_no_publica()
    {
        await Procesar(Muestra());

        Assert.Empty(_publicador.Publicados);
        Assert.Empty(_notifier.Comandos);
    }

    private sealed class FakePublicador : IPublicadorComandos
    {
        public bool Falla { get; set; }
        public List<Guid> Publicados { get; } = [];

        public Task PublicarAsync(Guid comandoId, CancellationToken ct)
        {
            if (Falla) throw new InvalidOperationException("broker caído");
            Publicados.Add(comandoId);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeAlertas : IAlertaRepository
    {
        public Alerta? Alerta { get; set; }
        public (int HogarId, int AlertaId)? Consultada { get; private set; }

        public Task<Alerta?> ObtenerAsync(int hogarId, int alertaId, CancellationToken ct)
        {
            Consultada = (hogarId, alertaId);
            return Task.FromResult(Alerta);
        }

        public Task<IReadOnlyList<Alerta>> ListarAsync(int hogarId, Guid? sesionSimulacionId, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> MarcarLeidaAsync(int hogarId, int alertaId, DateTime ahoraUtc, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class FakeMedicionRepository : IMedicionRepository
    {
        public RegistroMedicion Siguiente { get; set; } = new("INSERTADA", null, 1, true, 0m, false);
        public List<(MedicionMensaje Mensaje, DateTime RecibidoUtc)> Registradas { get; } = [];

        public Task<RegistroMedicion> RegistrarAsync(MedicionMensaje m, DateTime recibidoUtc, CancellationToken cancellationToken)
        {
            Registradas.Add((m, recibidoUtc));
            return Task.FromResult(Siguiente);
        }
    }

    private sealed class FakeBitacora : IBitacoraRepository
    {
        public List<(string Evento, string Origen, string? Detalle)> Eventos { get; } = [];

        public Task RegistrarAsync(int? usuarioId, string evento, string origen, string? detalle, CancellationToken ct)
        {
            Eventos.Add((evento, origen, detalle));
            return Task.CompletedTask;
        }

        public Task<Pagina<EventoBitacora>> ListarAsync(int page, int pageSize, CancellationToken ct) => throw new NotSupportedException();
    }
}
