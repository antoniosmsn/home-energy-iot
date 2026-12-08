using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using HomeEnergy.IntegrationTests.Api;
using HomeEnergy.IntegrationTests.Mqtt;
using Microsoft.Data.SqlClient;

namespace HomeEnergy.IntegrationTests.Simulation;

/// <summary>Demostraciones aceleradas por la API (RF-35, RNF-16; XVI-F-5): creación, consulta, detención y eliminación; CP-20 parcial.</summary>
public sealed class SimulationsApiTests(SqlServerFixture sql)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly DateTime InicioVirtual = new(2026, 12, 7, 6, 0, 0, DateTimeKind.Utc);

    private sealed record DispositivoSim(int DispositivoId, string EstadoSensor, string Escenario, DateTime? UltimaLecturaUtc);

    private sealed record Simulacion(Guid Id, string Estado, int VelocidadSolicitada, decimal? VelocidadEfectiva, DateTime InicioVirtualUtc,
        DateTime? InstanteVirtualUtc, DateTime InstanteRealUtc, DateTime? FinUtc, List<DispositivoSim> Dispositivos);

    private sealed record Tipo(int TipoId, string Nombre);

    private sealed record Creado(int DispositivoId);

    private sealed record Hogar(int HogarId);

    private sealed record Problema(int Status, string Title, Dictionary<string, string[]>? Errors);

    private sealed record Resumen(decimal TotalPotenciaW, List<Actual> Dispositivos);

    private sealed record Actual(int Id, decimal? PotenciaW, decimal ConsumoHoyKWh);

    private async Task<(ApiFactory Api, HttpClient Http, int HogarId, int[] D)> PreparaAsync(int dispositivos = 2, string correo = "ana@example.com", ApiFactory? existente = null)
    {
        var api = existente ?? new ApiFactory(await ApiFactory.NuevaBaseInexistenteAsync(sql), MosquittoTestBroker.FreePort());
        var http = await ApiSesion.RegistrarYEntrarAsync(api, correo);
        var hogar = (await http.GetFromJsonAsync<Hogar>("/api/v1/household", JsonSerializerOptions.Web, Ct))!.HogarId;
        var tipo = (await http.GetFromJsonAsync<List<Tipo>>("/api/v1/device-types", JsonSerializerOptions.Web, Ct))!.Single(t => t.Nombre == "Televisor").TipoId;
        var ids = new List<int>();
        for (var i = 0; i < dispositivos; i++)
        {
            var r = await http.PostAsJsonAsync("/api/v1/devices", new { nombre = $"TV {i}", tipoId = tipo, habitacion = "Sala" }, Ct);
            ids.Add((await r.Content.ReadFromJsonAsync<Creado>(JsonSerializerOptions.Web, Ct))!.DispositivoId);
        }
        return (api, http, hogar, [.. ids]);
    }

    private static Task<HttpResponseMessage> CrearAsync(HttpClient http, int[] ids, int velocidad = 60) =>
        http.PostAsJsonAsync("/api/v1/simulations", new { deviceIds = ids, velocidad, inicioVirtualUtc = InicioVirtual }, Ct);

    private static async Task<string> MuestraAsync(ApiFactory api, int hogar, int dispositivo, Guid? sesion, DateTime instante, decimal potencia = 1000m)
    {
        await using var c = new SqlConnection(api.ConnectionString);
        return await c.QuerySingleAsync<string>("""
            DECLARE @r TABLE (Resultado varchar(20), Motivo nvarchar(200), MedicionId bigint, Integrada bit, ConsumoHoyKWh decimal(18,9), CambioAActivo bit, Revision bigint, AlertaId int, ComandoId uniqueidentifier);
            DECLARE @rev bigint = COALESCE((SELECT Revision FROM simulation.DispositivoSimulacion WHERE SesionSimulacionId = @sesion AND DispositivoId = @dispositivo),
                                           (SELECT Revision FROM devices.Dispositivo WHERE DispositivoId = @dispositivo));
            INSERT INTO @r EXEC telemetry.PRC_MEDICION_REGISTRAR @MensajeId = @mensaje, @HogarId = @hogar, @DispositivoId = @dispositivo,
                @SesionSimulacionId = @sesion, @Revision = @rev, @PotenciaW = @potencia, @InstanteUtc = @instante, @RecibidoUtc = @instante;
            SELECT Resultado FROM @r;
            """, new { mensaje = Guid.NewGuid(), hogar, dispositivo, sesion, instante, potencia });
    }

    [Fact]
    public async Task POST_crea_la_sesion_iniciando_y_GET_la_devuelve_con_sus_dispositivos()
    {
        var (api, http, _, d) = await PreparaAsync();
        await using var _ = api;

        var r = await CrearAsync(http, d, 360);

        Assert.Equal(HttpStatusCode.Accepted, r.StatusCode);
        var s = (await r.Content.ReadFromJsonAsync<Simulacion>(JsonSerializerOptions.Web, Ct))!;
        Assert.Equal(("iniciando", 360, InicioVirtual), (s.Estado, s.VelocidadSolicitada, s.InicioVirtualUtc));
        Assert.Equal($"/api/v1/simulations/{s.Id}", r.Headers.Location!.OriginalString);
        Assert.Equal(d, s.Dispositivos.Select(x => x.DispositivoId));
        Assert.All(s.Dispositivos, x => Assert.Equal(("pendiente", "normal"), (x.EstadoSensor, x.Escenario)));
        var get = await http.GetFromJsonAsync<Simulacion>($"/api/v1/simulations/{s.Id}", JsonSerializerOptions.Web, Ct);
        var activa = await http.GetFromJsonAsync<Simulacion>("/api/v1/simulations/active", JsonSerializerOptions.Web, Ct);
        Assert.Equal((s.Id, s.Id), (get!.Id, activa!.Id));
    }

    [Fact]
    public async Task Los_instantes_se_serializan_en_UTC_con_Z()
    {
        var (api, http, _, d) = await PreparaAsync();
        await using var _ = api;
        var s = (await (await CrearAsync(http, d)).Content.ReadFromJsonAsync<Simulacion>(JsonSerializerOptions.Web, Ct))!;

        var json = await http.GetStringAsync($"/api/v1/simulations/{s.Id}", Ct);

        using var doc = JsonDocument.Parse(json);
        Assert.Equal("2026-12-07T06:00:00Z", doc.RootElement.GetProperty("inicioVirtualUtc").GetString());
        Assert.EndsWith("Z", doc.RootElement.GetProperty("instanteRealUtc").GetString());
    }

    [Fact]
    public async Task Segunda_sesion_activa_409()
    {
        var (api, http, _, d) = await PreparaAsync();
        await using var _ = api;
        Assert.Equal(HttpStatusCode.Accepted, (await CrearAsync(http, d)).StatusCode);

        var r = await CrearAsync(http, d);

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
    }

    [Theory]
    [InlineData(7, 60, "deviceIds")]
    [InlineData(0, 60, "deviceIds")]
    [InlineData(1, 120, "velocidad")]
    public async Task Mas_de_seis_dispositivos_400(int cantidad, int velocidad, string campo)
    {
        var (api, http, _, d) = await PreparaAsync(Math.Max(cantidad, 1));
        await using var _ = api;

        var r = await CrearAsync(http, d.Take(cantidad).ToArray(), velocidad);

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        var p = await r.Content.ReadFromJsonAsync<Problema>(JsonSerializerOptions.Web, Ct);
        Assert.Contains(p!.Errors!.Keys, k => string.Equals(k, campo, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Dispositivo_eliminado_o_de_otro_hogar_400()
    {
        var (api, http, _, d) = await PreparaAsync();
        await using var _ = api;
        var (_, otro, _, ajenos) = await PreparaAsync(1, "beto@example.com", api);
        Assert.Equal(HttpStatusCode.NoContent, (await http.DeleteAsync($"/api/v1/devices/{d[1]}", Ct)).StatusCode);

        var eliminado = await CrearAsync(http, d);
        var ajeno = await CrearAsync(otro, [d[0]]);

        Assert.Equal((HttpStatusCode.BadRequest, HttpStatusCode.BadRequest), (eliminado.StatusCode, ajeno.StatusCode));
        Assert.Equal(HttpStatusCode.Accepted, (await CrearAsync(otro, ajenos)).StatusCode);
    }

    [Fact]
    public async Task CP20_parcial_sesion_no_altera_normal_ni_otro_hogar_y_cierre_rechaza_lecturas()
    {
        var (api, http, hogar, d) = await PreparaAsync(1);
        await using var _ = api;
        var (_, otro, _, _) = await PreparaAsync(0, "beto@example.com", api);
        var ahora = DateTime.UtcNow;
        Assert.Equal("INSERTADA", await MuestraAsync(api, hogar, d[0], null, ahora.AddSeconds(-5), 47m));
        Assert.Equal("INSERTADA", await MuestraAsync(api, hogar, d[0], null, ahora, 47m));
        var normalAntes = JsonSerializer.Serialize(await http.GetFromJsonAsync<Resumen>("/api/v1/consumption/current", JsonSerializerOptions.Web, Ct));
        var s = (await (await CrearAsync(http, d)).Content.ReadFromJsonAsync<Simulacion>(JsonSerializerOptions.Web, Ct))!;

        for (var i = 0; i <= 12; i++)
            Assert.Equal("INSERTADA", await MuestraAsync(api, hogar, d[0], s.Id, InicioVirtual.AddSeconds(5 * i)));

        Assert.Equal(normalAntes, JsonSerializer.Serialize(await http.GetFromJsonAsync<Resumen>("/api/v1/consumption/current", JsonSerializerOptions.Web, Ct)));
        Assert.Equal(HttpStatusCode.NotFound, (await otro.GetAsync($"/api/v1/simulations/{s.Id}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await otro.PostAsync($"/api/v1/simulations/{s.Id}/stop", null, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await otro.DeleteAsync($"/api/v1/simulations/{s.Id}", Ct)).StatusCode);

        Assert.Equal(HttpStatusCode.Conflict, (await http.DeleteAsync($"/api/v1/simulations/{s.Id}", Ct)).StatusCode);
        var stop = await http.PostAsync($"/api/v1/simulations/{s.Id}/stop", null, Ct);
        Assert.Equal(HttpStatusCode.OK, stop.StatusCode);
        Assert.Equal("cerrada", (await stop.Content.ReadFromJsonAsync<Simulacion>(JsonSerializerOptions.Web, Ct))!.Estado);
        Assert.Equal("RECHAZADA", await MuestraAsync(api, hogar, d[0], s.Id, InicioVirtual.AddSeconds(65)));
        Assert.Equal(HttpStatusCode.NoContent, (await http.GetAsync("/api/v1/simulations/active", Ct)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await http.DeleteAsync($"/api/v1/simulations/{s.Id}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync($"/api/v1/simulations/{s.Id}", Ct)).StatusCode);
        await using var c = new SqlConnection(api.ConnectionString);
        Assert.Equal((0, 2), await c.QuerySingleAsync<(int, int)>(
            "SELECT (SELECT COUNT(*) FROM telemetry.Medicion WHERE SesionSimulacionId IS NOT NULL), (SELECT COUNT(*) FROM telemetry.Medicion WHERE SesionSimulacionId IS NULL)"));
    }
}
