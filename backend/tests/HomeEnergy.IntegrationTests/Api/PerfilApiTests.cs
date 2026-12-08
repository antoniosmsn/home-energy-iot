using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using HomeEnergy.IntegrationTests.Mqtt;
using Microsoft.Data.SqlClient;

namespace HomeEnergy.IntegrationTests.Api;

/// <summary>Perfil de simulación y escenario por la API (RF-07; XVI-F-3 GET/PUT /devices/{id}/profile; RF-32).</summary>
public sealed class PerfilApiTests(SqlServerFixture sql)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record Perfil(decimal PotenciaBaseW, decimal VariacionPct, string PeriodosUso, string Escenario, long Revision);

    private sealed record Creado(int DispositivoId, long Revision);

    private sealed record Tipo(int TipoId, string Nombre);

    private sealed record Problema(int Status, string Title, Dictionary<string, string[]>? Errors);

    private async Task<(ApiFactory Api, HttpClient Http, int DispositivoId)> PreparaAsync(string correo = "ana@example.com")
    {
        var api = new ApiFactory(await ApiFactory.NuevaBaseInexistenteAsync(sql), MosquittoTestBroker.FreePort());
        var http = await ApiSesion.RegistrarYEntrarAsync(api, correo);
        var tipo = (await http.GetFromJsonAsync<List<Tipo>>("/api/v1/device-types", JsonSerializerOptions.Web, Ct))!.Single(t => t.Nombre == "Televisor").TipoId;
        var r = await http.PostAsJsonAsync("/api/v1/devices", new { nombre = "TV sala", tipoId = tipo, habitacion = "Sala" }, Ct);
        var creado = (await r.Content.ReadFromJsonAsync<Creado>(JsonSerializerOptions.Web, Ct))!;
        return (api, http, creado.DispositivoId);
    }

    [Fact]
    public async Task GET_profile_devuelve_el_perfil_con_la_revision_vigente()
    {
        var (api, http, id) = await PreparaAsync();
        await using var _ = api;

        var p = await http.GetFromJsonAsync<Perfil>($"/api/v1/devices/{id}/profile", JsonSerializerOptions.Web, Ct);

        Assert.Equal(new Perfil(47m, 10m, "19:00-23:00", "normal", 1), p);
    }

    [Fact]
    public async Task PUT_profile_con_la_revision_vigente_guarda_incrementa_y_encola_la_operacion()
    {
        var (api, http, id) = await PreparaAsync();
        await using var _ = api;

        var r = await http.PutAsJsonAsync($"/api/v1/devices/{id}/profile",
            new { potenciaBaseW = 60m, variacionPct = 5m, periodosUso = "18:00-23:30", escenario = "elevado", revision = 1 }, Ct);

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(new Perfil(60m, 5m, "18:00-23:30", "elevado", 2), await r.Content.ReadFromJsonAsync<Perfil>(JsonSerializerOptions.Web, Ct));
        await using var conn = new SqlConnection(api.ConnectionString);
        var (estado, abiertas) = await conn.QuerySingleAsync<(string, int)>(
            "SELECT d.EstadoSensor, (SELECT COUNT(*) FROM devices.OperacionSensor o WHERE o.DispositivoId = d.DispositivoId AND o.Revision = 2 AND o.Estado = N'pendiente') FROM devices.Dispositivo d WHERE d.DispositivoId = @id",
            new { id });
        Assert.Equal(("pendiente", 1), (estado, abiertas));
    }

    [Fact]
    public async Task PUT_profile_con_revision_vieja_409()
    {
        var (api, http, id) = await PreparaAsync();
        await using var _ = api;
        var cuerpo = new { potenciaBaseW = 60m, variacionPct = 5m, periodosUso = "18:00-23:00", escenario = "normal", revision = 1 };
        Assert.Equal(HttpStatusCode.OK, (await http.PutAsJsonAsync($"/api/v1/devices/{id}/profile", cuerpo, Ct)).StatusCode);

        var r = await http.PutAsJsonAsync($"/api/v1/devices/{id}/profile", cuerpo, Ct);

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
    }

    [Theory]
    [InlineData("turbo", 60, "18:00-23:00", "escenario")]
    [InlineData("normal", 60.125, "18:00-23:00", "potenciaBaseW")]
    [InlineData("normal", 60, "18:00", "periodosUso")]
    public async Task PUT_profile_escenario_invalido_400(string escenario, double potencia, string periodos, string campo)
    {
        var (api, http, id) = await PreparaAsync();
        await using var _ = api;

        var r = await http.PutAsJsonAsync($"/api/v1/devices/{id}/profile",
            new { potenciaBaseW = (decimal)potencia, variacionPct = 5m, periodosUso = periodos, escenario, revision = 1 }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        var p = await r.Content.ReadFromJsonAsync<Problema>(JsonSerializerOptions.Web, Ct);
        Assert.Contains(p!.Errors!.Keys, k => string.Equals(k, campo, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Perfil_de_otro_hogar_responde_404()
    {
        var (api, _, id) = await PreparaAsync("a@example.com");
        await using var __ = api;
        var b = await ApiSesion.RegistrarYEntrarAsync(api, "b@example.com");

        var get = await b.GetAsync($"/api/v1/devices/{id}/profile", Ct);
        var put = await b.PutAsJsonAsync($"/api/v1/devices/{id}/profile",
            new { potenciaBaseW = 60m, variacionPct = 5m, periodosUso = "18:00-23:00", escenario = "normal", revision = 1 }, Ct);

        Assert.Equal((HttpStatusCode.NotFound, HttpStatusCode.NotFound), (get.StatusCode, put.StatusCode));
    }
}
