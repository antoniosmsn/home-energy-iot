using HomeEnergy.Modules;
using HomeEnergy.Modules.Audit.Repositories;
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
    private readonly FakeConsumoNotifier _notifier = new();
    private readonly TelemetryService _service;

    public TelemetryServiceTests()
    {
        _service = new TelemetryService(_mediciones, _bitacora, _notifier,
            new FakeTimeProvider(new DateTimeOffset(Ahora)), NullLogger<TelemetryService>.Instance);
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
        var (hogarId, evento) = Assert.Single(_notifier.Eventos);
        Assert.Equal(1, hogarId);
        Assert.Equal(new ConsumoActualizadoEvento(7, 482.5m, 0.25m, m.InstanteUtc, "normal"), evento);
        Assert.Empty(_bitacora.Eventos);
    }

    [Fact]
    public async Task Procesar_muestra_de_una_sesion_de_simulacion_se_guarda_pero_no_va_al_grupo_normal()
    {
        var m = Muestra() with { SesionSimulacionId = Guid.NewGuid() };

        var r = await Procesar(m);

        Assert.IsType<ResultadoMedicion.Aceptada>(r);
        Assert.Single(_mediciones.Registradas);
        Assert.Empty(_notifier.Eventos);
    }

    [Fact]
    public async Task Procesar_duplicada_no_notifica()
    {
        _mediciones.Siguiente = new RegistroMedicion("DUPLICADA", null, null, false, 0m, false);

        var r = await Procesar(Muestra());

        Assert.IsType<ResultadoMedicion.Duplicada>(r);
        Assert.Empty(_notifier.Eventos);
    }

    [Fact]
    public async Task CP04_rechazo_del_SP_se_descarta_y_queda_en_la_bitacora()
    {
        _mediciones.Siguiente = new RegistroMedicion("RECHAZADA", "el dispositivo no pertenece al hogar indicado", null, false, 0m, false);

        var r = await Procesar(Muestra());

        var d = Assert.IsType<ResultadoMedicion.Descartada>(r);
        Assert.Contains("hogar", d.Motivo);
        Assert.Empty(_notifier.Eventos);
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
        Assert.Empty(_notifier.Eventos);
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

    private sealed class FakeConsumoNotifier : IConsumoNotifier
    {
        public List<(int HogarId, ConsumoActualizadoEvento Evento)> Eventos { get; } = [];

        public Task ConsumoActualizadoAsync(int hogarId, ConsumoActualizadoEvento evento, CancellationToken cancellationToken)
        {
            Eventos.Add((hogarId, evento));
            return Task.CompletedTask;
        }
    }
}
