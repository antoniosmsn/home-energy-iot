using System.ComponentModel.DataAnnotations;
using HomeEnergy.Modules.Devices.Models;

namespace HomeEnergy.Api.Modules.Devices;

// Contratos de hogar y equipos (XVI-F-3).

public sealed record HogarResponse(int HogarId);

public sealed record TipoDispositivoResponse(int TipoId, string Nombre, decimal PotenciaBaseW, decimal VariacionPct, string PeriodosUso,
    decimal? LimiteSugeridoKWh, string? Fuente, bool Protegido, bool Controlable)
{
    public static TipoDispositivoResponse De(TipoDispositivo t) =>
        new(t.TipoId, t.Nombre, t.PotenciaBaseW, t.VariacionPct, t.PeriodosUso, t.LimiteSugeridoKWh, t.Fuente, t.Protegido, t.Controlable);
}

public sealed record PerfilResponse(decimal PotenciaBaseW, decimal VariacionPct, string PeriodosUso, string Escenario);

public sealed record LimiteResponse(decimal KWhDiarios, string? Fuente);

public sealed record DispositivoResponse(int DispositivoId, string Nombre, int TipoId, string Tipo, string Habitacion, bool ControlRemotoHabilitado,
    bool Protegido, bool Controlable, bool? EstadoConfirmado, string EstadoSensor, long Revision, DateTime? UltimaLecturaUtc,
    PerfilResponse Perfil, LimiteResponse? Limite)
{
    public static DispositivoResponse De(DispositivoDetalle d) =>
        new(d.DispositivoId, d.Nombre, d.TipoId, d.Tipo, d.Habitacion, d.ControlRemotoHabilitado, d.Protegido, d.Controlable,
            d.EstadoConfirmado, d.EstadoSensor, d.Revision, d.UltimaLecturaUtc is { } u ? DateTime.SpecifyKind(u, DateTimeKind.Utc) : null,
            new PerfilResponse(d.PotenciaBaseW, d.VariacionPct, d.PeriodoUso, d.Escenario),
            d.LimiteKWh is { } l ? new LimiteResponse(l, d.LimiteFuente) : null);
}

public sealed class PerfilRequest
{
    [Range(typeof(decimal), "0", "999999.99", ParseLimitsInInvariantCulture = true, ConvertValueInInvariantCulture = true, ErrorMessage = "La potencia base debe estar entre 0 y 999 999,99 W.")]
    public decimal PotenciaBaseW { get; init; }

    [Range(typeof(decimal), "0", "100", ParseLimitsInInvariantCulture = true, ConvertValueInInvariantCulture = true, ErrorMessage = "La variación debe estar entre 0 y 100 %.")]
    public decimal VariacionPct { get; init; }

    [Required(ErrorMessage = "Indique al menos un período de uso.")]
    [StringLength(100, ErrorMessage = "Los períodos de uso admiten como máximo 100 caracteres.")]
    public string PeriodosUso { get; init; } = "";
}

/// <summary>Perfil de simulación con la revisión del dispositivo (GET/PUT /devices/{id}/profile).</summary>
public sealed record PerfilDispositivoResponse(decimal PotenciaBaseW, decimal VariacionPct, string PeriodosUso, string Escenario, long Revision)
{
    public static PerfilDispositivoResponse De(DispositivoDetalle d) => new(d.PotenciaBaseW, d.VariacionPct, d.PeriodoUso, d.Escenario, d.Revision);
}

public sealed class PerfilUpdateRequest
{
    [Range(typeof(decimal), "0", "999999.99", ParseLimitsInInvariantCulture = true, ConvertValueInInvariantCulture = true, ErrorMessage = "La potencia base debe estar entre 0 y 999 999,99 W.")]
    public decimal PotenciaBaseW { get; init; }

    [Range(typeof(decimal), "0", "100", ParseLimitsInInvariantCulture = true, ConvertValueInInvariantCulture = true, ErrorMessage = "La variación debe estar entre 0 y 100 %.")]
    public decimal VariacionPct { get; init; }

    [Required(ErrorMessage = "Indique al menos un período de uso.")]
    [StringLength(100, ErrorMessage = "Los períodos de uso admiten como máximo 100 caracteres.")]
    public string PeriodosUso { get; init; } = "";

    [Required(ErrorMessage = "Indique el escenario.")]
    public string Escenario { get; init; } = "";

    [Range(1, long.MaxValue, ErrorMessage = "Indique la revisión actual del dispositivo.")]
    public long Revision { get; init; }

    public PerfilSolicitado Perfil() => new(PotenciaBaseW, VariacionPct, PeriodosUso);
}

public class DispositivoRequest
{
    [Required(ErrorMessage = "El nombre es obligatorio.")]
    [StringLength(80, MinimumLength = 1, ErrorMessage = "El nombre debe tener entre 1 y 80 caracteres.")]
    public string Nombre { get; init; } = "";

    [Range(1, int.MaxValue, ErrorMessage = "Seleccione un tipo de dispositivo.")]
    public int TipoId { get; init; }

    [Required(ErrorMessage = "La habitación es obligatoria.")]
    [StringLength(60, MinimumLength = 1, ErrorMessage = "La habitación debe tener entre 1 y 60 caracteres.")]
    public string Habitacion { get; init; } = "";

    public PerfilRequest? Perfil { get; init; }

    public SolicitudDispositivo Solicitud() =>
        new(Nombre, TipoId, Habitacion, Perfil is null ? null : new PerfilSolicitado(Perfil.PotenciaBaseW, Perfil.VariacionPct, Perfil.PeriodosUso));
}

public sealed class DispositivoUpdateRequest : DispositivoRequest
{
    [Range(1, long.MaxValue, ErrorMessage = "Indique la revisión actual del dispositivo.")]
    public long Revision { get; init; }
}
