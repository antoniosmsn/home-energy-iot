using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using HomeEnergy.IntegrationTests.Mqtt;
using Microsoft.Data.SqlClient;

namespace HomeEnergy.IntegrationTests.Api;

/// <summary>Tarifa (RF-20), costo estimado (RF-21) y recomendaciones (RF-22) por la API.</summary>
public sealed class TariffApiTests(SqlServerFixture sql)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record Tipo(int TipoId, string Nombre);

    private sealed record Dispositivo(int DispositivoId);

    private sealed record Tarifa(string Proveedor, decimal PrecioKWh, string Fuente, string FechaTarifa);

    private sealed record Costo(decimal EnergiaKWh, decimal? PrecioKWh, decimal? CostoCRC, string? Fuente, string? FechaTarifa);

    private sealed record Recomendacion(string Regla, int DispositivoId, string Dispositivo, string Mensaje, string Condicion);

    private async Task<ApiFactory> ApiAsync() => new(await ApiFactory.NuevaBaseInexistenteAsync(sql), MosquittoTestBroker.FreePort());

    private static object TarifaValida(string? fecha = null) =>
        new { proveedor = "CNFL", precioKWh = 110.5m, fuente = "Pliego tarifario ARESEP", fechaTarifa = fecha ?? "2026-10-01" };

    private static async Task<int> TelevisorAsync(HttpClient http)
    {
        var tipos = await http.GetFromJsonAsync<List<Tipo>>("/api/v1/device-types", JsonSerializerOptions.Web, Ct);
        var r = await http.PostAsJsonAsync("/api/v1/devices", new { nombre = "TV", tipoId = tipos!.Single(t => t.Nombre == "Televisor").TipoId, habitacion = "Sala" }, Ct);
        return (await r.Content.ReadFromJsonAsync<Dispositivo>(JsonSerializerOptions.Web, Ct))!.DispositivoId;
    }

    /// <summary>2,50 kWh el 7 de diciembre de 2026, repartidos en dos horas locales.</summary>
    private static async Task ConsumoAsync(ApiFactory api, int dispositivoId)
    {
        await using var c = new SqlConnection(api.ConnectionString);
        await c.ExecuteAsync("""
            INSERT INTO telemetry.AcumuladoHorario (DispositivoId, SesionSimulacionId, HoraLocal, EnergiaKWh, SegundosIntegrados)
            VALUES (@dispositivoId, NULL, '2026-12-07T10:00:00', 1.25, 3600), (@dispositivoId, NULL, '2026-12-07T11:00:00', 1.25, 3600);
            INSERT INTO telemetry.AcumuladoDiario (DispositivoId, SesionSimulacionId, DiaLocal, EnergiaKWh, SegundosIntegrados, ActualizadoUtc)
            VALUES (@dispositivoId, NULL, '2026-12-07', 2.5, 7200, SYSUTCDATETIME());
            """, new { dispositivoId });
    }

    [Fact]
    public async Task Tarifa_se_registra_y_reemplaza()
    {
        await using var api = await ApiAsync();
        var http = await ApiSesion.RegistrarYEntrarAsync(api, "ana@example.com");

        Assert.Equal(HttpStatusCode.NoContent, (await http.GetAsync("/api/v1/tariff", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await http.PutAsJsonAsync("/api/v1/tariff", TarifaValida(), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await http.PutAsJsonAsync("/api/v1/tariff",
            new { proveedor = "ICE", precioKWh = 98.1234m, fuente = "Pliego", fechaTarifa = "2026-11-01" }, Ct)).StatusCode);

        var t = await http.GetFromJsonAsync<Tarifa>("/api/v1/tariff", JsonSerializerOptions.Web, Ct);
        Assert.Equal(new Tarifa("ICE", 98.1234m, "Pliego", "2026-11-01"), t);
        await using var c = new SqlConnection(api.ConnectionString);
        Assert.Equal(2, await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM audit.Bitacora WHERE Evento = N'TARIFA_CAMBIADA'"));
    }

    [Theory]
    [InlineData("", 110.5, "Pliego", "2026-10-01")]
    [InlineData("CNFL", 0, "Pliego", "2026-10-01")]
    [InlineData("CNFL", -1, "Pliego", "2026-10-01")]
    [InlineData("CNFL", 110.12345, "Pliego", "2026-10-01")]
    [InlineData("CNFL", 110.5, "", "2026-10-01")]
    [InlineData("CNFL", 110.5, "Pliego", "2999-01-01")]
    [InlineData("CNFL", 110.5, "Pliego", "01/10/2026")]
    public async Task Tarifa_invalida_devuelve_400(string proveedor, double precio, string fuente, string fecha)
    {
        await using var api = await ApiAsync();
        var http = await ApiSesion.RegistrarYEntrarAsync(api, "ana@example.com");

        var r = await http.PutAsJsonAsync("/api/v1/tariff", new { proveedor, precioKWh = (decimal)precio, fuente, fechaTarifa = fecha }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Tarifa_con_proveedor_de_81_caracteres_devuelve_400()
    {
        await using var api = await ApiAsync();
        var http = await ApiSesion.RegistrarYEntrarAsync(api, "ana@example.com");

        var r = await http.PutAsJsonAsync("/api/v1/tariff",
            new { proveedor = new string('x', 81), precioKWh = 110.5m, fuente = "Pliego", fechaTarifa = "2026-10-01" }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Costo_con_tarifa_conocida()
    {
        await using var api = await ApiAsync();
        var http = await ApiSesion.RegistrarYEntrarAsync(api, "ana@example.com");
        await ConsumoAsync(api, await TelevisorAsync(http));
        await http.PutAsJsonAsync("/api/v1/tariff", TarifaValida(), Ct);

        var dia = await http.GetFromJsonAsync<Costo>("/api/v1/consumption/cost?period=day&date=2026-12-07", JsonSerializerOptions.Web, Ct);
        var mes = await http.GetFromJsonAsync<Costo>("/api/v1/consumption/cost?period=month&date=2026-12-07", JsonSerializerOptions.Web, Ct);

        Assert.Equal(new Costo(2.5m, 110.5m, 276.25m, "Pliego tarifario ARESEP", "2026-10-01"), dia);
        Assert.Equal(276.25m, mes!.CostoCRC);
    }

    [Fact]
    public async Task Costo_sin_tarifa_es_nulo()
    {
        await using var api = await ApiAsync();
        var http = await ApiSesion.RegistrarYEntrarAsync(api, "ana@example.com");
        await ConsumoAsync(api, await TelevisorAsync(http));

        var c = await http.GetFromJsonAsync<Costo>("/api/v1/consumption/cost?period=day&date=2026-12-07", JsonSerializerOptions.Web, Ct);

        Assert.Equal(new Costo(2.5m, null, null, null, null), c);
        Assert.Equal(HttpStatusCode.BadRequest, (await http.GetAsync("/api/v1/consumption/cost?period=week", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync($"/api/v1/consumption/cost?period=day&sesionSimulacionId={Guid.NewGuid()}", Ct)).StatusCode);
    }

    [Fact]
    public async Task Costo_de_una_demostracion_sin_fecha_usa_su_dia_virtual()
    {
        await using var api = await ApiAsync();
        var http = await ApiSesion.RegistrarYEntrarAsync(api, "ana@example.com");
        var tv = await TelevisorAsync(http);
        await http.PutAsJsonAsync("/api/v1/tariff", TarifaValida(), Ct);
        var sesion = Guid.NewGuid();
        await using (var c = new SqlConnection(api.ConnectionString))
            await c.ExecuteAsync("""
                INSERT INTO simulation.SesionSimulacion (SesionSimulacionId, HogarId, Velocidad, InicioVirtualUtc, InicioRealUtc, Estado, Revision)
                SELECT @sesion, HogarId, 60, '2026-01-10T06:00:00', SYSUTCDATETIME(), N'activa', 1 FROM devices.Dispositivo WHERE DispositivoId = @tv;
                INSERT INTO telemetry.AcumuladoHorario (DispositivoId, SesionSimulacionId, HoraLocal, EnergiaKWh, SegundosIntegrados)
                VALUES (@tv, @sesion, '2026-01-10T03:00:00', 2.5, 3600);
                """, new { sesion, tv });

        var costo = await http.GetFromJsonAsync<Costo>($"/api/v1/consumption/cost?period=day&sesionSimulacionId={sesion}", JsonSerializerOptions.Web, Ct);

        Assert.Equal((2.5m, 276.25m), (costo!.EnergiaKWh, costo.CostoCRC));
    }

    [Fact]
    public async Task Recomendaciones_devuelven_regla_mensaje_y_condicion()
    {
        await using var api = await ApiAsync();
        var http = await ApiSesion.RegistrarYEntrarAsync(api, "ana@example.com");
        var tv = await TelevisorAsync(http);
        Assert.Equal(HttpStatusCode.OK, (await http.PutAsJsonAsync($"/api/v1/devices/{tv}/limit", new { kWhDiarios = 0.82m, fuente = "Ajuste" }, Ct)).StatusCode);
        var hoy = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6));
        await using (var c = new SqlConnection(api.ConnectionString))
            await c.ExecuteAsync("""
                INSERT INTO telemetry.AcumuladoDiario (DispositivoId, SesionSimulacionId, DiaLocal, EnergiaKWh, SegundosIntegrados, ActualizadoUtc)
                VALUES (@tv, NULL, @hoy, 0.66, 3600, SYSUTCDATETIME());
                """, new { tv, hoy = hoy.ToDateTime(TimeOnly.MinValue) });

        var lista = await http.GetFromJsonAsync<List<Recomendacion>>("/api/v1/recommendations", JsonSerializerOptions.Web, Ct);

        var r = Assert.Single(lista!);
        Assert.Equal(("R1", tv, "TV"), (r.Regla, r.DispositivoId, r.Dispositivo));
        Assert.Contains("0,66 kWh", r.Mensaje);
        Assert.Contains("0,82 kWh", r.Mensaje);
        Assert.False(string.IsNullOrWhiteSpace(r.Condicion));
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync($"/api/v1/recommendations?sesionSimulacionId={Guid.NewGuid()}", Ct)).StatusCode);
    }
}
