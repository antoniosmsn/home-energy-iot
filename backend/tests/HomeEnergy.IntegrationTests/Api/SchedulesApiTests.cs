using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HomeEnergy.IntegrationTests.Mqtt;

namespace HomeEnergy.IntegrationTests.Api;

/// <summary>Horarios por la API (RF-23; CP-21): alta, edición, baja y validaciones de control, protección y contradicción.</summary>
public sealed class SchedulesApiTests(SqlServerFixture sql)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record Tipo(int TipoId, string Nombre);

    private sealed record Dispositivo(int DispositivoId);

    private sealed record Horario(int HorarioId, int DispositivoId, string Accion, int DiasSemana, string Hora, bool Activo);

    private sealed record Problema(int Status, string? Type, string Title);

    private async Task<ApiFactory> ApiAsync() => new(await ApiFactory.NuevaBaseInexistenteAsync(sql), MosquittoTestBroker.FreePort());

    private static async Task<int> EquipoAsync(HttpClient http, string tipo = "Televisor", bool control = true)
    {
        var tipos = await http.GetFromJsonAsync<List<Tipo>>("/api/v1/device-types", JsonSerializerOptions.Web, Ct);
        var r = await http.PostAsJsonAsync("/api/v1/devices", new { nombre = tipo, tipoId = tipos!.Single(t => t.Nombre == tipo).TipoId, habitacion = "Sala" }, Ct);
        var id = (await r.Content.ReadFromJsonAsync<Dispositivo>(JsonSerializerOptions.Web, Ct))!.DispositivoId;
        if (control)
            Assert.Equal(HttpStatusCode.OK, (await http.PutAsJsonAsync($"/api/v1/devices/{id}/control", new { controlRemotoHabilitado = true, apagadoAutomatico = false }, Ct)).StatusCode);
        return id;
    }

    private static Task<HttpResponseMessage> CrearAsync(HttpClient http, int id, string accion, int dias, string hora, bool activo = true) =>
        http.PostAsJsonAsync($"/api/v1/devices/{id}/schedules", new { accion, diasSemana = dias, hora, activo }, Ct);

    private static async Task<string?> TipoProblemaAsync(HttpResponseMessage r) =>
        (await r.Content.ReadFromJsonAsync<Problema>(JsonSerializerOptions.Web, Ct))!.Type;

    [Fact]
    public async Task Alta_edicion_listado_y_baja_de_un_horario()
    {
        await using var api = await ApiAsync();
        var http = await ApiSesion.RegistrarYEntrarAsync(api, "ana@example.com");
        var tv = await EquipoAsync(http);

        var r = await CrearAsync(http, tv, "apagar", 31, "22:30");
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var h = (await r.Content.ReadFromJsonAsync<Horario>(JsonSerializerOptions.Web, Ct))!;
        Assert.Equal((tv, "apagar", 31, "22:30", true), (h.DispositivoId, h.Accion, h.DiasSemana, h.Hora, h.Activo));

        var put = await http.PutAsJsonAsync($"/api/v1/devices/{tv}/schedules/{h.HorarioId}", new { accion = "encender", diasSemana = 96, hora = "07:05", activo = false }, Ct);
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        var lista = await http.GetFromJsonAsync<List<Horario>>($"/api/v1/devices/{tv}/schedules", JsonSerializerOptions.Web, Ct);
        Assert.Equal(new Horario(h.HorarioId, tv, "encender", 96, "07:05", false), Assert.Single(lista!));

        Assert.Equal(HttpStatusCode.NoContent, (await http.DeleteAsync($"/api/v1/devices/{tv}/schedules/{h.HorarioId}", Ct)).StatusCode);
        Assert.Empty((await http.GetFromJsonAsync<List<Horario>>($"/api/v1/devices/{tv}/schedules", JsonSerializerOptions.Web, Ct))!);
        Assert.Equal(HttpStatusCode.NotFound, (await http.DeleteAsync($"/api/v1/devices/{tv}/schedules/{h.HorarioId}", Ct)).StatusCode);
    }

    [Fact]
    public async Task Horario_contradictorio_devuelve_409()
    {
        await using var api = await ApiAsync();
        var http = await ApiSesion.RegistrarYEntrarAsync(api, "ana@example.com");
        var tv = await EquipoAsync(http);
        await CrearAsync(http, tv, "apagar", 3, "22:00");

        var r = await CrearAsync(http, tv, "encender", 2, "22:00");

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.EndsWith("horario-contradictorio", await TipoProblemaAsync(r));
    }

    [Fact]
    public async Task CP21_horario_de_apagado_en_protegido_y_equipo_sin_control_devuelven_422()
    {
        await using var api = await ApiAsync();
        var http = await ApiSesion.RegistrarYEntrarAsync(api, "ana@example.com");
        var refri = await EquipoAsync(http, "Refrigeradora", control: false);
        var tvSinControl = await EquipoAsync(http, control: false);

        var protegido = await CrearAsync(http, refri, "apagar", 127, "12:00");
        var sinControl = await CrearAsync(http, tvSinControl, "encender", 127, "12:00");

        Assert.Equal(HttpStatusCode.UnprocessableEntity, protegido.StatusCode);
        Assert.EndsWith("protegido", await TipoProblemaAsync(protegido));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, sinControl.StatusCode);
        Assert.EndsWith("no-controlable", await TipoProblemaAsync(sinControl));
    }

    [Theory]
    [InlineData("prender", 1, "12:00")]
    [InlineData("apagar", 0, "12:00")]
    [InlineData("apagar", 128, "12:00")]
    [InlineData("apagar", 1, "24:00")]
    [InlineData("apagar", 1, "7:5")]
    public async Task Datos_invalidos_devuelven_400(string accion, int dias, string hora)
    {
        await using var api = await ApiAsync();
        var http = await ApiSesion.RegistrarYEntrarAsync(api, "ana@example.com");
        var tv = await EquipoAsync(http);

        Assert.Equal(HttpStatusCode.BadRequest, (await CrearAsync(http, tv, accion, dias, hora)).StatusCode);
    }

    [Fact]
    public async Task Horario_de_otro_hogar_devuelve_404()
    {
        await using var api = await ApiAsync();
        var ana = await ApiSesion.RegistrarYEntrarAsync(api, "ana@example.com");
        var tv = await EquipoAsync(ana);
        var h = (await (await CrearAsync(ana, tv, "apagar", 127, "12:00")).Content.ReadFromJsonAsync<Horario>(JsonSerializerOptions.Web, Ct))!;
        var luis = await ApiSesion.RegistrarYEntrarAsync(api, "luis@example.com");

        Assert.Equal(HttpStatusCode.NotFound, (await luis.GetAsync($"/api/v1/devices/{tv}/schedules", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await CrearAsync(luis, tv, "apagar", 127, "13:00")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await luis.PutAsJsonAsync($"/api/v1/devices/{tv}/schedules/{h.HorarioId}",
            new { accion = "apagar", diasSemana = 1, hora = "13:00", activo = true }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await luis.DeleteAsync($"/api/v1/devices/{tv}/schedules/{h.HorarioId}", Ct)).StatusCode);
    }
}
