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

    /// <summary>
    /// Secreto que sucede a <paramref name="anterior"/> en la rotación del refresco: HMAC-SHA256 con una clave del
    /// servidor. Es determinista para que un reintento de la misma rotación reciba la misma cookie; sin la clave no se
    /// puede calcular a partir del secreto anterior.
    /// </summary>
    public static (string Token, byte[] Hash) Derivar(string anterior, byte[] clave)
    {
        var token = Base64UrlEncode(HMACSHA256.HashData(clave, Encoding.UTF8.GetBytes(anterior)));
        return (token, Hash(token));
    }

    public static byte[] Hash(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
