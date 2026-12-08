using System.Globalization;
using HomeEnergy.Modules.Identity.Models;
using HomeEnergy.Modules.Identity.Repositories;
using Microsoft.AspNetCore.Identity;

namespace HomeEnergy.Modules.Identity.Stores;

/// <summary>
/// Almacén de usuarios de ASP.NET Core Identity sobre SPs con Dapper (RNF-06). El correo es el nombre de usuario y la
/// normalización la hace SQL Server (columna CorreoNormalizado). El bloqueo y las sesiones no usan los mecanismos de
/// Identity: se aplican atómicamente en SPs (identity.PRC_USUARIO_REGISTRAR_FALLO, identity.Sesion).
/// </summary>
public sealed class DapperUserStore(IIdentityRepository repo) :
    IUserPasswordStore<UsuarioIdentity>, IUserEmailStore<UsuarioIdentity>, IUserRoleStore<UsuarioIdentity>
{
    private static readonly IdentityErrorDescriber Errores = new();

    public Task<string> GetUserIdAsync(UsuarioIdentity user, CancellationToken cancellationToken) =>
        Task.FromResult(user.UsuarioId.ToString(CultureInfo.InvariantCulture));

    public Task<string?> GetUserNameAsync(UsuarioIdentity user, CancellationToken cancellationToken) => Task.FromResult<string?>(user.Correo);

    public Task SetUserNameAsync(UsuarioIdentity user, string? userName, CancellationToken cancellationToken)
    {
        user.Correo = userName ?? "";
        return Task.CompletedTask;
    }

    public Task<string?> GetNormalizedUserNameAsync(UsuarioIdentity user, CancellationToken cancellationToken) =>
        Task.FromResult<string?>(Normalizar(user.Correo));

    public Task SetNormalizedUserNameAsync(UsuarioIdentity user, string? normalizedName, CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Solo crea cuentas de hogar: cuenta, hogar y aceptación del aviso en una transacción (RNF-10, CP-01).</summary>
    public async Task<IdentityResult> CreateAsync(UsuarioIdentity user, CancellationToken cancellationToken)
    {
        if (user.Rol != Roles.UsuarioHogar)
            return IdentityResult.Failed(new IdentityError { Code = "RolNoPermitido", Description = "El registro público solo crea cuentas de hogar." });
        var r = await repo.RegistrarAsync(user.Nombre, user.Correo, user.HashContrasena, user.AvisoAceptadoUtc, cancellationToken);
        if (r.Resultado == "CORREO_DUPLICADO")
            return IdentityResult.Failed(Errores.DuplicateEmail(user.Correo));
        user.UsuarioId = r.UsuarioId!.Value;
        user.HogarId = r.HogarId;
        return IdentityResult.Success;
    }

    public async Task<IdentityResult> UpdateAsync(UsuarioIdentity user, CancellationToken cancellationToken)
    {
        // El rehash tras una verificación no debe pisar una contraseña restablecida mientras tanto.
        await repo.ActualizarAsync(user.UsuarioId, user.Nombre, user.HashContrasena, user.HashAnterior ?? user.HashContrasena, cancellationToken);
        user.HashAnterior = null;
        return IdentityResult.Success;
    }

    public async Task<IdentityResult> DeleteAsync(UsuarioIdentity user, CancellationToken cancellationToken)
    {
        await repo.EliminarCuentaAsync(user.UsuarioId, cancellationToken);
        return IdentityResult.Success;
    }

    public Task<UsuarioIdentity?> FindByIdAsync(string userId, CancellationToken cancellationToken) =>
        int.TryParse(userId, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            ? repo.ObtenerPorIdAsync(id, cancellationToken)
            : Task.FromResult<UsuarioIdentity?>(null);

    public Task<UsuarioIdentity?> FindByNameAsync(string normalizedUserName, CancellationToken cancellationToken) =>
        repo.ObtenerPorCorreoAsync(normalizedUserName, cancellationToken);

    public Task SetEmailAsync(UsuarioIdentity user, string? email, CancellationToken cancellationToken) =>
        SetUserNameAsync(user, email, cancellationToken);

    public Task<string?> GetEmailAsync(UsuarioIdentity user, CancellationToken cancellationToken) => GetUserNameAsync(user, cancellationToken);

    /// <summary>El alcance no incluye confirmación del correo (RF-01).</summary>
    public Task<bool> GetEmailConfirmedAsync(UsuarioIdentity user, CancellationToken cancellationToken) => Task.FromResult(true);

    public Task SetEmailConfirmedAsync(UsuarioIdentity user, bool confirmed, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task<UsuarioIdentity?> FindByEmailAsync(string normalizedEmail, CancellationToken cancellationToken) =>
        repo.ObtenerPorCorreoAsync(normalizedEmail, cancellationToken);

    public Task<string?> GetNormalizedEmailAsync(UsuarioIdentity user, CancellationToken cancellationToken) =>
        GetNormalizedUserNameAsync(user, cancellationToken);

    public Task SetNormalizedEmailAsync(UsuarioIdentity user, string? normalizedEmail, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task SetPasswordHashAsync(UsuarioIdentity user, string? passwordHash, CancellationToken cancellationToken)
    {
        user.HashAnterior ??= user.HashContrasena;
        user.HashContrasena = passwordHash ?? "";
        return Task.CompletedTask;
    }

    public Task<string?> GetPasswordHashAsync(UsuarioIdentity user, CancellationToken cancellationToken) =>
        Task.FromResult<string?>(user.HashContrasena);

    public Task<bool> HasPasswordAsync(UsuarioIdentity user, CancellationToken cancellationToken) =>
        Task.FromResult(user.HashContrasena.Length > 0);

    public Task AddToRoleAsync(UsuarioIdentity user, string roleName, CancellationToken cancellationToken) =>
        throw new NotSupportedException("Los roles son fijos: el administrador se crea por configuración (RF-34).");

    public Task RemoveFromRoleAsync(UsuarioIdentity user, string roleName, CancellationToken cancellationToken) =>
        throw new NotSupportedException("Los roles son fijos: el administrador se crea por configuración (RF-34).");

    public Task<IList<string>> GetRolesAsync(UsuarioIdentity user, CancellationToken cancellationToken) =>
        Task.FromResult<IList<string>>([user.Rol]);

    public Task<bool> IsInRoleAsync(UsuarioIdentity user, string roleName, CancellationToken cancellationToken) =>
        Task.FromResult(string.Equals(user.Rol, roleName, StringComparison.OrdinalIgnoreCase));

    public Task<IList<UsuarioIdentity>> GetUsersInRoleAsync(string roleName, CancellationToken cancellationToken) =>
        throw new NotSupportedException("La consulta de usuarios es paginada en el módulo de administración.");

    public void Dispose()
    {
    }

    private static string Normalizar(string correo) => correo.Trim().ToUpperInvariant();
}
