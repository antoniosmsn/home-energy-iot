using HomeEnergy.Modules.Identity.Models;
using Microsoft.AspNetCore.Identity;

namespace HomeEnergy.Modules.Identity.Stores;

/// <summary>Almacén de roles de ASP.NET Core Identity (RNF-06). Los dos roles son fijos (RF-34) y no tienen tabla propia.</summary>
public sealed class DapperRoleStore : IRoleStore<RolIdentity>
{
    private static readonly IdentityResult RolesFijos =
        IdentityResult.Failed(new IdentityError { Code = "RolesFijos", Description = "Los roles del sistema son fijos." });

    public Task<IdentityResult> CreateAsync(RolIdentity role, CancellationToken cancellationToken) => Task.FromResult(RolesFijos);

    public Task<IdentityResult> UpdateAsync(RolIdentity role, CancellationToken cancellationToken) => Task.FromResult(RolesFijos);

    public Task<IdentityResult> DeleteAsync(RolIdentity role, CancellationToken cancellationToken) => Task.FromResult(RolesFijos);

    public Task<string> GetRoleIdAsync(RolIdentity role, CancellationToken cancellationToken) => Task.FromResult(role.Nombre);

    public Task<string?> GetRoleNameAsync(RolIdentity role, CancellationToken cancellationToken) => Task.FromResult<string?>(role.Nombre);

    public Task SetRoleNameAsync(RolIdentity role, string? roleName, CancellationToken cancellationToken) =>
        throw new NotSupportedException("Los roles del sistema son fijos.");

    public Task<string?> GetNormalizedRoleNameAsync(RolIdentity role, CancellationToken cancellationToken) =>
        Task.FromResult<string?>(role.Nombre.ToUpperInvariant());

    public Task SetNormalizedRoleNameAsync(RolIdentity role, string? normalizedName, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task<RolIdentity?> FindByIdAsync(string roleId, CancellationToken cancellationToken) => Task.FromResult(Buscar(roleId));

    public Task<RolIdentity?> FindByNameAsync(string normalizedRoleName, CancellationToken cancellationToken) =>
        Task.FromResult(Buscar(normalizedRoleName));

    public void Dispose()
    {
    }

    private static RolIdentity? Buscar(string nombre) =>
        Roles.Todos.FirstOrDefault(r => string.Equals(r, nombre, StringComparison.OrdinalIgnoreCase)) is { } r ? new RolIdentity(r) : null;
}
