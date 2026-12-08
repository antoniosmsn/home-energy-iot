namespace HomeEnergy.Modules.Identity.BusinessLogic;

public sealed class CuentaOptions
{
    public const string Section = "Cuenta";

    /// <summary>URL pública de la PWA para el enlace de recuperación.</summary>
    public string PwaUrl { get; set; } = "http://localhost:4200";
}

/// <summary>Reglas de la contraseña (XVI-F-2): de 12 a 128 caracteres.</summary>
public static class PoliticaContrasena
{
    public const int Minimo = 12;
    public const int Maximo = 128;

    public static bool Cumple(string? contrasena) => contrasena is { Length: >= Minimo and <= Maximo };
}
