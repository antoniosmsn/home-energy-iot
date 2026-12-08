using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Dapper;
using HomeEnergy.IntegrationTests.Mqtt;
using Microsoft.Data.SqlClient;

namespace HomeEnergy.IntegrationTests.Api;

/// <summary>Identidad y sesiones por la API (XVI-F-2; RF-01 a RF-03, RF-29, RF-30; RNF-06; CP-01).</summary>
public sealed partial class AuthApiTests(SqlServerFixture sql)
{
    private const string Contrasena = "Contrasena.Segura.1";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record Registro(int UsuarioId, int HogarId);

    private sealed record Login(string AccessToken, DateTime ExpiresUtc, string Rol, int? HogarId);

    private sealed record Me(int UsuarioId, string Nombre, string Correo, string Rol, int? HogarId);

    private sealed record Problema(int Status, string Title, string? TraceId, Dictionary<string, string[]>? Errors);

    private async Task<ApiFactory> ApiAsync() =>
        new(await ApiFactory.NuevaBaseInexistenteAsync(sql), MosquittoTestBroker.FreePort());

    private static Task<HttpResponseMessage> RegistrarAsync(HttpClient http, string correo, string contrasena = Contrasena, bool acepta = true, string nombre = "Ana") =>
        http.PostAsJsonAsync("/api/v1/auth/register", new { nombre, correo, contrasena, aceptaPrivacidad = acepta }, Ct);

    private static Task<HttpResponseMessage> LoginAsync(HttpClient http, string correo, string contrasena = Contrasena) =>
        http.PostAsJsonAsync("/api/v1/auth/login", new { correo, contrasena }, Ct);

