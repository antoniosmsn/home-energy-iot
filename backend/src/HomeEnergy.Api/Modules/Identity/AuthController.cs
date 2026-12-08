using HomeEnergy.Api.Security;
using HomeEnergy.Modules.Identity.BusinessLogic;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HomeEnergy.Api.Modules.Identity;

/// <summary>Registro, inicio y cierre de sesión, refresco y recuperación de acceso (XVI-F-2; CU-01, CU-14).</summary>
[ApiController]
[Route("api/v1/auth")]
public sealed class AuthController(AccountService cuentas, JwtTokenService jwt) : ControllerBase
{
    /// <summary>Cookie httpOnly con el secreto de refresco; solo viaja a las rutas de autenticación.</summary>
    public const string CookieRefresh = "he_refresh";

    private const string RutaCookie = "/api/v1/auth";

    [HttpPost("register")]
    [AllowAnonymous]
    [ProducesResponseType<RegistroResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Register(RegistroRequest req, CancellationToken ct)
    {
        switch (await cuentas.RegistrarAsync(req.Nombre, req.Correo, req.Contrasena, ct))
        {
            case ResultadoRegistro.Ok ok:
                return Created("/api/v1/me", new RegistroResponse(ok.UsuarioId, ok.HogarId));
            case ResultadoRegistro.CorreoDuplicado:
                return Problem(statusCode: StatusCodes.Status409Conflict, title: "El correo ya está registrado.");
            case ResultadoRegistro.Invalido inv:
                foreach (var (campo, mensajes) in inv.Errores)
                    foreach (var m in mensajes)
                        ModelState.AddModelError(campo, m);
                return ValidationProblem(ModelState);
            default:
                throw new InvalidOperationException("Resultado de registro desconocido.");
        }
    }

    [HttpPost("login")]
    [AllowAnonymous]
    [ProducesResponseType<LoginResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Login(LoginRequest req, CancellationToken ct) =>
        await cuentas.IniciarSesionAsync(req.Correo, req.Contrasena, ct) switch
        {
            ResultadoLogin.Ok ok => Sesion(ok.Sesion),
            ResultadoLogin.Bloqueada => NoAutorizado("Cuenta bloqueada temporalmente.", "Hubo cinco intentos fallidos consecutivos. Intente de nuevo en 15 minutos."),
            ResultadoLogin.CuentaInactiva => NoAutorizado("Cuenta deshabilitada.", "La cuenta fue deshabilitada por la administración."),
            _ => NoAutorizado("Correo o contraseña incorrectos.", null),
        };

    /// <summary>Renueva el JWT con la cookie de refresco; la rotación admite repetir el secreto anterior durante 30 s (misma cookie nueva) y no cuenta como actividad.</summary>
    [HttpPost("refresh")]
    [AllowAnonymous]
    [ProducesResponseType<LoginResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Refresh(CancellationToken ct)
    {
        if (Request.Cookies[CookieRefresh] is not { Length: > 0 and <= 100 } refresh)
            return NoAutorizado("Sesión no vigente.", null);
        // Sin borrar la cookie: otra pestaña pudo rotar el secreto y el navegador ya guarda el vigente.
        return await cuentas.RefrescarAsync(refresh, ct) is { } sesion ? Sesion(sesion) : NoAutorizado("Sesión no vigente.", null);
    }

    [HttpPost("logout")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        await cuentas.CerrarSesionAsync(User.SesionId(), User.UsuarioId(), ct);
        BorrarCookie();
        return NoContent();
    }

    /// <summary>Respuesta genérica: no revela si el correo existe (RF-03).</summary>
    [HttpPost("recovery")]
    [AllowAnonymous]
    [ProducesResponseType<MensajeResponse>(StatusCodes.Status202Accepted)]
    public async Task<IActionResult> Recovery(RecuperacionRequest req, CancellationToken ct)
    {
        await cuentas.SolicitarRecuperacionAsync(req.Correo, ct);
        return Accepted(new MensajeResponse("Si el correo está registrado, recibirá un enlace válido por 15 minutos."));
    }

    [HttpPost("reset")]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Reset(RestablecerRequest req, CancellationToken ct) =>
        await cuentas.RestablecerAsync(req.Token, req.NuevaContrasena, ct) switch
        {
            ResultadoRestablecer.Ok => NoContent(),
            ResultadoRestablecer.ContrasenaInvalida => Problem(statusCode: StatusCodes.Status400BadRequest, title: "La contraseña debe tener entre 12 y 128 caracteres."),
            _ => Problem(statusCode: StatusCodes.Status400BadRequest, title: "El enlace de recuperación no es válido o ya venció.",
                detail: "Solicite un enlace nuevo."),
        };

    private OkObjectResult Sesion(SesionIniciada sesion)
    {
        var token = jwt.Emitir(sesion);
        Response.Cookies.Append(CookieRefresh, sesion.RefreshToken, new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.Strict,
            Path = RutaCookie,
            MaxAge = TimeSpan.FromHours(12),
            IsEssential = true,
        });
        return Ok(new LoginResponse(token.AccessToken, token.ExpiresUtc, sesion.Rol, sesion.HogarId));
    }

    private void BorrarCookie() =>
        Response.Cookies.Delete(CookieRefresh, new CookieOptions { Path = RutaCookie, Secure = true, HttpOnly = true, SameSite = SameSiteMode.Strict });

    private ObjectResult NoAutorizado(string titulo, string? detalle) =>
        Problem(statusCode: StatusCodes.Status401Unauthorized, title: titulo, detail: detalle);
}
