using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using HomeEnergy.IntegrationTests.Mqtt;
using Microsoft.Data.SqlClient;

namespace HomeEnergy.IntegrationTests.Api;

/// <summary>Comandos manuales e historial por la API (XVI-F-5; RF-24, RF-31; RNF-02). Sin simulador: quedan pendientes.</summary>
public sealed class CommandsApiTests(SqlServerFixture sql)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record Tipo(int TipoId, string Nombre);

    private sealed record Dispositivo(int DispositivoId);

    private sealed record Aceptado(Guid ComandoId, string Estado, string Origen, string Accion, DateTime EnviadoUtc);

    private sealed record Comando(Guid ComandoId, int DispositivoId, string Dispositivo, string Accion, string Origen, string Estado, DateTime CreadoUtc);

    private sealed record Pagina(List<Comando> Items, int Total, int Page, int PageSize);

    private sealed record Problema(int Status, string? Type, string Title);

    private async Task<ApiFactory> ApiAsync() => new(await ApiFactory.NuevaBaseInexistenteAsync(sql), MosquittoTestBroker.FreePort());

    private static async Task<int> TelevisorAsync(HttpClient http, bool control = true)
    {
        var tipos = await http.GetFromJsonAsync<List<Tipo>>("/api/v1/device-types", JsonSerializerOptions.Web, Ct);
        var r = await http.PostAsJsonAsync("/api/v1/devices", new { nombre = "TV", tipoId = tipos!.Single(t => t.Nombre == "Televisor").TipoId, habitacion = "Sala" }, Ct);
        var id = (await r.Content.ReadFromJsonAsync<Dispositivo>(JsonSerializerOptions.Web, Ct))!.DispositivoId;
        if (control)
            Assert.Equal(HttpStatusCode.OK, (await http.PutAsJsonAsync($"/api/v1/devices/{id}/control", new { controlRemotoHabilitado = true, apagadoAutomatico = false }, Ct)).StatusCode);
        return id;
    }

    private static Task<HttpResponseMessage> ComandoAsync(HttpClient http, int id, string accion, bool confirmar = false, Guid? requestId = null) =>
        http.PostAsJsonAsync($"/api/v1/devices/{id}/commands", new { accion, confirmarDesbloqueo = confirmar, requestId = requestId ?? Guid.NewGuid() }, Ct);

    private static async Task<string?> TipoProblemaAsync(HttpResponseMessage r) =>
        (await r.Content.ReadFromJsonAsync<Problema>(JsonSerializerOptions.Web, Ct))!.Type;

    [Fact]
    public async Task Comando_manual_devuelve_202_pendiente_y_el_historial_lo_muestra()
    {
        await using var api = await ApiAsync();
        var http = await ApiSesion.RegistrarYEntrarAsync(api, "ana@example.com");
        var tv = await TelevisorAsync(http);

        var r = await ComandoAsync(http, tv, "apagar");

        Assert.Equal(HttpStatusCode.Accepted, r.StatusCode);
        var a = (await r.Content.ReadFromJsonAsync<Aceptado>(JsonSerializerOptions.Web, Ct))!;
        Assert.Equal(("pendiente", "manual", "apagar"), (a.Estado, a.Origen, a.Accion));
        Assert.Equal($"/api/v1/commands/{a.ComandoId}", r.Headers.Location!.OriginalString);

        var uno = await http.GetFromJsonAsync<Comando>($"/api/v1/commands/{a.ComandoId}", JsonSerializerOptions.Web, Ct);
        Assert.Equal((tv, "TV", "pendiente"), (uno!.DispositivoId, uno.Dispositivo, uno.Estado));
        var hoy = DateTime.UtcNow;
        var pagina = await http.GetFromJsonAsync<Pagina>(
            $"/api/v1/commands?deviceId={tv}&desde={hoy.AddHours(-1):O}&hasta={hoy.AddHours(1):O}", JsonSerializerOptions.Web, Ct);
        Assert.Equal(a.ComandoId, Assert.Single(pagina!.Items).ComandoId);
        Assert.Empty((await http.GetFromJsonAsync<Pagina>($"/api/v1/commands?desde={hoy.AddDays(1):O}", JsonSerializerOptions.Web, Ct))!.Items);
    }

    [Fact]
    public async Task Segundo_comando_con_uno_pendiente_devuelve_409()
    {
        await using var api = await ApiAsync();
        var http = await ApiSesion.RegistrarYEntrarAsync(api, "ana@example.com");
        var tv = await TelevisorAsync(http);
        await ComandoAsync(http, tv, "apagar");

        var r = await ComandoAsync(http, tv, "encender");

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.EndsWith("comando-pendiente", await TipoProblemaAsync(r));
    }

    [Fact]
    public async Task Control_deshabilitado_devuelve_422_y_no_registra_comando()
    {
        await using var api = await ApiAsync();
        var http = await ApiSesion.RegistrarYEntrarAsync(api, "ana@example.com");
        var tv = await TelevisorAsync(http, control: false);

        var r = await ComandoAsync(http, tv, "apagar");

        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        Assert.EndsWith("no-controlable", await TipoProblemaAsync(r));
        await using var c = new SqlConnection(api.ConnectionString);
        Assert.Equal(0, await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM automation.Comando"));
    }

    [Fact]
    public async Task Encender_bloqueado_sin_confirmacion_devuelve_409_requiere_confirmacion()
    {
        await using var api = await ApiAsync();
        var http = await ApiSesion.RegistrarYEntrarAsync(api, "ana@example.com");
        var tv = await TelevisorAsync(http);
        await using (var c = new SqlConnection(api.ConnectionString))
            await c.ExecuteAsync("UPDATE devices.Dispositivo SET BloqueadoPorLimite = 1, EstadoConfirmado = 0 WHERE DispositivoId = @tv", new { tv });

        var sin = await ComandoAsync(http, tv, "encender");
        var con = await ComandoAsync(http, tv, "encender", confirmar: true);

        Assert.Equal(HttpStatusCode.Conflict, sin.StatusCode);
        Assert.EndsWith("requiere-confirmacion", await TipoProblemaAsync(sin));
        Assert.Equal(HttpStatusCode.Accepted, con.StatusCode);
    }

    [Fact]
    public async Task Mismo_requestId_devuelve_el_original_y_con_otra_accion_409()
    {
        await using var api = await ApiAsync();
        var http = await ApiSesion.RegistrarYEntrarAsync(api, "ana@example.com");
        var tv = await TelevisorAsync(http);
        var requestId = Guid.NewGuid();
        var original = (await (await ComandoAsync(http, tv, "apagar", requestId: requestId)).Content.ReadFromJsonAsync<Aceptado>(JsonSerializerOptions.Web, Ct))!;

        var repetida = await ComandoAsync(http, tv, "apagar", requestId: requestId);
        var distinta = await ComandoAsync(http, tv, "encender", requestId: requestId);

        Assert.Equal(HttpStatusCode.Accepted, repetida.StatusCode);
        Assert.Equal(original.ComandoId, (await repetida.Content.ReadFromJsonAsync<Aceptado>(JsonSerializerOptions.Web, Ct))!.ComandoId);
        Assert.Equal(HttpStatusCode.Conflict, distinta.StatusCode);
        Assert.EndsWith("solicitud-distinta", await TipoProblemaAsync(distinta));
    }

    [Theory]
    [InlineData("reiniciar")]
    [InlineData("")]
    public async Task Accion_invalida_devuelve_400(string accion)
    {
        await using var api = await ApiAsync();
        var http = await ApiSesion.RegistrarYEntrarAsync(api, "ana@example.com");
        var tv = await TelevisorAsync(http);

        Assert.Equal(HttpStatusCode.BadRequest, (await ComandoAsync(http, tv, accion)).StatusCode);
    }

    [Fact]
    public async Task Comando_y_dispositivo_de_otro_hogar_devuelven_404()
    {
        await using var api = await ApiAsync();
        var ana = await ApiSesion.RegistrarYEntrarAsync(api, "ana@example.com");
        var beto = await ApiSesion.RegistrarYEntrarAsync(api, "beto@example.com", "Beto");
        var tv = await TelevisorAsync(ana);
        var a = (await (await ComandoAsync(ana, tv, "apagar")).Content.ReadFromJsonAsync<Aceptado>(JsonSerializerOptions.Web, Ct))!;

        Assert.Equal(HttpStatusCode.NotFound, (await ComandoAsync(beto, tv, "encender")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await beto.GetAsync($"/api/v1/commands/{a.ComandoId}", Ct)).StatusCode);
        Assert.Empty((await beto.GetFromJsonAsync<Pagina>("/api/v1/commands", JsonSerializerOptions.Web, Ct))!.Items);
    }
}
