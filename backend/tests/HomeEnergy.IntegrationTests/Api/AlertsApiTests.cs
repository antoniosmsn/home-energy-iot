using System.Data;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using HomeEnergy.IntegrationTests.Mqtt;
using Microsoft.Data.SqlClient;

namespace HomeEnergy.IntegrationTests.Api;

/// <summary>Límite, control y alertas por la API (XVI-F-3/4; RF-17 a RF-19, RF-24, RF-25; CP-09; RNF-02, RNF-13).</summary>
public sealed class AlertsApiTests(SqlServerFixture sql)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record Tipo(int TipoId, string Nombre, bool Protegido, bool Controlable);

    private sealed record Limite(decimal KWhDiarios, string? Fuente);

    private sealed record Dispositivo(int DispositivoId, string Tipo, bool ControlRemotoHabilitado, bool ApagadoAutomatico, bool BloqueadoPorLimite,
        bool Protegido, bool Controlable, Limite? Limite);

    private sealed record Alerta(int AlertaId, int DispositivoId, string Dispositivo, DateOnly DiaLocal, decimal LimiteKWh, decimal ConsumoKWh,
        DateTime CreadaUtc, bool Leida);

    private sealed record Problema(int Status, string? Type, string Title, Dictionary<string, string[]>? Errors);

    private async Task<ApiFactory> ApiAsync() => new(await ApiFactory.NuevaBaseInexistenteAsync(sql), MosquittoTestBroker.FreePort());

    private static async Task<Dispositivo> CrearAsync(HttpClient http, string tipo)
    {
        var tipos = await http.GetFromJsonAsync<List<Tipo>>("/api/v1/device-types", JsonSerializerOptions.Web, Ct);
        var r = await http.PostAsJsonAsync("/api/v1/devices", new { nombre = tipo, tipoId = tipos!.Single(t => t.Nombre == tipo).TipoId, habitacion = "Sala" }, Ct);
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<Dispositivo>(JsonSerializerOptions.Web, Ct))!;
    }

    private static Task<HttpResponseMessage> ControlAsync(HttpClient http, int id, bool control, bool apagado) =>
        http.PutAsJsonAsync($"/api/v1/devices/{id}/control", new { controlRemotoHabilitado = control, apagadoAutomatico = apagado }, Ct);

    /// <summary>Dos muestras de 36 000 W separadas 5 s (0,05 kWh) por el SP, como las procesaría el bus MQTT.</summary>
    private static async Task SuperarLimiteAsync(ApiFactory api, int dispositivoId)
    {
        await using var c = new SqlConnection(api.ConnectionString);
        var (hogar, revision) = await c.QuerySingleAsync<(int, long)>("SELECT HogarId, Revision FROM devices.Dispositivo WHERE DispositivoId = @dispositivoId", new { dispositivoId });
        var t = DateTime.UtcNow.AddSeconds(-30);
        foreach (var s in new[] { 0, 5 })
            await c.ExecuteAsync("""
                DECLARE @r TABLE (Resultado varchar(20), Motivo nvarchar(200), MedicionId bigint, Integrada bit, ConsumoHoyKWh decimal(18,9),
                                  CambioAActivo bit, Revision bigint, AlertaId int, ComandoId uniqueidentifier);
                INSERT INTO @r EXEC telemetry.PRC_MEDICION_REGISTRAR @MensajeId = @m, @HogarId = @hogar, @DispositivoId = @dispositivoId,
                    @SesionSimulacionId = NULL, @Revision = @revision, @PotenciaW = 36000, @InstanteUtc = @i, @RecibidoUtc = @i;
                """, new { m = Guid.NewGuid(), hogar, dispositivoId, revision, i = t.AddSeconds(s) });
    }

    [Fact]
    public async Task Limite_se_guarda_y_el_detalle_lo_muestra()
    {
        await using var api = await ApiAsync();
        var http = await ApiSesion.RegistrarYEntrarAsync(api, "ana@example.com");
        var tv = await CrearAsync(http, "Televisor");
        Assert.Null(tv.Limite); // RF-16: el catálogo solo sugiere; el límite lo fija la persona usuaria

        var r = await http.PutAsJsonAsync($"/api/v1/devices/{tv.DispositivoId}/limit", new { kWhDiarios = 0.25m, fuente = "Hábitos de la familia" }, Ct);

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var d = await r.Content.ReadFromJsonAsync<Dispositivo>(JsonSerializerOptions.Web, Ct);
        Assert.Equal(new Limite(0.25m, "Hábitos de la familia"), d!.Limite);
        await using var c = new SqlConnection(api.ConnectionString);
        Assert.Equal(1, await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM audit.Bitacora WHERE Evento = N'LIMITE_CAMBIADO'"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(10000)]
    [InlineData(0.125)]
    public async Task Limite_fuera_de_rango_devuelve_400(decimal kWh)
    {
        await using var api = await ApiAsync();
        var http = await ApiSesion.RegistrarYEntrarAsync(api, "ana@example.com");
        var tv = await CrearAsync(http, "Televisor");

        var r = await http.PutAsJsonAsync($"/api/v1/devices/{tv.DispositivoId}/limit", new { kWhDiarios = kWh }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        var p = await r.Content.ReadFromJsonAsync<Problema>(JsonSerializerOptions.Web, Ct);
        Assert.Contains("KWhDiarios", p!.Errors!.Keys, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Control_y_apagado_automatico_se_habilitan_en_un_equipo_elegible()
    {
        await using var api = await ApiAsync();
        var http = await ApiSesion.RegistrarYEntrarAsync(api, "ana@example.com");
        var tv = await CrearAsync(http, "Televisor");
        Assert.False(tv.ControlRemotoHabilitado); // desactivado inicialmente (RF-24)
        Assert.False(tv.ApagadoAutomatico);       // desactivado por defecto (RF-25)

        var r = await ControlAsync(http, tv.DispositivoId, control: true, apagado: true);

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var d = await r.Content.ReadFromJsonAsync<Dispositivo>(JsonSerializerOptions.Web, Ct);
        Assert.True(d!.ControlRemotoHabilitado);
        Assert.True(d.ApagadoAutomatico);
        await using var c = new SqlConnection(api.ConnectionString);
        Assert.Equal(1, await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM audit.Bitacora WHERE Evento = N'CONTROL_CAMBIADO'"));
    }

    [Theory]
    [InlineData("Refrigeradora")]
    [InlineData("Equipo médico")]
    [InlineData("Módem/router")]
    [InlineData("Alarma/cámaras")]
    public async Task CP09_apagado_automatico_se_rechaza_en_los_cuatro_tipos_protegidos(string tipo)
    {
        await using var api = await ApiAsync();
        var http = await ApiSesion.RegistrarYEntrarAsync(api, "ana@example.com");
        var d = await CrearAsync(http, tipo);

        var r = await ControlAsync(http, d.DispositivoId, control: true, apagado: true);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        var p = await r.Content.ReadFromJsonAsync<Problema>(JsonSerializerOptions.Web, Ct);
        Assert.EndsWith("protegido", p!.Type);
        var actual = await http.GetFromJsonAsync<Dispositivo>($"/api/v1/devices/{d.DispositivoId}", JsonSerializerOptions.Web, Ct);
        Assert.False(actual!.ApagadoAutomatico);
        await using var c = new SqlConnection(api.ConnectionString);
        Assert.Equal(0, await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM automation.Comando"));
    }

    [Fact]
    public async Task Control_en_tipo_no_controlable_se_rechaza()
    {
        await using var api = await ApiAsync();
        var http = await ApiSesion.RegistrarYEntrarAsync(api, "ana@example.com");
        var d = await CrearAsync(http, "Refrigeradora");

        var r = await ControlAsync(http, d.DispositivoId, control: true, apagado: false);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        Assert.EndsWith("no-controlable", (await r.Content.ReadFromJsonAsync<Problema>(JsonSerializerOptions.Web, Ct))!.Type);
    }

    [Fact]
    public async Task Apagado_automatico_sin_control_remoto_se_rechaza()
    {
        await using var api = await ApiAsync();
        var http = await ApiSesion.RegistrarYEntrarAsync(api, "ana@example.com");
        var tv = await CrearAsync(http, "Televisor");

        var r = await ControlAsync(http, tv.DispositivoId, control: false, apagado: true);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        Assert.EndsWith("requiere-control", (await r.Content.ReadFromJsonAsync<Problema>(JsonSerializerOptions.Web, Ct))!.Type);
    }

    [Fact]
    public async Task Alertas_se_listan_y_marcar_leida_las_conserva()
    {
        await using var api = await ApiAsync();
        var http = await ApiSesion.RegistrarYEntrarAsync(api, "ana@example.com");
        var tv = await CrearAsync(http, "Televisor");
        Assert.Equal(HttpStatusCode.OK, (await http.PutAsJsonAsync($"/api/v1/devices/{tv.DispositivoId}/limit", new { kWhDiarios = 0.01m }, Ct)).StatusCode);
        await SuperarLimiteAsync(api, tv.DispositivoId);

        var alertas = await http.GetFromJsonAsync<List<Alerta>>("/api/v1/alerts", JsonSerializerOptions.Web, Ct);
        var a = Assert.Single(alertas!);
        Assert.Equal((tv.DispositivoId, "Televisor", 0.01m, 0.05m, false), (a.DispositivoId, a.Dispositivo, a.LimiteKWh, a.ConsumoKWh, a.Leida));

        Assert.Equal(HttpStatusCode.NoContent, (await http.PatchAsync($"/api/v1/alerts/{a.AlertaId}/read", null, Ct)).StatusCode);

        var despues = await http.GetFromJsonAsync<List<Alerta>>("/api/v1/alerts", JsonSerializerOptions.Web, Ct);
        Assert.True(Assert.Single(despues!).Leida);
    }

    [Fact]
    public async Task Alerta_y_dispositivo_de_otro_hogar_devuelven_404()
    {
        await using var api = await ApiAsync();
        var ana = await ApiSesion.RegistrarYEntrarAsync(api, "ana@example.com");
        var beto = await ApiSesion.RegistrarYEntrarAsync(api, "beto@example.com", "Beto");
        var tv = await CrearAsync(ana, "Televisor");
        await ana.PutAsJsonAsync($"/api/v1/devices/{tv.DispositivoId}/limit", new { kWhDiarios = 0.01m }, Ct);
        await SuperarLimiteAsync(api, tv.DispositivoId);
        var alerta = (await ana.GetFromJsonAsync<List<Alerta>>("/api/v1/alerts", JsonSerializerOptions.Web, Ct))!.Single();

        Assert.Empty((await beto.GetFromJsonAsync<List<Alerta>>("/api/v1/alerts", JsonSerializerOptions.Web, Ct))!);
        Assert.Equal(HttpStatusCode.NotFound, (await beto.PatchAsync($"/api/v1/alerts/{alerta.AlertaId}/read", null, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await beto.PutAsJsonAsync($"/api/v1/devices/{tv.DispositivoId}/limit", new { kWhDiarios = 5m }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ControlAsync(beto, tv.DispositivoId, true, false)).StatusCode);
    }
}
