using HomeEnergy.Modules.Identity.Models;
using Microsoft.AspNetCore.Identity;
using Sodium;

namespace HomeEnergy.Modules.Identity.Security;

/// <summary>
/// Verificador Argon2id de libsodium (RNF-06): 19 MiB, 3 iteraciones (mínimo de RNF-06: 2) y 1 hilo. La cadena PHC guarda la
/// sal y los parámetros; un hash con parámetros menores verifica, pero pide rehash.
/// </summary>
public sealed class Argon2idPasswordHasher : IPasswordHasher<UsuarioIdentity>
{
    // RNF-06 pide al menos 2 iteraciones; Sodium.Core exige 3 como mínimo (hallazgo H-015), que también cumple.
    public const long Iteraciones = 3;
    public const int MemoriaBytes = 19 * 1024 * 1024;

    public string HashPassword(UsuarioIdentity user, string password) =>
        PasswordHash.ArgonHashString(password, Iteraciones, MemoriaBytes).TrimEnd('\0');

    public PasswordVerificationResult VerifyHashedPassword(UsuarioIdentity user, string hashedPassword, string providedPassword)
    {
        if (string.IsNullOrEmpty(hashedPassword) || !hashedPassword.StartsWith("$argon2id$", StringComparison.Ordinal))
            return PasswordVerificationResult.Failed;
        bool valida;
        try
        {
            valida = PasswordHash.ArgonHashStringVerify(hashedPassword, providedPassword);
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException)
        {
            return PasswordVerificationResult.Failed;
        }
        if (!valida)
            return PasswordVerificationResult.Failed;
        return PasswordHash.ArgonPasswordNeedsRehash(hashedPassword, Iteraciones, MemoriaBytes)
            ? PasswordVerificationResult.SuccessRehashNeeded
            : PasswordVerificationResult.Success;
    }
}
