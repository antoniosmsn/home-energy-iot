namespace HomeEnergy.Api.Infrastructure;

/// <summary>Tipos de Problem Details de reglas de negocio (RFC 9457): la PWA distingue el caso por el sufijo.</summary>
public static class Problemas
{
    public const string Base = "https://home-energy.local/problemas/";

    public static string Tipo(string codigo) => Base + codigo;
}
