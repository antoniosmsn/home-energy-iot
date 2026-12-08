using System.Globalization;
using System.Security.Claims;

namespace HomeEnergy.Api.Security;

public static class ClaimsPrincipalExtensions
{
    public static int UsuarioId(this ClaimsPrincipal user) =>
        int.Parse(user.FindFirst(Claims.Sub)!.Value, CultureInfo.InvariantCulture);

    public static Guid SesionId(this ClaimsPrincipal user) => Guid.Parse(user.FindFirst(Claims.Sid)!.Value);

    /// <summary>Hogar de la identidad autenticada (la política Hogar garantiza el claim).</summary>
    public static int HogarId(this ClaimsPrincipal user) =>
        int.Parse(user.FindFirst(Claims.HogarId)!.Value, CultureInfo.InvariantCulture);
}
