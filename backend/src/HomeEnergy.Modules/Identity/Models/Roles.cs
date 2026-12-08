namespace HomeEnergy.Modules.Identity.Models;

/// <summary>Roles fijos del sistema (RF-34): el administrador se crea por configuración, nunca desde el registro.</summary>
public static class Roles
{
    public const string UsuarioHogar = nameof(UsuarioHogar);
    public const string Administrador = nameof(Administrador);

    public static IReadOnlyList<string> Todos { get; } = [UsuarioHogar, Administrador];
}

/// <summary>Rol de ASP.NET Core Identity; los roles no se almacenan en una tabla porque son fijos.</summary>
public sealed record RolIdentity(string Nombre);
