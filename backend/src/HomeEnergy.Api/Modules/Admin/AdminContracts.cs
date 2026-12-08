using System.ComponentModel.DataAnnotations;
using HomeEnergy.Modules.Admin.Repositories;
using HomeEnergy.Modules.Devices.Models;

namespace HomeEnergy.Api.Modules.Admin;

// Contratos administrativos (XVI-F-7).

public sealed class PaginaQuery
{
    [Range(1, int.MaxValue, ErrorMessage = "page inicia en 1.")]
    public int Page { get; init; } = 1;

    [Range(1, 100, ErrorMessage = "pageSize debe estar entre 1 y 100.")]
    public int PageSize { get; init; } = 20;
}

public sealed class EstadoRequest
{
    [Required(ErrorMessage = "Indique si queda activo.")]
    public bool? Activo { get; init; }
}

public sealed class TipoRequest
{
    [Required(ErrorMessage = "El nombre es obligatorio.")]
    [StringLength(40, MinimumLength = 1, ErrorMessage = "El nombre debe tener entre 1 y 40 caracteres.")]
    public string Nombre { get; init; } = "";

    [Range(typeof(decimal), "0", "999999.99", ParseLimitsInInvariantCulture = true, ConvertValueInInvariantCulture = true,
        ErrorMessage = "La potencia base debe estar entre 0 y 999 999,99 W.")]
    public decimal PotenciaBaseW { get; init; }

    [Range(typeof(decimal), "0", "100", ParseLimitsInInvariantCulture = true, ConvertValueInInvariantCulture = true,
        ErrorMessage = "La variación debe estar entre 0 y 100 %.")]
    public decimal VariacionPct { get; init; }

    [StringLength(100, ErrorMessage = "Los períodos de uso admiten como máximo 100 caracteres.")]
    public string? PeriodosUso { get; init; }

    [Range(typeof(decimal), "0.01", "999999.99", ParseLimitsInInvariantCulture = true, ConvertValueInInvariantCulture = true,
        ErrorMessage = "El límite sugerido debe ser positivo y de hasta 999 999,99 kWh.")]
    public decimal? LimiteSugeridoKWh { get; init; }

    [StringLength(200, ErrorMessage = "La fuente admite como máximo 200 caracteres.")]
    public string? Fuente { get; init; }

    public bool Protegido { get; init; }

    public bool Controlable { get; init; }

    public DatosTipo Datos() =>
        new(Nombre, PotenciaBaseW, VariacionPct, PeriodosUso ?? "", LimiteSugeridoKWh, string.IsNullOrWhiteSpace(Fuente) ? null : Fuente.Trim(), Protegido, Controlable);
}

public sealed record TipoAdminResponse(int TipoId, string Nombre, decimal PotenciaBaseW, decimal VariacionPct, string PeriodosUso,
    decimal? LimiteSugeridoKWh, string? Fuente, bool Protegido, bool ProteccionFija, bool Controlable, bool Activo)
{
    public static TipoAdminResponse De(TipoDispositivo t) =>
        new(t.TipoId, t.Nombre, t.PotenciaBaseW, t.VariacionPct, t.PeriodosUso, t.LimiteSugeridoKWh, t.Fuente, t.Protegido, t.ProteccionFija, t.Controlable, t.Activo);
}

/// <summary>Simulador: disponible | no disponible | desconocido; InstanciasSimulador solo si está disponible.</summary>
public sealed record SaludAdminResponse(string Backend, string Sql, string Broker, string Simulador, int? InstanciasSimulador, int ConexionesTiempoReal, DateTime InstanteUtc);

public sealed record UsuarioAdminResponse(int UsuarioId, string Nombre, string Correo, string Rol, bool Activo)
{
    public static UsuarioAdminResponse De(UsuarioAdmin u) => new(u.UsuarioId, u.Nombre, u.Correo, u.Rol, u.Activo);
}
