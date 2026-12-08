using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace HomeEnergy.IntegrationTests.Api;

/// <summary>Cliente HTTP con una sesión iniciada (token Bearer en cada solicitud).</summary>
public static class ApiSesion
{
    public const string Contrasena = "Contrasena.Segura.1";

    private sealed record Login(string AccessToken, string Rol, int? HogarId);

    public static async Task<HttpClient> RegistrarYEntrarAsync(ApiFactory api, string correo, string nombre = "Ana")
    {
        var http = api.CreateHttpsClient();
        var r = await http.PostAsJsonAsync("/api/v1/auth/register", new { nombre, correo, contrasena = Contrasena, aceptaPrivacidad = true });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return await EntrarAsync(api, correo, Contrasena);
    }

    public static async Task<HttpClient> EntrarAsync(ApiFactory api, string correo, string contrasena)
    {
        var http = api.CreateHttpsClient();
        var r = await http.PostAsJsonAsync("/api/v1/auth/login", new { correo, contrasena });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var login = await r.Content.ReadFromJsonAsync<Login>(JsonSerializerOptions.Web);
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login!.AccessToken);
        return http;
    }

    public static Task<HttpClient> EntrarComoAdminAsync(ApiFactory api) => EntrarAsync(api, ApiFactory.AdminCorreo, ApiFactory.AdminContrasena);
}
