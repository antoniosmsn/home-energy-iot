namespace HomeEnergy.Modules.Identity.BusinessLogic;

public sealed class CuentaOptions
{
    public const string Section = "Cuenta";

    /// <summary>URL pública de la PWA para el enlace de recuperación.</summary>
    public string PwaUrl { get; set; } = "http://localhost:4200";

    /// <summary>
    /// Clave para derivar el secreto de refresco rotado (<see cref="Security.Secretos.Derivar"/>). La API la deriva de
    /// Jwt:Key; si falta, se usa una aleatoria por proceso (un reinicio dentro del margen de 30 s pierde el reintento).
    /// </summary>
    public byte[] ClaveRefresco { get; set; } = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
}

/// <summary>Reglas de la contraseña (XVI-F-2): de 12 a 128 caracteres.</summary>
public static class PoliticaContrasena
{
    public const int Minimo = 12;
    public const int Maximo = 128;

    public static bool Cumple(string? contrasena) => contrasena is { Length: >= Minimo and <= Maximo };
}
