using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using HomeEnergy.IntegrationTests.Mqtt;
using Microsoft.Data.SqlClient;

namespace HomeEnergy.IntegrationTests.Api;

/// <summary>Consultas de consumo (RF-12, RF-13, RF-14, RF-28; XVI-F-4): actual, historial y comparación por hogar y contexto.</summary>
public sealed class ConsumptionApiTests(SqlServerFixture sql)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record Punto(string Fecha, decimal EnergiaKWh);

    private sealed record Historial(string Periodo, DateTime DesdeUtc, DateTime HastaUtc, decimal EnergiaKWh, List<Punto> Series, decimal Cobertura);

    private sealed record Participacion(int Id, string Nombre, decimal EnergiaKWh, decimal Porcentaje, bool Archivado, bool SinLecturas);

    private sealed record Comparacion(decimal EnergiaTotalKWh, List<Participacion> Dispositivos);

    private sealed record Actual(int Id, string Nombre, decimal? PotenciaW, decimal ConsumoHoyKWh, string EstadoSensor, bool? EstadoConfirmado, DateTime? UltimaLecturaUtc);

    private sealed record Resumen(DateTime ActualizadoUtc, decimal TotalPotenciaW, bool Parcial, List<Actual> Dispositivos);

    private sealed record Tipo(int TipoId, string Nombre);

    private sealed record Creado(int DispositivoId);

    private sealed record Hogar(int HogarId);

    private sealed class Escenario(ApiFactory api, HttpClient http, int hogarId, int[] dispositivos) : IAsyncDisposable
    {
        public ApiFactory Api { get; } = api;
        public HttpClient Http { get; } = http;
        public int HogarId { get; } = hogarId;
        public int[] D { get; } = dispositivos;
        public ValueTask DisposeAsync() => Api.DisposeAsync();
    }

    private async Task<Escenario> PreparaAsync(params string[] nombres)
    {
        var api = new ApiFactory(await ApiFactory.NuevaBaseInexistenteAsync(sql), MosquittoTestBroker.FreePort());
        var http = await ApiSesion.RegistrarYEntrarAsync(api, "ana@example.com");
        var hogar = (await http.GetFromJsonAsync<Hogar>("/api/v1/household", JsonSerializerOptions.Web, Ct))!.HogarId;
        var tipo = (await http.GetFromJsonAsync<List<Tipo>>("/api/v1/device-types", JsonSerializerOptions.Web, Ct))!.Single(t => t.Nombre == "Televisor").TipoId;
        var ids = new List<int>();
        foreach (var nombre in nombres)
        {
            var r = await http.PostAsJsonAsync("/api/v1/devices", new { nombre, tipoId = tipo, habitacion = "Sala" }, Ct);
            ids.Add((await r.Content.ReadFromJsonAsync<Creado>(JsonSerializerOptions.Web, Ct))!.DispositivoId);
        }
        return new Escenario(api, http, hogar, [.. ids]);
    }

    private static async Task HoraAsync(Escenario e, int dispositivo, string horaLocal, decimal kwh, decimal segundos, Guid? sesion = null)
    {
        await using var c = new SqlConnection(e.Api.ConnectionString);
        await c.ExecuteAsync("""
            INSERT INTO telemetry.AcumuladoHorario (DispositivoId, SesionSimulacionId, HoraLocal, EnergiaKWh, SegundosIntegrados)
            VALUES (@dispositivo, @sesion, @horaLocal, @kwh, @segundos)
            """, new { dispositivo, sesion, horaLocal = DateTime.Parse(horaLocal, System.Globalization.CultureInfo.InvariantCulture), kwh, segundos });
    }

    private static async Task DiaAsync(Escenario e, int dispositivo, string diaLocal, decimal kwh, decimal segundos = 3600, Guid? sesion = null)
    {
        await using var c = new SqlConnection(e.Api.ConnectionString);
        await c.ExecuteAsync("""
            INSERT INTO telemetry.AcumuladoDiario (DispositivoId, SesionSimulacionId, DiaLocal, EnergiaKWh, SegundosIntegrados, ActualizadoUtc)
            VALUES (@dispositivo, @sesion, @diaLocal, @kwh, @segundos, SYSUTCDATETIME())
            """, new { dispositivo, sesion, diaLocal = DateTime.Parse(diaLocal, System.Globalization.CultureInfo.InvariantCulture), kwh, segundos });
    }

    private static async Task<Guid> SesionAsync(ApiFactory api, int hogarId, DateTime? instanteVirtualUtc = null)
    {
        var id = Guid.NewGuid();
        await using var c = new SqlConnection(api.ConnectionString);
        await c.ExecuteAsync("""
            INSERT INTO simulation.SesionSimulacion (SesionSimulacionId, HogarId, Velocidad, InicioVirtualUtc, InstanteVirtualUtc, InicioRealUtc, Estado, Revision)
            VALUES (@id, @hogarId, 60, '2026-12-07T06:00:00', @instanteVirtualUtc, SYSUTCDATETIME(), N'cerrada', 1)
            """, new { id, hogarId, instanteVirtualUtc });
        return id;
    }

    private static async Task<T> GetAsync<T>(HttpClient http, string url)
    {
        var r = await http.GetAsync(url, Ct);
        Assert.True(r.IsSuccessStatusCode, $"{url} → {(int)r.StatusCode}: {await r.Content.ReadAsStringAsync(Ct)}");
        return (await r.Content.ReadFromJsonAsync<T>(JsonSerializerOptions.Web, Ct))!;
    }

    [Fact]
    public async Task RF13_historial_diario_tiene_24_horas_y_suma_el_total()
    {
        await using var e = await PreparaAsync("TV", "Lámpara");
        await HoraAsync(e, e.D[0], "2026-12-07T08:00:00", 0.5m, 3600);
        await HoraAsync(e, e.D[1], "2026-12-07T19:00:00", 0.25m, 900);
        await HoraAsync(e, e.D[0], "2026-12-08T00:00:00", 9m, 3600);   // otro día local

        var h = await GetAsync<Historial>(e.Http, "/api/v1/consumption/history?period=day&date=2026-12-07");

        Assert.Equal(("day", 24, 0.75m), (h.Periodo, h.Series.Count, h.EnergiaKWh));
        Assert.Equal(new DateTime(2026, 12, 7, 6, 0, 0, DateTimeKind.Utc), h.DesdeUtc);
        Assert.Equal(new DateTime(2026, 12, 8, 6, 0, 0, DateTimeKind.Utc), h.HastaUtc);
        Assert.Equal(new Punto("2026-12-07T08:00:00-06:00", 0.5m), h.Series[8]);
        Assert.Equal(0.25m, h.Series[19].EnergiaKWh);
        Assert.Equal(h.EnergiaKWh, h.Series.Sum(p => p.EnergiaKWh));
        // Dos dispositivos con lecturas en un día completo: 4 500 s integrados de 172 800 posibles.
        Assert.Equal(Math.Round(4500m / 172800m, 4), h.Cobertura);
    }

    [Fact]
    public async Task RF13_mensual_suma_los_dias_y_filtra_por_dispositivo()
    {
        await using var e = await PreparaAsync("TV", "Lámpara");
        await DiaAsync(e, e.D[0], "2026-12-01", 1m);
        await DiaAsync(e, e.D[1], "2026-12-15", 2.5m);
        await DiaAsync(e, e.D[0], "2026-11-30", 5m);

        var mes = await GetAsync<Historial>(e.Http, "/api/v1/consumption/history?period=month&date=2026-12-15");
        var soloTv = await GetAsync<Historial>(e.Http, $"/api/v1/consumption/history?period=month&date=2026-12-15&deviceId={e.D[0]}");

        Assert.Equal(("month", 31, 3.5m), (mes.Periodo, mes.Series.Count, mes.EnergiaKWh));
        Assert.Equal(new Punto("2026-12-15", 2.5m), mes.Series[14]);
        Assert.Equal(new DateTime(2027, 1, 1, 6, 0, 0, DateTimeKind.Utc), mes.HastaUtc);
        Assert.Equal(1m, soloTv.EnergiaKWh);
    }

    [Fact]
    public async Task RF14_comparacion_descendente_con_porcentajes()
    {
        await using var e = await PreparaAsync("TV", "Lámpara");
        await DiaAsync(e, e.D[0], "2026-12-07", 1m);
        await DiaAsync(e, e.D[1], "2026-12-07", 3m);

        var c = await GetAsync<Comparacion>(e.Http, "/api/v1/consumption/comparison?period=day&date=2026-12-07");

        Assert.Equal(4m, c.EnergiaTotalKWh);
        Assert.Equal([(e.D[1], 75m), (e.D[0], 25m)], c.Dispositivos.Select(d => (d.Id, d.Porcentaje)));
    }

    [Fact]
    public async Task RF28_sin_lecturas_fuera_de_porcentajes()
    {
        await using var e = await PreparaAsync("TV", "Lámpara", "Radio");
        await DiaAsync(e, e.D[0], "2026-12-07", 1m);
        await DiaAsync(e, e.D[1], "2026-12-07", 3m);

        var c = await GetAsync<Comparacion>(e.Http, "/api/v1/consumption/comparison?period=day&date=2026-12-07");
        var vacio = await GetAsync<Comparacion>(e.Http, "/api/v1/consumption/comparison?period=day&date=2026-01-01");

        var radio = c.Dispositivos.Last();
        Assert.Equal((e.D[2], true, 0m), (radio.Id, radio.SinLecturas, radio.Porcentaje));
        Assert.Equal(100m, c.Dispositivos.Where(d => !d.SinLecturas).Sum(d => d.Porcentaje));
        Assert.Equal(0m, vacio.EnergiaTotalKWh);
        Assert.All(vacio.Dispositivos, d => Assert.Equal((0m, true), (d.Porcentaje, d.SinLecturas)));
    }

    [Fact]
    public async Task Total_cero_con_lecturas_da_porcentajes_cero_sin_marcarlos_sin_lecturas()
    {
        await using var e = await PreparaAsync("TV");
        await DiaAsync(e, e.D[0], "2026-12-07", 0m);

        var c = await GetAsync<Comparacion>(e.Http, "/api/v1/consumption/comparison?period=day&date=2026-12-07");

        Assert.Equal((0m, false), (Assert.Single(c.Dispositivos).Porcentaje, c.Dispositivos[0].SinLecturas));
    }

    [Fact]
    public async Task Archivado_conserva_su_participacion()
    {
        await using var e = await PreparaAsync("TV", "Lámpara", "Radio");
        await DiaAsync(e, e.D[0], "2026-12-07", 1m);
        await DiaAsync(e, e.D[1], "2026-12-07", 3m);
        await e.Http.DeleteAsync($"/api/v1/devices/{e.D[1]}", Ct);
        await e.Http.DeleteAsync($"/api/v1/devices/{e.D[2]}", Ct);   // sin energía en el período: no aparece

        var c = await GetAsync<Comparacion>(e.Http, "/api/v1/consumption/comparison?period=day&date=2026-12-07");

        Assert.Equal([(e.D[1], 75m, true), (e.D[0], 25m, false)], c.Dispositivos.Select(d => (d.Id, d.Porcentaje, d.Archivado)));
    }

    [Fact]
    public async Task Sin_sesion_explicita_no_mezcla_demostracion()
    {
        await using var e = await PreparaAsync("TV");
        var sesion = await SesionAsync(e.Api, e.HogarId);
        await DiaAsync(e, e.D[0], "2026-12-07", 1m);
        await DiaAsync(e, e.D[0], "2026-12-07", 10m, sesion: sesion);
        await HoraAsync(e, e.D[0], "2026-12-07T10:00:00", 10m, 3600, sesion);

        var normal = await GetAsync<Comparacion>(e.Http, "/api/v1/consumption/comparison?period=day&date=2026-12-07");
        var demo = await GetAsync<Comparacion>(e.Http, $"/api/v1/consumption/comparison?period=day&date=2026-12-07&sesionSimulacionId={sesion}");
        var historialNormal = await GetAsync<Historial>(e.Http, "/api/v1/consumption/history?period=day&date=2026-12-07");
        var historialDemo = await GetAsync<Historial>(e.Http, $"/api/v1/consumption/history?period=day&date=2026-12-07&sesionSimulacionId={sesion}");

        Assert.Equal((1m, 10m), (normal.EnergiaTotalKWh, demo.EnergiaTotalKWh));
        Assert.Equal((0m, 10m), (historialNormal.EnergiaKWh, historialDemo.EnergiaKWh));
    }

    [Fact]
    public async Task Cobertura_de_una_demostracion_usa_el_tiempo_virtual_transcurrido()
    {
        await using var e = await PreparaAsync("TV");
        // Inicio virtual 00:00 local; la sesión avanzó una hora virtual y la integró completa.
        var sesion = await SesionAsync(e.Api, e.HogarId, new DateTime(2026, 12, 7, 7, 0, 0, DateTimeKind.Utc));
        await HoraAsync(e, e.D[0], "2026-12-07T00:00:00", 1m, 3600, sesion);

        var h = await GetAsync<Historial>(e.Http, $"/api/v1/consumption/history?period=day&date=2026-12-07&sesionSimulacionId={sesion}");

        Assert.Equal(1m, h.Cobertura);
    }

    [Fact]
    public async Task Sesion_ajena_404()
    {
        await using var e = await PreparaAsync("TV");
        var b = await ApiSesion.RegistrarYEntrarAsync(e.Api, "b@example.com");
        var hogarB = (await b.GetFromJsonAsync<Hogar>("/api/v1/household", JsonSerializerOptions.Web, Ct))!.HogarId;
        var sesionB = await SesionAsync(e.Api, hogarB);

        var historial = await e.Http.GetAsync($"/api/v1/consumption/history?period=day&date=2026-12-07&sesionSimulacionId={sesionB}", Ct);
        var comparacion = await e.Http.GetAsync($"/api/v1/consumption/comparison?period=day&date=2026-12-07&sesionSimulacionId={sesionB}", Ct);
        var dispositivoAjeno = await b.GetAsync($"/api/v1/consumption/history?period=day&date=2026-12-07&deviceId={e.D[0]}", Ct);

        Assert.Equal((HttpStatusCode.NotFound, HttpStatusCode.NotFound, HttpStatusCode.NotFound),
            (historial.StatusCode, comparacion.StatusCode, dispositivoAjeno.StatusCode));
    }

    [Theory]
    [InlineData("period=week&date=2026-12-07")]
    [InlineData("period=day&date=2026-13-40")]
    [InlineData("period=day&date=07/12/2026")]
    [InlineData("date=2026-12-07")]
    [InlineData("period=day&date=9999-12-31")]
    [InlineData("period=month&date=9999-12-15")]
    public async Task Periodo_o_fecha_invalidos_400(string consulta)
    {
        await using var e = await PreparaAsync();

        var historial = await e.Http.GetAsync($"/api/v1/consumption/history?{consulta}", Ct);
        var comparacion = await e.Http.GetAsync($"/api/v1/consumption/comparison?{consulta}", Ct);

        Assert.Equal((HttpStatusCode.BadRequest, HttpStatusCode.BadRequest), (historial.StatusCode, comparacion.StatusCode));
    }

    [Fact]
    public async Task RF12_actual_suma_solo_lecturas_vigentes_e_indica_parcial()
    {
        await using var e = await PreparaAsync("TV", "Lámpara", "Radio");
        var hoy = DateTime.UtcNow.AddHours(-6).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        await DiaAsync(e, e.D[0], hoy, 0.4m);
        await using (var c = new SqlConnection(e.Api.ConnectionString))
        {
            await c.ExecuteAsync("""
                UPDATE devices.Dispositivo SET EstadoSensor = N'activo', UltimaRecepcionUtc = DATEADD(second, @atras, SYSUTCDATETIME()),
                       UltimaLecturaUtc = DATEADD(second, @atras, SYSUTCDATETIME())
                WHERE DispositivoId = @id;
                INSERT INTO telemetry.ReferenciaIntegracion (DispositivoId, SesionSimulacionId, UltimoInstanteUtc, UltimaPotenciaW)
                VALUES (@id, NULL, DATEADD(second, @atras, SYSUTCDATETIME()), @potencia);
                """, new[] { new { id = e.D[0], atras = -2, potencia = 100m }, new { id = e.D[1], atras = -20, potencia = 50m } });
        }

        var r = await GetAsync<Resumen>(e.Http, "/api/v1/consumption/current");

        Assert.Equal((100m, true), (r.TotalPotenciaW, r.Parcial));
        var tv = r.Dispositivos.Single(d => d.Id == e.D[0]);
        Assert.Equal((100m, 0.4m, "activo"), (tv.PotenciaW, tv.ConsumoHoyKWh, tv.EstadoSensor));
        Assert.NotNull(tv.UltimaLecturaUtc);
        Assert.Null(r.Dispositivos.Single(d => d.Id == e.D[1]).PotenciaW);
        var radio = r.Dispositivos.Single(d => d.Id == e.D[2]);
        Assert.Equal(((decimal?)null, 0m, "pendiente"), (radio.PotenciaW, radio.ConsumoHoyKWh, radio.EstadoSensor));
    }

    [Fact]
    public async Task RF12_lectura_reciente_de_un_sensor_pendiente_tambien_es_vigente()
    {
        // Tras un cambio de perfil el sensor queda pendiente, pero sus muestras de la revisión anterior son reales.
        await using var e = await PreparaAsync("TV");
        await using (var c = new SqlConnection(e.Api.ConnectionString))
            await c.ExecuteAsync("""
                UPDATE devices.Dispositivo SET EstadoSensor = N'pendiente', UltimaRecepcionUtc = SYSUTCDATETIME() WHERE DispositivoId = @id;
                INSERT INTO telemetry.ReferenciaIntegracion (DispositivoId, SesionSimulacionId, UltimoInstanteUtc, UltimaPotenciaW)
                VALUES (@id, NULL, SYSUTCDATETIME(), 30);
                """, new { id = e.D[0] });

        var r = await GetAsync<Resumen>(e.Http, "/api/v1/consumption/current");

        Assert.Equal((30m, false), (r.TotalPotenciaW, r.Parcial));
    }

    [Fact]
    public async Task RF12_todas_vigentes_no_es_parcial()
    {
        await using var e = await PreparaAsync("TV");
        await using (var c = new SqlConnection(e.Api.ConnectionString))
            await c.ExecuteAsync("""
                UPDATE devices.Dispositivo SET EstadoSensor = N'activo', UltimaRecepcionUtc = SYSUTCDATETIME() WHERE DispositivoId = @id;
                INSERT INTO telemetry.ReferenciaIntegracion (DispositivoId, SesionSimulacionId, UltimoInstanteUtc, UltimaPotenciaW)
                VALUES (@id, NULL, SYSUTCDATETIME(), 47.5);
                """, new { id = e.D[0] });

        var r = await GetAsync<Resumen>(e.Http, "/api/v1/consumption/current");

        Assert.Equal((47.5m, false), (r.TotalPotenciaW, r.Parcial));
    }
}
