using HomeEnergy.Modules.Devices.Repositories;
using HomeEnergy.Modules.Telemetry.BusinessLogic;
using HomeEnergy.Modules.Telemetry.Models;
using HomeEnergy.Modules.Telemetry.Repositories;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace HomeEnergy.UnitTests.Telemetry;

/// <summary>Validación y procesamiento de una muestra (RF-09, RNF-08; CP-03 y CP-04 a nivel de lógica).</summary>
public sealed class TelemetryServiceTests
{
    private static readonly DateTime Ahora = new(2026, 12, 7, 18, 0, 1, DateTimeKind.Utc);

    private readonly FakeMedicionRepository _mediciones = new();
    private readonly FakeDispositivoContextoRepository _dispositivos = new();
    private readonly FakeConsumoNotifier _notifier = new();
    private readonly TelemetryService _service;

    public TelemetryServiceTests()
    {
        _dispositivos.Agregar(new DispositivoContexto(DispositivoId: 7, HogarId: 1, Activo: true));
        _service = new TelemetryService(_mediciones, _dispositivos, _notifier,
            new FakeTimeProvider(new DateTimeOffset(Ahora)), NullLogger<TelemetryService>.Instance);
    }

    private static MedicionMensaje Muestra(decimal potenciaW = 1000m, int hogarId = 1, int dispositivoId = 7, int schemaVersion = 1, Guid? mensajeId = null) =>
        new(schemaVersion, mensajeId ?? Guid.NewGuid(), hogarId, dispositivoId, SesionSimulacionId: null, Revision: 1,
            InstanteUtc: new DateTime(2026, 12, 7, 18, 0, 0, DateTimeKind.Utc), RecibidoVirtualSec: null,
            PotenciaW: potenciaW, EnviadoUtc: new DateTime(2026, 12, 7, 18, 0, 0, DateTimeKind.Utc));

    private Task<ResultadoMedicion> Procesar(MedicionMensaje m, string topicHogar = "1", string topicDispositivo = "7") =>
        _service.ProcesarAsync(topicHogar, topicDispositivo, m, CancellationToken.None);

    [Fact]
    public async Task Procesar_muestra_valida_inserta_y_notifica_una_vez()
    {
        var m = Muestra(482.5m);

        var r = await Procesar(m);

        Assert.IsType<ResultadoMedicion.Aceptada>(r);
        var guardada = Assert.Single(_mediciones.Insertadas);
        Assert.Equal(m.MensajeId, guardada.Mensaje.MensajeId);
        Assert.Equal(Ahora, guardada.RecibidoUtc);
        var (hogarId, evento) = Assert.Single(_notifier.Eventos);
        Assert.Equal(1, hogarId);
        Assert.Equal(new ConsumoActualizadoEvento(7, 482.5m, m.InstanteUtc, "normal"), evento);
    }

    [Fact]
    public async Task Procesar_muestra_de_una_sesion_de_simulacion_se_guarda_pero_no_va_al_grupo_normal()
    {
        var m = Muestra() with { SesionSimulacionId = Guid.NewGuid() };

        var r = await Procesar(m);

        Assert.IsType<ResultadoMedicion.Aceptada>(r);
        Assert.Single(_mediciones.Insertadas);
        Assert.Empty(_notifier.Eventos);
    }

    [Fact]
    public async Task Procesar_duplicada_no_notifica()
    {
        var m = Muestra();
        await Procesar(m);

        var r = await Procesar(m);

        Assert.IsType<ResultadoMedicion.Duplicada>(r);
        Assert.Single(_notifier.Eventos);
    }

    [Fact]
    public async Task Procesar_potencia_negativa_se_descarta_sin_insertar()
    {
        var r = await Procesar(Muestra(potenciaW: -1m));

        Assert.IsType<ResultadoMedicion.Descartada>(r);
        Assert.Empty(_mediciones.Insertadas);
        Assert.Empty(_notifier.Eventos);
    }

    [Fact]
    public async Task Procesar_potencia_mayor_al_maximo_del_contrato_se_descarta()
    {
        var r = await Procesar(Muestra(potenciaW: 1_000_000m));

        Assert.IsType<ResultadoMedicion.Descartada>(r);
        Assert.Empty(_mediciones.Insertadas);
    }

    [Fact]
    public async Task Procesar_dispositivo_de_otro_hogar_se_descarta()
    {
        _dispositivos.Agregar(new DispositivoContexto(DispositivoId: 9, HogarId: 2, Activo: true));

        var r = await Procesar(Muestra(hogarId: 1, dispositivoId: 9), topicHogar: "1", topicDispositivo: "9");

        var d = Assert.IsType<ResultadoMedicion.Descartada>(r);
        Assert.Contains("hogar", d.Motivo, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(_mediciones.Insertadas);
    }

    [Theory]
    [InlineData("2", "7")]
    [InlineData("1", "8")]
    [InlineData("x", "7")]
    public async Task Procesar_topic_distinto_al_payload_se_descarta(string topicHogar, string topicDispositivo)
    {
        var r = await Procesar(Muestra(), topicHogar, topicDispositivo);

        Assert.IsType<ResultadoMedicion.Descartada>(r);
        Assert.Empty(_mediciones.Insertadas);
    }

    [Fact]
    public async Task Procesar_dispositivo_inexistente_se_descarta()
    {
        var r = await Procesar(Muestra(dispositivoId: 99), topicDispositivo: "99");

        Assert.IsType<ResultadoMedicion.Descartada>(r);
        Assert.Empty(_mediciones.Insertadas);
    }

    [Fact]
    public async Task Procesar_dispositivo_eliminado_se_descarta()
    {
        _dispositivos.Agregar(new DispositivoContexto(DispositivoId: 7, HogarId: 1, Activo: false));

        var r = await Procesar(Muestra());

        Assert.IsType<ResultadoMedicion.Descartada>(r);
        Assert.Empty(_mediciones.Insertadas);
    }

    [Fact]
    public async Task Procesar_schemaVersion_distinta_de_1_se_descarta()
    {
        var r = await Procesar(Muestra(schemaVersion: 2));

        Assert.IsType<ResultadoMedicion.Descartada>(r);
        Assert.Empty(_mediciones.Insertadas);
    }

    [Fact]
    public async Task Procesar_mensajeId_vacio_se_descarta()
    {
        var r = await Procesar(Muestra(mensajeId: Guid.Empty));

        Assert.IsType<ResultadoMedicion.Descartada>(r);
        Assert.Empty(_mediciones.Insertadas);
    }

    private sealed class FakeMedicionRepository : IMedicionRepository
    {
        public List<(MedicionMensaje Mensaje, DateTime RecibidoUtc)> Insertadas { get; } = [];

        public Task<(bool Insertada, long? MedicionId)> InsertarAsync(MedicionMensaje m, DateTime recibidoUtc, CancellationToken cancellationToken)
        {
            if (Insertadas.Any(i => i.Mensaje.MensajeId == m.MensajeId))
                return Task.FromResult<(bool, long?)>((false, null));
            Insertadas.Add((m, recibidoUtc));
            return Task.FromResult<(bool, long?)>((true, Insertadas.Count));
        }
    }

    private sealed class FakeDispositivoContextoRepository : IDispositivoContextoRepository
    {
        private readonly Dictionary<int, DispositivoContexto> _porId = [];

        public void Agregar(DispositivoContexto ctx) => _porId[ctx.DispositivoId] = ctx;

        public Task<DispositivoContexto?> ObtenerAsync(int dispositivoId, CancellationToken cancellationToken) =>
            Task.FromResult(_porId.GetValueOrDefault(dispositivoId));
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
