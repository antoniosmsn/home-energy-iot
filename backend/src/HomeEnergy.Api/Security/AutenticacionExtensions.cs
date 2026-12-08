using System.Globalization;
using HomeEnergy.Api.Hubs;
using HomeEnergy.Modules.Identity.Models;
using HomeEnergy.Modules.Identity.Repositories;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.IdentityModel.Tokens;

namespace HomeEnergy.Api.Security;

public static class AutenticacionExtensions
{
    /// <summary>Encabezado de las actualizaciones automáticas de la PWA: no cuentan como actividad (XVI-F-2).</summary>
    public const string EncabezadoSegundoPlano = "X-Background";

    private const string ClaveDeEjemplo = "reemplazar-por-una-clave-aleatoria-de-al-menos-32-bytes";

    public static IServiceCollection AddAutenticacionJwt(this IServiceCollection services, IConfiguration configuration)
    {
        var o = configuration.GetSection(JwtOptions.Section).Get<JwtOptions>() ?? new JwtOptions();
        if (System.Text.Encoding.UTF8.GetByteCount(o.Key) < 32)
            throw new InvalidOperationException("Falta Jwt:Key (variable JWT_KEY) o tiene menos de 32 bytes. En desarrollo, defínala en .env.");
        if (o.Key == ClaveDeEjemplo)
            throw new InvalidOperationException("Jwt:Key (JWT_KEY) conserva el valor público de .env.example; genere una clave aleatoria.");
        services.Configure<JwtOptions>(configuration.GetSection(JwtOptions.Section));
        services.AddSingleton<JwtTokenService>();
        // Clave propia para la rotación del refresco, derivada de Jwt:Key para no reutilizar la de firma tal cual.
        services.PostConfigure<HomeEnergy.Modules.Identity.BusinessLogic.CuentaOptions>(c =>
            c.ClaveRefresco = System.Security.Cryptography.HMACSHA256.HashData(System.Text.Encoding.UTF8.GetBytes(o.Key), "he:rotacion-refresco"u8.ToArray()));

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(jwt =>
        {
            jwt.MapInboundClaims = false;
            jwt.TokenValidationParameters = new TokenValidationParameters
            {
                ValidIssuer = o.Issuer,
                ValidAudience = o.Audience,
                IssuerSigningKey = JwtTokenService.Clave(o),
                ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                NameClaimType = Claims.Sub,
                RoleClaimType = Claims.Rol,
                ClockSkew = TimeSpan.FromSeconds(30),
            };
            jwt.Events = new JwtBearerEvents
            {
                // El navegador no envía encabezados en el WebSocket: el hub recibe el token por la consulta, solo en su ruta.
                OnMessageReceived = ctx =>
                {
                    if (ctx.HttpContext.Request.Path.StartsWithSegments(EnergyHub.Path) &&
                        ctx.Request.Query["access_token"] is { Count: 1 } token)
                        ctx.Token = token;
                    return Task.CompletedTask;
                },
                OnTokenValidated = ValidarSesionAsync,
            };
        });

        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())
            .AddPolicy(Politicas.Hogar, p => p.RequireAuthenticatedUser().RequireRole(Roles.UsuarioHogar).RequireClaim(Claims.HogarId))
            .AddPolicy(Politicas.Admin, p => p.RequireAuthenticatedUser().RequireRole(Roles.Administrador));
        return services;
    }

    /// <summary>
    /// Cada solicitud con token revalida la sesión contra identity.Sesion: revocada, cuenta deshabilitada, vencida o con
    /// 30 min de inactividad → 401 (RNF-06). El refresco, las solicitudes en segundo plano y el hub no cuentan como actividad.
    /// </summary>
    private static async Task ValidarSesionAsync(TokenValidatedContext ctx)
    {
        var principal = ctx.Principal!;
        if (!Guid.TryParse(principal.FindFirst(Claims.Sid)?.Value, out var sesionId))
        {
            ctx.Fail("Token sin sesión.");
            return;
        }
        var req = ctx.HttpContext.Request;
        var tocar = !req.Path.StartsWithSegments("/hubs")
            && !req.Path.StartsWithSegments("/api/v1/auth/refresh")
            && req.Headers[EncabezadoSegundoPlano] != "1";
        var repo = ctx.HttpContext.RequestServices.GetRequiredService<IIdentityRepository>();
        var v = await repo.ValidarSesionAsync(sesionId, tocar, ctx.HttpContext.RequestAborted);
        // Rol y hogar vigentes en SQL deben coincidir con los del token: un token alterado o desactualizado no autoriza.
        if (!v.Valida
            || v.UsuarioId?.ToString(CultureInfo.InvariantCulture) != principal.FindFirst(Claims.Sub)?.Value
            || v.Rol != principal.FindFirst(Claims.Rol)?.Value
            || v.HogarId?.ToString(CultureInfo.InvariantCulture) != principal.FindFirst(Claims.HogarId)?.Value)
            ctx.Fail("Sesión no válida.");
    }
}
