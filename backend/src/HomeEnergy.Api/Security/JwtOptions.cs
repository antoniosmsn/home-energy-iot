namespace HomeEnergy.Api.Security;

public sealed class JwtOptions
{
    public const string Section = "Jwt";

    /// <summary>Clave HMAC-SHA256 de al menos 32 bytes (variable JWT_KEY).</summary>
    public string Key { get; set; } = "";
    public string Issuer { get; set; } = "home-energy-iot";
    public string Audience { get; set; } = "home-energy-iot-pwa";
    /// <summary>Vigencia del token de acceso (XVI-F-2): 15 minutos.</summary>
    public int AccessMinutes { get; set; } = 15;
}

/// <summary>Nombres de los claims del token de acceso.</summary>
public static class Claims
{
    public const string Sub = "sub";
    public const string Sid = "sid";
    public const string Rol = "rol";
    public const string HogarId = "hogarId";
}

/// <summary>Políticas de autorización: denegación por defecto (RNF-02); el hogar sale del token, nunca del cliente.</summary>
public static class Politicas
{
    public const string Hogar = nameof(Hogar);
    public const string Admin = nameof(Admin);
}
