using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using HomeEnergy.IntegrationTests.Mqtt;
using Microsoft.Data.SqlClient;

namespace HomeEnergy.IntegrationTests.Api;

/// <summary>Administración (XVI-F-7; RF-33, RF-34; CP-17, CP-18).</summary>
public sealed class AdminApiTests(SqlServerFixture sql)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record Pagina<T>(List<T> Items, int Total, int Page, int PageSize);

    private sealed record Usuario(int UsuarioId, string Nombre, string Correo, string Rol, bool Activo);

    private sealed record Tipo(int TipoId, string Nombre, decimal PotenciaBaseW, string PeriodosUso, bool Protegido, bool Controlable, bool Activo);

    private sealed record EventoLog(long BitacoraId, DateTime InstanteUtc, string Evento, string Origen, int? UsuarioId, string? Detalle);

    private sealed record Salud(string Backend, string Sql, string Broker, string Simulador);

    private sealed record Perfil(decimal PotenciaBaseW);

    private sealed record Dispositivo(int DispositivoId, Perfil Perfil);

    private async Task<ApiFactory> ApiAsync() => new(await ApiFactory.NuevaBaseInexistenteAsync(sql), MosquittoTestBroker.FreePort());

    private static object TipoNuevo(string nombre = "Freidora de aire", decimal potencia = 1500m, bool protegido = false) =>
        new { nombre, potenciaBaseW = potencia, variacionPct = 10m, periodosUso = "18:00-18:30", limiteSugeridoKWh = (decimal?)null, fuente = (string?)null, protegido, controlable = true };

    [Fact]
    public async Task CP18_usuario_de_hogar_recibe_403_en_todas_las_rutas_administrativas()
    {
        await using var api = await ApiAsync();
        var http = await ApiSesion.RegistrarYEntrarAsync(api, "ana@example.com");

        var respuestas = await Task.WhenAll(
            http.GetAsync("/api/v1/admin/users", Ct), http.GetAsync("/api/v1/admin/device-types", Ct),
            http.GetAsync("/api/v1/admin/health", Ct), http.GetAsync("/api/v1/admin/logs", Ct),
            http.PatchAsJsonAsync("/api/v1/admin/users/1/status", new { activo = false }, Ct),
            http.PostAsJsonAsync("/api/v1/admin/device-types", TipoNuevo(), Ct));

        Assert.All(respuestas, r => Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode));
    }

    [Fact]
    public async Task Lista_de_usuarios_paginada_con_identificador_nombre_correo_y_estado()
    {
        await using var api = await ApiAsync();
        foreach (var i in Enumerable.Range(1, 3))
            await ApiSesion.RegistrarYEntrarAsync(api, $"u{i}@example.com", $"Usuario {i}");
        var admin = await ApiSesion.EntrarComoAdminAsync(api);

        var pagina = await admin.GetFromJsonAsync<Pagina<Usuario>>("/api/v1/admin/users?page=2&pageSize=2", JsonSerializerOptions.Web, Ct);
        var porDefecto = await admin.GetFromJsonAsync<Pagina<Usuario>>("/api/v1/admin/users", JsonSerializerOptions.Web, Ct);
        var invalida = await admin.GetAsync("/api/v1/admin/users?pageSize=101", Ct);

        Assert.Equal((5, 2, 2), (pagina!.Total, pagina.Page, pagina.PageSize));
        Assert.Equal(2, pagina.Items.Count);
        Assert.Equal((1, 20, 5), (porDefecto!.Page, porDefecto.PageSize, porDefecto.Items.Count));
        Assert.Equal(HttpStatusCode.BadRequest, invalida.StatusCode);
        Assert.DoesNotContain("potencia", await admin.GetStringAsync("/api/v1/admin/users", Ct), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CP18_deshabilitar_una_cuenta_con_sesion_revoca_el_acceso_y_queda_auditado()
    {
        await using var api = await ApiAsync();
        var ana = await ApiSesion.RegistrarYEntrarAsync(api, "ana@example.com");
        var admin = await ApiSesion.EntrarComoAdminAsync(api);
        var id = (await admin.GetFromJsonAsync<Pagina<Usuario>>("/api/v1/admin/users", JsonSerializerOptions.Web, Ct))!.Items.Single(u => u.Correo == "ana@example.com").UsuarioId;

        var deshabilitar = await admin.PatchAsJsonAsync($"/api/v1/admin/users/{id}/status", new { activo = false }, Ct);
        var rest = await ana.GetAsync("/api/v1/me", Ct);
        var login = await api.CreateHttpsClient().PostAsJsonAsync("/api/v1/auth/login", new { correo = "ana@example.com", contrasena = ApiSesion.Contrasena }, Ct);
        var habilitar = await admin.PatchAsJsonAsync($"/api/v1/admin/users/{id}/status", new { activo = true }, Ct);

        Assert.Equal(HttpStatusCode.NoContent, deshabilitar.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, rest.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, login.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, habilitar.StatusCode);
        await ApiSesion.EntrarAsync(api, "ana@example.com", ApiSesion.Contrasena);
        var logs = await admin.GetFromJsonAsync<Pagina<EventoLog>>("/api/v1/admin/logs?pageSize=100", JsonSerializerOptions.Web, Ct);
        Assert.Contains(logs!.Items, e => e.Evento == "USUARIO_DESHABILITADO" && e.Origen == "admin");
        Assert.DoesNotContain(logs.Items, e => e.Detalle?.Contains('@') == true);
    }

    [Fact]
    public async Task Deshabilitar_una_cuenta_administradora_o_inexistente_se_rechaza()
    {
        await using var api = await ApiAsync();
        var admin = await ApiSesion.EntrarComoAdminAsync(api);
        var adminId = (await admin.GetFromJsonAsync<Pagina<Usuario>>("/api/v1/admin/users", JsonSerializerOptions.Web, Ct))!.Items.Single(u => u.Rol == "Administrador").UsuarioId;

        var propia = await admin.PatchAsJsonAsync($"/api/v1/admin/users/{adminId}/status", new { activo = false }, Ct);
        var inexistente = await admin.PatchAsJsonAsync("/api/v1/admin/users/9999/status", new { activo = false }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, propia.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, inexistente.StatusCode);
    }

    [Fact]
    public async Task CP17_tipo_nuevo_se_ofrece_editarlo_no_cambia_perfiles_y_desactivarlo_lo_oculta()
    {
        await using var api = await ApiAsync();
        var admin = await ApiSesion.EntrarComoAdminAsync(api);
        var ana = await ApiSesion.RegistrarYEntrarAsync(api, "ana@example.com");

        var creado = await admin.PostAsJsonAsync("/api/v1/admin/device-types", TipoNuevo(), Ct);
        var tipo = await creado.Content.ReadFromJsonAsync<Tipo>(JsonSerializerOptions.Web, Ct);
        var alta = await ana.PostAsJsonAsync("/api/v1/devices", new { nombre = "Freidora", tipoId = tipo!.TipoId, habitacion = "Cocina" }, Ct);
        var disp = await alta.Content.ReadFromJsonAsync<Dispositivo>(JsonSerializerOptions.Web, Ct);
        var editado = await admin.PutAsJsonAsync($"/api/v1/admin/device-types/{tipo.TipoId}", TipoNuevo(potencia: 1700m), Ct);
        var desactivado = await admin.PatchAsJsonAsync($"/api/v1/admin/device-types/{tipo.TipoId}/status", new { activo = false }, Ct);

        Assert.Equal(HttpStatusCode.Created, creado.StatusCode);
        Assert.Equal(HttpStatusCode.Created, alta.StatusCode);
        Assert.Equal(1700m, (await editado.Content.ReadFromJsonAsync<Tipo>(JsonSerializerOptions.Web, Ct))!.PotenciaBaseW);
        Assert.Equal(HttpStatusCode.NoContent, desactivado.StatusCode);
        Assert.Equal(1500m, (await ana.GetFromJsonAsync<Dispositivo>($"/api/v1/devices/{disp!.DispositivoId}", JsonSerializerOptions.Web, Ct))!.Perfil.PotenciaBaseW);
        Assert.DoesNotContain("Freidora de aire", await ana.GetStringAsync("/api/v1/device-types", Ct), StringComparison.Ordinal);
        var todos = await admin.GetFromJsonAsync<List<Tipo>>("/api/v1/admin/device-types", JsonSerializerOptions.Web, Ct);
        Assert.False(todos!.Single(t => t.TipoId == tipo.TipoId).Activo);
    }

    [Fact]
    public async Task CP17_desproteger_un_tipo_protegido_devuelve_400_y_nombre_duplicado_409()
    {
        await using var api = await ApiAsync();
        var admin = await ApiSesion.EntrarComoAdminAsync(api);
        var refri = (await admin.GetFromJsonAsync<List<Tipo>>("/api/v1/admin/device-types", JsonSerializerOptions.Web, Ct))!.Single(t => t.Nombre == "Refrigeradora");

        var desproteger = await admin.PutAsJsonAsync($"/api/v1/admin/device-types/{refri.TipoId}",
            new { nombre = "Refrigeradora", potenciaBaseW = 34m, variacionPct = 10m, periodosUso = "00:00-24:00", limiteSugeridoKWh = 0.82m, fuente = "x", protegido = false, controlable = false }, Ct);
        var duplicado = await admin.PostAsJsonAsync("/api/v1/admin/device-types", TipoNuevo(nombre: "televisor"), Ct);
        var periodos = await admin.PostAsJsonAsync("/api/v1/admin/device-types",
            new { nombre = "Malo", potenciaBaseW = 1m, variacionPct = 10m, periodosUso = "08:00-10:00,09:00-11:00", protegido = false, controlable = true }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, desproteger.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, duplicado.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, periodos.StatusCode);
    }

    [Fact]
    public async Task Pagina_muy_alta_devuelve_una_pagina_vacia_y_no_un_error()
    {
        await using var api = await ApiAsync();
        var admin = await ApiSesion.EntrarComoAdminAsync(api);

        var usuarios = await admin.GetAsync("/api/v1/admin/users?page=21474838&pageSize=100", Ct);
        var logs = await admin.GetAsync("/api/v1/admin/logs?page=21474838&pageSize=100", Ct);

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK), (usuarios.StatusCode, logs.StatusCode));
        Assert.Empty((await usuarios.Content.ReadFromJsonAsync<Pagina<Usuario>>(JsonSerializerOptions.Web, Ct))!.Items);
    }

    [Fact]
    public async Task Tipo_con_nombre_de_solo_espacios_devuelve_400()
    {
        await using var api = await ApiAsync();
        var admin = await ApiSesion.EntrarComoAdminAsync(api);

        var r = await admin.PostAsJsonAsync("/api/v1/admin/device-types", TipoNuevo(nombre: "   "), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Salud_administrativa_informa_backend_sql_broker_y_simulador()
    {
        await using var api = await ApiAsync();
        var admin = await ApiSesion.EntrarComoAdminAsync(api);

        var salud = await admin.GetFromJsonAsync<Salud>("/api/v1/admin/health", JsonSerializerOptions.Web, Ct);

        Assert.Equal(new Salud("ok", "ok", "desconectado", "desconocido"), salud);
    }
}
