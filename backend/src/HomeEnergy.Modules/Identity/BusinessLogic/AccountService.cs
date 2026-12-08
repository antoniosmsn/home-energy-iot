using HomeEnergy.Modules.Audit.Repositories;
using HomeEnergy.Modules.Identity.Models;
using HomeEnergy.Modules.Identity.Repositories;
using HomeEnergy.Modules.Identity.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HomeEnergy.Modules.Identity.BusinessLogic;

/// <summary>
/// Casos de uso de la cuenta (CU-01, CU-14, CU-17; RF-01 a RF-03, RF-29, RF-30). El bloqueo, la rotación del refresco
/// y el token de un solo uso se resuelven en SPs; este servicio orquesta y registra la bitácora (RNF-13).
/// </summary>
public sealed class AccountService(
    UserManager<UsuarioIdentity> users,
    IIdentityRepository repo,
    IBitacoraRepository bitacora,
    IEmailSender email,
    IConexionesTiempoReal conexiones,
    IOptions<CuentaOptions> options,
    TimeProvider time,
    ILogger<AccountService> logger)
{
    private const string Origen = "api";

    // Hash de referencia para verificar contraseñas de correos inexistentes con el mismo costo (RNF-06).
    private static readonly Lazy<string> HashFicticio = new(() => new Argon2idPasswordHasher().HashPassword(new UsuarioIdentity(), Guid.NewGuid().ToString()));

    public async Task<ResultadoRegistro> RegistrarAsync(string nombre, string correo, string contrasena, CancellationToken ct)
    {
        var usuario = new UsuarioIdentity
        {
            Nombre = nombre.Trim(),
            Correo = correo.Trim(),
            Rol = Roles.UsuarioHogar,
            AvisoAceptadoUtc = time.GetUtcNow().UtcDateTime,
        };
        var r = await users.CreateAsync(usuario, contrasena);
        if (r.Succeeded)
            return new ResultadoRegistro.Ok(usuario.UsuarioId, usuario.HogarId!.Value);
        if (r.Errors.Any(e => e.Code is "DuplicateEmail" or "DuplicateUserName"))
            return new ResultadoRegistro.CorreoDuplicado();

        var errores = r.Errors
            .GroupBy(e => e.Code.StartsWith("Password", StringComparison.Ordinal) ? "contrasena" : "correo")
            .ToDictionary(g => g.Key, g => g.Select(e => e.Code.StartsWith("Password", StringComparison.Ordinal)
                ? $"La contraseña debe tener entre {PoliticaContrasena.Minimo} y {PoliticaContrasena.Maximo} caracteres."
                : "El correo no es válido.").Distinct().ToArray());
        return new ResultadoRegistro.Invalido(errores);
    }

    public async Task<ResultadoLogin> IniciarSesionAsync(string correo, string contrasena, CancellationToken ct)
    {
        var u = await users.FindByEmailAsync(correo);
        if (u is null)
        {
            users.PasswordHasher.VerifyHashedPassword(new UsuarioIdentity(), HashFicticio.Value, contrasena);
            await bitacora.RegistrarAsync(null, "LOGIN_FALLIDO", Origen, "Cuenta inexistente", ct);
            return new ResultadoLogin.CredencialesInvalidas();
        }
        if (u.Bloqueado)
        {
            await bitacora.RegistrarAsync(u.UsuarioId, "LOGIN_RECHAZADO", Origen, "Cuenta bloqueada", ct);
            return new ResultadoLogin.Bloqueada();
        }
        if (!await users.CheckPasswordAsync(u, contrasena))
        {
            var fallo = await repo.RegistrarFalloAsync(u.UsuarioId, ct);
            await bitacora.RegistrarAsync(u.UsuarioId, "LOGIN_FALLIDO", Origen, null, ct);
            return fallo.BloqueoHastaUtc is null ? new ResultadoLogin.CredencialesInvalidas() : new ResultadoLogin.Bloqueada();
        }
        if (!u.Activo)
        {
            await bitacora.RegistrarAsync(u.UsuarioId, "LOGIN_RECHAZADO", Origen, "Cuenta deshabilitada", ct);
            return new ResultadoLogin.CuentaInactiva();
        }
        if (await repo.RegistrarExitoAsync(u.UsuarioId, ct))
            return new ResultadoLogin.Bloqueada();

        var (refresh, hash) = Secretos.Nuevo();
        var sesionId = Guid.NewGuid();
        // Si un restablecimiento o una deshabilitación ocurrió después de verificar, la sesión no se crea.
        if (!await repo.CrearSesionVerificadaAsync(sesionId, u.UsuarioId, hash, u.HashContrasena, ct))
            return new ResultadoLogin.CredencialesInvalidas();
        await bitacora.RegistrarAsync(u.UsuarioId, "LOGIN_EXITOSO", Origen, null, ct);
        return new ResultadoLogin.Ok(new SesionIniciada(sesionId, u.UsuarioId, u.Rol, u.HogarId, refresh));
    }

    /// <summary>
    /// Rota el secreto de refresco; <c>null</c> si la sesión no está vigente. No cuenta como actividad. El secreto nuevo
    /// se deriva del actual: un reintento con el anterior dentro de 30 s recibe el mismo (migración 0029).
    /// </summary>
    public async Task<SesionIniciada?> RefrescarAsync(string refreshToken, CancellationToken ct)
    {
        var (nuevo, hash) = Secretos.Derivar(refreshToken, options.Value.ClaveRefresco);
        var s = await repo.RefrescarSesionAsync(Secretos.Hash(refreshToken), hash, ct);
        return s is null ? null : new SesionIniciada(s.SesionId, s.UsuarioId, s.Rol, s.HogarId, nuevo);
    }

    public async Task CerrarSesionAsync(Guid sesionId, int usuarioId, CancellationToken ct)
    {
        await repo.RevocarSesionAsync(sesionId, ct);
        conexiones.CerrarSesiones([sesionId]);
        await bitacora.RegistrarAsync(usuarioId, "SESION_CERRADA", Origen, null, ct);
    }

    /// <summary>Envía el enlace de recuperación si la cuenta existe y está activa; el resultado no lo revela (RF-03).</summary>
    public async Task SolicitarRecuperacionAsync(string correo, CancellationToken ct)
    {
        var u = await users.FindByEmailAsync(correo);
        if (u is null || !u.Activo)
            return;
        var (token, hash) = Secretos.Nuevo();
        await repo.CrearTokenRecuperacionAsync(u.UsuarioId, hash, ct);
        var enlace = $"{options.Value.PwaUrl.TrimEnd('/')}/reset?token={token}";
        try
        {
            await email.EnviarAsync(u.Correo, "Recuperación de acceso",
                $"Para restablecer su contraseña abra este enlace en los próximos 15 minutos:\n\n{enlace}\n\nSi no lo solicitó, ignore este mensaje.", ct);
        }
        catch (IOException ex)
        {
            logger.LogError(ex, "No se pudo entregar el correo de recuperación del usuario {UsuarioId}", u.UsuarioId);
        }
    }

    public async Task<ResultadoRestablecer> RestablecerAsync(string token, string nuevaContrasena, CancellationToken ct)
    {
        if (!PoliticaContrasena.Cumple(nuevaContrasena))
            return ResultadoRestablecer.ContrasenaInvalida;
        var hash = users.PasswordHasher.HashPassword(new UsuarioIdentity(), nuevaContrasena);
        return await repo.ConsumirTokenRecuperacionAsync(Secretos.Hash(token), hash, ct) switch
        {
            "OK" => ResultadoRestablecer.Ok,
            "VENCIDO" => ResultadoRestablecer.Vencido,
            "USADO" => ResultadoRestablecer.Usado,
            _ => ResultadoRestablecer.Invalido,
        };
    }

    public async Task<PerfilUsuario?> ObtenerPerfilAsync(int usuarioId, CancellationToken ct)
    {
        var u = await repo.ObtenerPorIdAsync(usuarioId, ct);
        return u is null ? null : new PerfilUsuario(u.UsuarioId, u.Nombre, u.Correo, u.Rol, u.HogarId);
    }

    /// <summary>Elimina la cuenta de hogar y todos sus datos tras confirmar la contraseña (RF-29, CU-17).</summary>
    public async Task<ResultadoEliminacion> EliminarCuentaAsync(int usuarioId, string contrasena, CancellationToken ct)
    {
        var u = await repo.ObtenerPorIdAsync(usuarioId, ct);
        if (u is null || u.Rol != Roles.UsuarioHogar)
            return new ResultadoEliminacion.NoPermitida();
        // Con la cuenta bloqueada no se verifica la contraseña: si no, este endpoint permitiría probar contraseñas sin límite.
        if (u.Bloqueado)
            return new ResultadoEliminacion.Bloqueada();
        if (!await users.CheckPasswordAsync(u, contrasena))
        {
            await repo.RegistrarFalloAsync(u.UsuarioId, ct);
            await bitacora.RegistrarAsync(u.UsuarioId, "ELIMINACION_RECHAZADA", Origen, "Contraseña incorrecta", ct);
            return new ResultadoEliminacion.ContrasenaIncorrecta();
        }
        var dispositivos = await repo.EliminarCuentaAsync(usuarioId, ct);
        conexiones.CerrarUsuario(usuarioId);
        return new ResultadoEliminacion.Eliminada(dispositivos);
    }

    /// <summary>Crea la cuenta administradora configurada si no existe (RF-34: el rol se crea por configuración).</summary>
    public Task<int> AsegurarAdministradorAsync(string nombre, string correo, string contrasena, CancellationToken ct)
    {
        if (!PoliticaContrasena.Cumple(contrasena))
            throw new InvalidOperationException($"La contraseña del administrador debe tener entre {PoliticaContrasena.Minimo} y {PoliticaContrasena.Maximo} caracteres.");
        return repo.AsegurarAdminAsync(nombre, correo.Trim(), users.PasswordHasher.HashPassword(new UsuarioIdentity(), contrasena), ct);
    }

    /// <summary>Solo desarrollo: asigna la contraseña configurada a la cuenta demo de la semilla.</summary>
    public async Task EstablecerContrasenaDemoAsync(string correo, string contrasena, CancellationToken ct)
    {
        var u = await repo.ObtenerPorCorreoAsync(correo, ct);
        if (u is null || users.PasswordHasher.VerifyHashedPassword(u, u.HashContrasena, contrasena) == PasswordVerificationResult.Success)
            return;
        await repo.ActualizarAsync(u.UsuarioId, u.Nombre, users.PasswordHasher.HashPassword(u, contrasena), u.HashContrasena, ct);
    }
}
