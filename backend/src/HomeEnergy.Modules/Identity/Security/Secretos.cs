using System.Security.Cryptography;
using System.Text;

namespace HomeEnergy.Modules.Identity.Security;

/// <summary>Secretos opacos de 32 bytes (refresh y recuperación). Solo se guarda su SHA-256 (RF-03, RNF-06).</summary>
public static class Secretos
{
    public static (string Token, byte[] Hash) Nuevo()
    {
        var token = Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        return (token, Hash(token));
    }

    public static byte[] Hash(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
