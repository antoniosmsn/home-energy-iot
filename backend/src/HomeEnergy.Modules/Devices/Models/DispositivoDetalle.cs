namespace HomeEnergy.Modules.Devices.Models;

/// <summary>Fila de devices.VW_DISPOSITIVO_DETALLE (dispositivo, tipo, perfil y límite).</summary>
public sealed class DispositivoDetalle
{
    public int DispositivoId { get; init; }
    public string Nombre { get; init; } = "";
    public int TipoId { get; init; }
    public string Tipo { get; init; } = "";
    public string Habitacion { get; init; } = "";
    public bool ControlRemotoHabilitado { get; init; }
    public bool Protegido { get; init; }
    public bool Controlable { get; init; }
    public bool? EstadoConfirmado { get; init; }
    public string EstadoSensor { get; init; } = "";
    public long Revision { get; init; }
    public DateTime? UltimaLecturaUtc { get; init; }
    public decimal PotenciaBaseW { get; init; }
    public decimal VariacionPct { get; init; }
    public string PeriodoUso { get; init; } = "";
    public string Escenario { get; init; } = "";
    public decimal? LimiteKWh { get; init; }
    public string? LimiteFuente { get; init; }
    public bool ApagadoAutomatico { get; init; }
    public bool BloqueadoPorLimite { get; init; }
}

/// <summary>Tipo del catálogo (RF-33).</summary>
public sealed class TipoDispositivo
{
    public int TipoId { get; init; }
    public string Nombre { get; init; } = "";
    public decimal PotenciaBaseW { get; init; }
    public decimal VariacionPct { get; init; }
    public string PeriodosUso { get; init; } = "";
    public decimal? LimiteSugeridoKWh { get; init; }
    public string? Fuente { get; init; }
    public bool Protegido { get; init; }
    public bool ProteccionFija { get; init; }
    public bool Controlable { get; init; }
    public bool Activo { get; init; }
}

/// <summary>Perfil indicado por la persona usuaria al registrar o editar (RF-07).</summary>
public sealed record PerfilSolicitado(decimal PotenciaBaseW, decimal VariacionPct, string PeriodosUso);

public sealed record SolicitudDispositivo(string Nombre, int TipoId, string Habitacion, PerfilSolicitado? Perfil);
