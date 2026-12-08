using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using HomeEnergy.IntegrationTests.Mqtt;
using Microsoft.Data.SqlClient;

namespace HomeEnergy.IntegrationTests.Api;

/// <summary>Hogar, catálogo y dispositivos por la API (XVI-F-3; RF-04 a RF-06; RNF-02; CP-10).</summary>
public sealed class DevicesApiTests(SqlServerFixture sql)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record Perfil(decimal PotenciaBaseW, decimal VariacionPct, string PeriodosUso, string Escenario);

    private sealed record Dispositivo(int DispositivoId, string Nombre, int TipoId, string Tipo, string Habitacion, bool ControlRemotoHabilitado,
        bool Protegido, bool Controlable, bool? EstadoConfirmado, string EstadoSensor, long Revision, DateTime? UltimaLecturaUtc, Perfil Perfil, object? Limite);

    private sealed record Tipo(int TipoId, string Nombre, decimal PotenciaBaseW, bool Protegido);

    private sealed record Hogar(int HogarId);

    private sealed record Problema(int Status, string Title, Dictionary<string, string[]>? Errors);

    private async Task<ApiFactory> ApiAsync() => new(await ApiFactory.NuevaBaseInexistenteAsync(sql), MosquittoTestBroker.FreePort());

    private static async Task<int> TipoIdAsync(HttpClient http, string nombre) =>
        (await http.GetFromJsonAsync<List<Tipo>>("/api/v1/device-types", JsonSerializerOptions.Web, Ct))!.Single(t => t.Nombre == nombre).TipoId;

    private static async Task<Dispositivo> CrearAsync(HttpClient http, int tipoId, string nombre = "TV sala", object? perfil = null)
    {
        var r = await http.PostAsJsonAsync("/api/v1/devices", new { nombre, tipoId, habitacion = "Sala", perfil }, Ct);
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<Dispositivo>(JsonSerializerOptions.Web, Ct))!;
    }

    [Fact]
    public async Task Hogar_y_catalogo_activo_salen_de_la_identidad_del_token()
    {
        await using var api = await ApiAsync();
        var http = await ApiSesion.RegistrarYEntrarAsync(api, "ana@example.com");

        var hogar = await http.GetFromJsonAsync<Hogar>("/api/v1/household", JsonSerializerOptions.Web, Ct);
        var tipos = await http.GetFromJsonAsync<List<Tipo>>("/api/v1/device-types", JsonSerializerOptions.Web, Ct);

        Assert.True(hogar!.HogarId > 1);
        Assert.Equal(11, tipos!.Count);
        Assert.True(tipos.Single(t => t.Nombre == "Refrigeradora").Protegido);
    }

    [Fact]
    public async Task Alta_copia_el_perfil_del_tipo_y_la_lista_la_muestra_pendiente()
    {
        await using var api = await ApiAsync();
        var http = await ApiSesion.RegistrarYEntrarAsync(api, "ana@example.com");

        var creado = await CrearAsync(http, await TipoIdAsync(http, "Televisor"));
        var lista = await http.GetFromJsonAsync<List<Dispositivo>>("/api/v1/devices", JsonSerializerOptions.Web, Ct);

        Assert.Equal(new Perfil(47m, 10m, "19:00-23:00", "normal"), creado.Perfil);
        Assert.Equal(("pendiente", 1L, false, true), (creado.EstadoSensor, creado.Revision, creado.ControlRemotoHabilitado, creado.Controlable));
        Assert.Null(creado.Limite);
        Assert.Equal(creado.DispositivoId, Assert.Single(lista!).DispositivoId);
    }

    [Fact]
    public async Task Alta_con_perfil_propio_para_un_tipo_personalizado()
    {
        await using var api = await ApiAsync();
        var http = await ApiSesion.RegistrarYEntrarAsync(api, "ana@example.com");
        var personalizado = await TipoIdAsync(http, "Personalizado");

        var sinPeriodo = await http.PostAsJsonAsync("/api/v1/devices", new { nombre = "Bomba", tipoId = personalizado, habitacion = "Patio" }, Ct);
        var creado = await CrearAsync(http, personalizado, "Bomba", new { potenciaBaseW = 750m, variacionPct = 5m, periodosUso = "22:00-02:00" });

        Assert.Equal(HttpStatusCode.BadRequest, sinPeriodo.StatusCode);
        Assert.Equal(new Perfil(750m, 5m, "22:00-02:00", "normal"), creado.Perfil);
    }

    [Theory]
    [InlineData("", "Sala", null, "nombre")]
    [InlineData("TV", "", null, "habitacion")]
    [InlineData("TV", "Sala", "08:00-10:00,09:00-11:00", "perfil.periodosUso")]
    [InlineData("TV", "Sala", "19:00-23:00", "perfil.potenciaBaseW", 47.125)]
    public async Task Alta_con_datos_invalidos_devuelve_400_por_campo(string nombre, string habitacion, string? periodos, string campo, double potencia = 47)
    {
        await using var api = await ApiAsync();
        var http = await ApiSesion.RegistrarYEntrarAsync(api, "ana@example.com");
        var tipo = await TipoIdAsync(http, "Televisor");
        object? perfil = periodos is null ? null : new { potenciaBaseW = (decimal)potencia, variacionPct = 10m, periodosUso = periodos };

        var r = await http.PostAsJsonAsync("/api/v1/devices", new { nombre, tipoId = tipo, habitacion, perfil }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        var p = await r.Content.ReadFromJsonAsync<Problema>(JsonSerializerOptions.Web, Ct);
        Assert.Contains(p!.Errors!.Keys, k => string.Equals(k, campo, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Alta_con_tipo_inactivo_devuelve_400()
    {
        await using var api = await ApiAsync();
        var http = await ApiSesion.RegistrarYEntrarAsync(api, "ana@example.com");
        var tipo = await TipoIdAsync(http, "Lavadora");
        await using (var conn = new SqlConnection(api.ConnectionString))
            await conn.ExecuteAsync("UPDATE devices.TipoDispositivo SET Activo = 0 WHERE TipoId = @tipo", new { tipo });

        var r = await http.PostAsJsonAsync("/api/v1/devices", new { nombre = "Lavadora", tipoId = tipo, habitacion = "Pila" }, Ct);
        var tipos = await http.GetFromJsonAsync<List<Tipo>>("/api/v1/device-types", JsonSerializerOptions.Web, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.DoesNotContain(tipos!, t => t.TipoId == tipo);
    }

    [Fact]
    public async Task CP10_cuenta_B_no_ve_ni_modifica_ni_elimina_el_dispositivo_de_A()
    {
        await using var api = await ApiAsync();
        var a = await ApiSesion.RegistrarYEntrarAsync(api, "a@example.com");
        var b = await ApiSesion.RegistrarYEntrarAsync(api, "b@example.com");
        var deA = await CrearAsync(a, await TipoIdAsync(a, "Televisor"));
        var url = $"/api/v1/devices/{deA.DispositivoId}";

        var get = await b.GetAsync(url, Ct);
        var put = await b.PutAsJsonAsync(url, new { nombre = "Mío", tipoId = deA.TipoId, habitacion = "Sala", revision = deA.Revision }, Ct);
        var del = await b.DeleteAsync(url, Ct);
        var lista = await b.GetFromJsonAsync<List<Dispositivo>>("/api/v1/devices", JsonSerializerOptions.Web, Ct);

        Assert.Equal((HttpStatusCode.NotFound, HttpStatusCode.NotFound, HttpStatusCode.NotFound), (get.StatusCode, put.StatusCode, del.StatusCode));
        Assert.DoesNotContain("TV sala", await get.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Empty(lista!);
        var deAHoy = await a.GetFromJsonAsync<Dispositivo>(url, JsonSerializerOptions.Web, Ct);
        Assert.Equal(("TV sala", 1L), (deAHoy!.Nombre, deAHoy.Revision));
    }

    [Fact]
    public async Task Edicion_con_revision_vieja_devuelve_409_sin_sobrescribir()
    {
        await using var api = await ApiAsync();
        var http = await ApiSesion.RegistrarYEntrarAsync(api, "ana@example.com");
        var d = await CrearAsync(http, await TipoIdAsync(http, "Televisor"));
        var url = $"/api/v1/devices/{d.DispositivoId}";

        var primera = await http.PutAsJsonAsync(url, new { nombre = "TV cuarto", tipoId = d.TipoId, habitacion = "Cuarto", revision = 1 }, Ct);
        var vieja = await http.PutAsJsonAsync(url, new { nombre = "Pisada", tipoId = d.TipoId, habitacion = "Sala", revision = 1 }, Ct);

        Assert.Equal(HttpStatusCode.OK, primera.StatusCode);
        Assert.Equal(2L, (await primera.Content.ReadFromJsonAsync<Dispositivo>(JsonSerializerOptions.Web, Ct))!.Revision);
        Assert.Equal(HttpStatusCode.Conflict, vieja.StatusCode);
        Assert.Equal("TV cuarto", (await http.GetFromJsonAsync<Dispositivo>(url, JsonSerializerOptions.Web, Ct))!.Nombre);
    }

    [Fact]
    public async Task Baja_logica_devuelve_204_y_el_dispositivo_deja_de_mostrarse()
    {
        await using var api = await ApiAsync();
        var http = await ApiSesion.RegistrarYEntrarAsync(api, "ana@example.com");
        var d = await CrearAsync(http, await TipoIdAsync(http, "Televisor"));

        var del = await http.DeleteAsync($"/api/v1/devices/{d.DispositivoId}", Ct);

        Assert.Equal(HttpStatusCode.NoContent, del.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync($"/api/v1/devices/{d.DispositivoId}", Ct)).StatusCode);
        Assert.Empty((await http.GetFromJsonAsync<List<Dispositivo>>("/api/v1/devices", JsonSerializerOptions.Web, Ct))!);
    }

    [Fact]
    public async Task Administrador_no_accede_a_hogar_ni_dispositivos()
    {
        await using var api = await ApiAsync();
        var admin = await ApiSesion.EntrarComoAdminAsync(api);

        var estados = await Task.WhenAll(
            admin.GetAsync("/api/v1/household", Ct), admin.GetAsync("/api/v1/devices", Ct), admin.GetAsync("/api/v1/devices/1", Ct));

        Assert.All(estados, r => Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode));
    }
}