    private static async Task<Login> LoginOkAsync(HttpClient http, string correo, string contrasena = Contrasena)
    {
        var r = await LoginAsync(http, correo, contrasena);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<Login>(JsonSerializerOptions.Web, Ct))!;
    }

    private static HttpRequestMessage Con(HttpMethod metodo, string url, string token, object? cuerpo = null, bool background = false)
    {
        var req = new HttpRequestMessage(metodo, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (background)
            req.Headers.Add("X-Background", "1");
        if (cuerpo is not null)
            req.Content = JsonContent.Create(cuerpo);
        return req;
    }

    [Fact]
    public async Task CP01_registro_devuelve_201_con_usuario_y_hogar_y_permite_iniciar_sesion()
    {
        await using var api = await ApiAsync();
        var http = api.CreateHttpsClient();

        var r = await RegistrarAsync(http, "ana@example.com");

        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var reg = await r.Content.ReadFromJsonAsync<Registro>(JsonSerializerOptions.Web, Ct);
        var login = await LoginOkAsync(http, "ANA@example.com");
        Assert.Equal(("UsuarioHogar", (int?)reg!.HogarId), (login.Rol, login.HogarId));
        Assert.InRange((login.ExpiresUtc - DateTime.UtcNow).TotalMinutes, 14, 15.1);
    }

    [Fact]
    public async Task Registro_sin_aceptar_el_aviso_o_con_datos_invalidos_devuelve_400_con_errores_por_campo()
    {
        await using var api = await ApiAsync();
        var http = api.CreateHttpsClient();

        var sinAviso = await RegistrarAsync(http, "ana@example.com", acepta: false);
        var corta = await RegistrarAsync(http, "ana@example.com", contrasena: "corta");
        var correo = await RegistrarAsync(http, "no-es-correo");

        foreach (var (resp, campo) in new[] { (sinAviso, "aceptaPrivacidad"), (corta, "contrasena"), (correo, "correo") })
        {
            Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
            var p = await resp.Content.ReadFromJsonAsync<Problema>(JsonSerializerOptions.Web, Ct);
            Assert.Contains(p!.Errors!.Keys, k => string.Equals(k, campo, StringComparison.OrdinalIgnoreCase));
            Assert.NotNull(p.TraceId);
        }
        await using var conn = new SqlConnection(api.ConnectionString);
        Assert.Equal(0, await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM [identity].Usuario WHERE Correo = 'ana@example.com'"));
    }

    [Fact]
    public async Task Registro_con_correo_existente_en_otra_capitalizacion_devuelve_409()
    {
        await using var api = await ApiAsync();
        var http = api.CreateHttpsClient();
        await RegistrarAsync(http, "ana@example.com");

        var r = await RegistrarAsync(http, "Ana@Example.COM");

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
    }

    [Fact]
    public async Task Me_sin_token_devuelve_401_y_con_token_devuelve_la_identidad()
    {
        await using var api = await ApiAsync();
        var http = api.CreateHttpsClient();
        await RegistrarAsync(http, "ana@example.com");
        var login = await LoginOkAsync(http, "ana@example.com");

        var sin = await http.GetAsync("/api/v1/me", Ct);
        var con = await http.SendAsync(Con(HttpMethod.Get, "/api/v1/me", login.AccessToken), Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, sin.StatusCode);
        var me = await con.Content.ReadFromJsonAsync<Me>(JsonSerializerOptions.Web, Ct);
        Assert.Equal(("Ana", "ana@example.com", "UsuarioHogar", login.HogarId), (me!.Nombre, me.Correo, me.Rol, me.HogarId));
    }

    [Fact]
    public async Task Logout_revoca_la_sesion_y_el_mismo_token_recibe_401()
    {
        await using var api = await ApiAsync();
        var http = api.CreateHttpsClient();
        await RegistrarAsync(http, "ana@example.com");
        var login = await LoginOkAsync(http, "ana@example.com");

        var logout = await http.SendAsync(Con(HttpMethod.Post, "/api/v1/auth/logout", login.AccessToken), Ct);
        var me = await http.SendAsync(Con(HttpMethod.Get, "/api/v1/me", login.AccessToken), Ct);
        var refresh = await http.PostAsync("/api/v1/auth/refresh", null, Ct);

        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, refresh.StatusCode);
    }

    [Fact]
    public async Task Login_fija_cookie_de_refresco_httponly_y_el_secreto_rotado_vence_pasados_30_s()
    {
        await using var api = await ApiAsync();
        var http = api.CreateHttpsClient();
        await RegistrarAsync(http, "ana@example.com");

        var login = await LoginAsync(http, "ana@example.com");
        var cookie = Assert.Single(login.Headers.GetValues("Set-Cookie"));
        var refresh1 = await http.PostAsync("/api/v1/auth/refresh", null, Ct);
        var nuevo = await refresh1.Content.ReadFromJsonAsync<Login>(JsonSerializerOptions.Web, Ct);
        await VencerMargenDeRotacionAsync(api);
        var viejo = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/refresh");
        viejo.Headers.Add("Cookie", cookie.Split(';')[0]);
        var reuso = await api.CreateClient(new() { BaseAddress = new Uri("https://localhost"), HandleCookies = false }).SendAsync(viejo, Ct);

        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(HttpStatusCode.OK, refresh1.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await http.SendAsync(Con(HttpMethod.Get, "/api/v1/me", nuevo!.AccessToken), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, reuso.StatusCode);
    }

    [Fact]
    public async Task Quinto_fallo_bloquea_la_cuenta_15_minutos_aun_con_la_contrasena_correcta()
    {
        await using var api = await ApiAsync();
        var http = api.CreateHttpsClient();
        await RegistrarAsync(http, "ana@example.com");

        var fallos = new List<HttpStatusCode>();
        for (var i = 0; i < 5; i++)
            fallos.Add((await LoginAsync(http, "ana@example.com", "incorrecta-larga")).StatusCode);
        var correcta = await LoginAsync(http, "ana@example.com");

        Assert.All(fallos, s => Assert.Equal(HttpStatusCode.Unauthorized, s));
        Assert.Equal(HttpStatusCode.Unauthorized, correcta.StatusCode);
        var p = await correcta.Content.ReadFromJsonAsync<Problema>(JsonSerializerOptions.Web, Ct);
        Assert.Contains("bloqueada", p!.Title, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Cinco_fallos_concurrentes_bloquean_la_cuenta()
    {
        await using var api = await ApiAsync();
        var http = api.CreateHttpsClient();
        await RegistrarAsync(http, "ana@example.com");

        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => LoginAsync(api.CreateHttpsClient(), "ana@example.com", "incorrecta-larga")));
        var correcta = await LoginAsync(http, "ana@example.com");

        Assert.Equal(HttpStatusCode.Unauthorized, correcta.StatusCode);
    }

    [Fact]
    public async Task Inactividad_de_30_minutos_invalida_el_token_y_X_Background_no_cuenta_como_actividad()
    {
        await using var api = await ApiAsync();
        var http = api.CreateHttpsClient();
        await RegistrarAsync(http, "ana@example.com");
        var login = await LoginOkAsync(http, "ana@example.com");
        await using var conn = new SqlConnection(api.ConnectionString);
        await conn.ExecuteAsync("UPDATE [identity].Sesion SET UltimaActividadUtc = DATEADD(minute, -20, SYSUTCDATETIME())");
        var antes = await conn.ExecuteScalarAsync<DateTime>("SELECT UltimaActividadUtc FROM [identity].Sesion");

        var fondo = await http.SendAsync(Con(HttpMethod.Get, "/api/v1/me", login.AccessToken, background: true), Ct);
        var despues = await conn.ExecuteScalarAsync<DateTime>("SELECT UltimaActividadUtc FROM [identity].Sesion");
        await conn.ExecuteAsync("UPDATE [identity].Sesion SET UltimaActividadUtc = DATEADD(minute, -31, SYSUTCDATETIME())");
        var inactivo = await http.SendAsync(Con(HttpMethod.Get, "/api/v1/me", login.AccessToken), Ct);

        Assert.Equal(HttpStatusCode.OK, fondo.StatusCode);
        Assert.Equal(antes, despues);
        Assert.Equal(HttpStatusCode.Unauthorized, inactivo.StatusCode);
    }

    [Fact]
    public async Task Recuperacion_responde_igual_para_correo_existente_o_no_y_el_token_es_de_un_solo_uso()
    {
        await using var api = await ApiAsync();
        var http = api.CreateHttpsClient();
        await RegistrarAsync(http, "ana@example.com");
        var sesion = await LoginOkAsync(http, "ana@example.com");

        var existe = await http.PostAsJsonAsync("/api/v1/auth/recovery", new { correo = "ana@example.com" }, Ct);
        var noExiste = await http.PostAsJsonAsync("/api/v1/auth/recovery", new { correo = "nadie@example.com" }, Ct);
        var token = TokenDelBuzon(api.Mailbox);
        var reset = await http.PostAsJsonAsync("/api/v1/auth/reset", new { token, nuevaContrasena = "Nueva.Contrasena.22" }, Ct);
        var reuso = await http.PostAsJsonAsync("/api/v1/auth/reset", new { token, nuevaContrasena = "Otra.Contrasena.333" }, Ct);

        Assert.Equal((HttpStatusCode.Accepted, HttpStatusCode.Accepted), (existe.StatusCode, noExiste.StatusCode));
        Assert.Equal(await existe.Content.ReadAsStringAsync(Ct), await noExiste.Content.ReadAsStringAsync(Ct));
        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, reuso.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.SendAsync(Con(HttpMethod.Get, "/api/v1/me", sesion.AccessToken), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(http, "ana@example.com")).StatusCode);
        await LoginOkAsync(http, "ana@example.com", "Nueva.Contrasena.22");
        await using var conn = new SqlConnection(api.ConnectionString);
        Assert.Equal(0, await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM audit.Bitacora WHERE Detalle LIKE CONCAT('%', @token, '%')", new { token }));
    }

    [Fact]
    public async Task Token_de_recuperacion_vencido_se_rechaza()
    {
        await using var api = await ApiAsync();
        var http = api.CreateHttpsClient();
        await RegistrarAsync(http, "ana@example.com");
        await http.PostAsJsonAsync("/api/v1/auth/recovery", new { correo = "ana@example.com" }, Ct);
        await using var conn = new SqlConnection(api.ConnectionString);
        await conn.ExecuteAsync("UPDATE [identity].TokenRecuperacion SET ExpiraUtc = DATEADD(second, -1, SYSUTCDATETIME())");

        var reset = await http.PostAsJsonAsync("/api/v1/auth/reset", new { token = TokenDelBuzon(api.Mailbox), nuevaContrasena = "Nueva.Contrasena.22" }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, reset.StatusCode);
    }

    [Fact]
    public async Task Eliminar_cuenta_exige_la_contrasena_y_borra_todo()
    {
        await using var api = await ApiAsync();
        var http = api.CreateHttpsClient();
        await RegistrarAsync(http, "ana@example.com");
        var login = await LoginOkAsync(http, "ana@example.com");

        var incorrecta = await http.SendAsync(Con(HttpMethod.Delete, "/api/v1/me", login.AccessToken, new { contrasena = "incorrecta-larga" }), Ct);
        var correcta = await http.SendAsync(Con(HttpMethod.Delete, "/api/v1/me", login.AccessToken, new { contrasena = Contrasena }), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, incorrecta.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, correcta.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.SendAsync(Con(HttpMethod.Get, "/api/v1/me", login.AccessToken), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(http, "ana@example.com")).StatusCode);
    }

    [Fact]
    public async Task Administrador_configurado_inicia_sesion_sin_hogar_y_la_cuenta_demo_tiene_la_contrasena_configurada()
    {
        await using var api = await ApiAsync();
        var http = api.CreateHttpsClient();

        var admin = await LoginOkAsync(http, ApiFactory.AdminCorreo, ApiFactory.AdminContrasena);
        var demo = await LoginOkAsync(http, "demo@local.test", ApiFactory.DemoContrasena);

        Assert.Equal(("Administrador", (int?)null), (admin.Rol, admin.HogarId));
        Assert.Equal(("UsuarioHogar", (int?)1), (demo.Rol, demo.HogarId));
    }

    [Fact]
    public async Task Token_con_rol_o_hogar_distintos_a_los_de_la_sesion_se_rechaza_con_401()
    {
        await using var api = await ApiAsync();
        var http = api.CreateHttpsClient();
        await RegistrarAsync(http, "ana@example.com");
        var login = await LoginOkAsync(http, "ana@example.com");
        var claims = new Microsoft.IdentityModel.JsonWebTokens.JsonWebTokenHandler().ReadJsonWebToken(login.AccessToken);
        var falso = new Microsoft.IdentityModel.JsonWebTokens.JsonWebTokenHandler().CreateToken(new Microsoft.IdentityModel.Tokens.SecurityTokenDescriptor
        {
            Claims = new Dictionary<string, object> { ["sub"] = claims.GetClaim("sub").Value, ["sid"] = claims.GetClaim("sid").Value, ["rol"] = "Administrador" },
            Issuer = claims.Issuer,
            Audience = claims.Audiences.Single(),
            Expires = DateTime.UtcNow.AddMinutes(5),
            SigningCredentials = new Microsoft.IdentityModel.Tokens.SigningCredentials(
                new Microsoft.IdentityModel.Tokens.SymmetricSecurityKey(System.Text.Encoding.UTF8.GetBytes(ApiFactory.JwtKey)), "HS256"),
        });

        var r = await http.SendAsync(Con(HttpMethod.Get, "/api/v1/me", falso), Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
    }

    /// <summary>Simula que pasaron más de 30 s desde la última rotación de las sesiones de la base.</summary>
    private static async Task VencerMargenDeRotacionAsync(ApiFactory api)
    {
        await using var c = new SqlConnection(api.ConnectionString);
        await c.ExecuteAsync("UPDATE [identity].Sesion SET RotadaUtc = DATEADD(second, -31, RotadaUtc) WHERE RotadaUtc IS NOT NULL");
    }

    private static async Task<HttpResponseMessage> RefrescarConAsync(ApiFactory api, string cookie)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/refresh");
        req.Headers.Add("Cookie", cookie);
        return await api.CreateClient(new() { BaseAddress = new Uri("https://localhost"), HandleCookies = false }).SendAsync(req, Ct);
    }

    private static string CookieDe(HttpResponseMessage r) => Assert.Single(r.Headers.GetValues("Set-Cookie")).Split(';')[0];

    [Fact]
    public async Task Refresh_repetido_con_el_secreto_anterior_dentro_de_30_s_devuelve_la_misma_cookie_nueva()
    {
        // Una recarga a mitad de la renovación: el servidor rotó, pero el navegador no recibió la cookie nueva y repite
        // con la anterior. Recibe la misma cookie nueva, así que dos respuestas cruzadas no dejan una cookie inválida.
        await using var api = await ApiAsync();
        var http = api.CreateHttpsClient();
        await RegistrarAsync(http, "ana@example.com");
        var c0 = CookieDe(await LoginAsync(http, "ana@example.com"));

        var primera = await RefrescarConAsync(api, c0);
        var repetida = await RefrescarConAsync(api, c0);

        Assert.Equal(HttpStatusCode.OK, primera.StatusCode);
        Assert.Equal(HttpStatusCode.OK, repetida.StatusCode);
        var c1 = CookieDe(primera);
        Assert.Equal(c1, CookieDe(repetida));
        Assert.NotEqual(c0, c1);
        var siguiente = await RefrescarConAsync(api, c1);
        Assert.Equal(HttpStatusCode.OK, siguiente.StatusCode);
        // Tras otra rotación, c0 ya no es el anterior: no vuelve a servir aunque no hayan pasado 30 s.
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefrescarConAsync(api, c0)).StatusCode);
    }

    [Fact]
    public async Task Refresh_perdedor_con_un_secreto_ya_rotado_no_borra_la_cookie_vigente()
    {
        await using var api = await ApiAsync();
        var http = api.CreateHttpsClient();
        await RegistrarAsync(http, "ana@example.com");
        var cookie = Assert.Single((await LoginAsync(http, "ana@example.com")).Headers.GetValues("Set-Cookie")).Split(';')[0];
        await http.PostAsync("/api/v1/auth/refresh", null, Ct);
        await VencerMargenDeRotacionAsync(api);
        var viejo = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/refresh");
        viejo.Headers.Add("Cookie", cookie);

        var perdedor = await api.CreateClient(new() { BaseAddress = new Uri("https://localhost"), HandleCookies = false }).SendAsync(viejo, Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, perdedor.StatusCode);
        Assert.False(perdedor.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task El_backend_no_arranca_con_la_clave_JWT_de_ejemplo()
    {
        await using var api = new ApiFactory(await ApiFactory.NuevaBaseInexistenteAsync(sql), MosquittoTestBroker.FreePort(),
            new Dictionary<string, string?> { ["Jwt:Key"] = "reemplazar-por-una-clave-aleatoria-de-al-menos-32-bytes" });

        var ex = Assert.ThrowsAny<Exception>(() => api.CreateClient());

        Assert.Contains("Jwt:Key", ex.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Fuera_de_Development_el_buzon_y_la_url_de_la_PWA_son_obligatorios()
    {
        await using var api = new ApiFactory(await ApiFactory.NuevaBaseInexistenteAsync(sql), MosquittoTestBroker.FreePort(),
            new Dictionary<string, string?> { ["Mail:MailboxPath"] = "" }, environment: "Production");

        var ex = Assert.ThrowsAny<Exception>(() => api.CreateClient());

        Assert.Contains("Mail:MailboxPath", ex.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Eliminar_cuenta_bloqueada_no_verifica_la_contrasena_ni_borra()
    {
        await using var api = await ApiAsync();
        var http = api.CreateHttpsClient();
        await RegistrarAsync(http, "ana@example.com");
        var login = await LoginOkAsync(http, "ana@example.com");
        for (var i = 0; i < 5; i++)
            await http.SendAsync(Con(HttpMethod.Delete, "/api/v1/me", login.AccessToken, new { contrasena = "incorrecta-larga" }), Ct);

        var conLaCorrecta = await http.SendAsync(Con(HttpMethod.Delete, "/api/v1/me", login.AccessToken, new { contrasena = Contrasena }), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, conLaCorrecta.StatusCode);
        Assert.Contains("bloqueada", await conLaCorrecta.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await http.SendAsync(Con(HttpMethod.Get, "/api/v1/me", login.AccessToken), Ct)).StatusCode);
    }

    [Fact]
    public async Task Fuera_de_Development_no_arranca_con_la_contrasena_de_administrador_de_ejemplo()
    {
        await using var api = new ApiFactory(await ApiFactory.NuevaBaseInexistenteAsync(sql), MosquittoTestBroker.FreePort(),
            new Dictionary<string, string?>
            {
                ["Mail:MailboxPath"] = Path.GetTempPath(),
                ["Cuenta:PwaUrl"] = "https://hogar.example",
                ["Admin:Contrasena"] = "Cambiar.Admin.2026",
            }, environment: "Production");

        var ex = Assert.ThrowsAny<Exception>(() => api.CreateClient());

        Assert.Contains("Admin:Contrasena", ex.ToString(), StringComparison.Ordinal);
    }

    private static string TokenDelBuzon(string buzon)
    {
        var archivo = Assert.Single(Directory.GetFiles(buzon));
        return TokenEnEnlace().Match(File.ReadAllText(archivo)).Groups[1].Value;
    }

    [GeneratedRegex(@"/reset\?token=([A-Za-z0-9_\-]+)")]
    private static partial Regex TokenEnEnlace();
}
