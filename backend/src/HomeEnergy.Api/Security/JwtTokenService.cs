using System.Globalization;
using System.Security.Claims;
using System.Text;
using HomeEnergy.Modules.Identity.BusinessLogic;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace HomeEnergy.Api.Security;

public sealed record TokenAcceso(string AccessToken, DateTime ExpiresUtc);

/// <summary>Emite el JWT de 15 minutos ligado a una sesión revocable de identity.Sesion (RNF-06).</summary>
public sealed class JwtTokenService(IOptions<JwtOptions> options, TimeProvider time)
{
    private readonly JsonWebTokenHandler _handler = new();

    public static SymmetricSecurityKey Clave(JwtOptions o) => new(Encoding.UTF8.GetBytes(o.Key));

    public TokenAcceso Emitir(SesionIniciada sesion)
    {
        var o = options.Value;
        var ahora = time.GetUtcNow().UtcDateTime;
        var expira = ahora.AddMinutes(o.AccessMinutes);
        var claims = new List<Claim>
        {
            new(Claims.Sub, sesion.UsuarioId.ToString(CultureInfo.InvariantCulture)),
            new(Claims.Sid, sesion.SesionId.ToString()),
            new(Claims.Rol, sesion.Rol),
        };
        if (sesion.HogarId is { } hogar)
            claims.Add(new Claim(Claims.HogarId, hogar.ToString(CultureInfo.InvariantCulture), ClaimValueTypes.Integer32));

        var token = _handler.CreateToken(new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(claims),
            Issuer = o.Issuer,
            Audience = o.Audience,
            IssuedAt = ahora,
            NotBefore = ahora,
            Expires = expira,
            SigningCredentials = new SigningCredentials(Clave(o), SecurityAlgorithms.HmacSha256),
        });
        return new TokenAcceso(token, expira);
    }
}
