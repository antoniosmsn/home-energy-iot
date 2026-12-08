namespace HomeEnergy.Modules.Automation.Models;

/// <summary>Horario de encendido o apagado (RF-23). DiasSemana: bit 0 = lunes … bit 6 = domingo; Hora local de Costa Rica.</summary>
public sealed class Horario
{
    public int HorarioId { get; init; }
    public int DispositivoId { get; init; }
    public string Accion { get; init; } = "";
    public byte DiasSemana { get; init; }
    public TimeSpan Hora { get; init; }
    public bool Activo { get; init; }
    public DateTime CreadoUtc { get; init; }
}

public sealed record SolicitudHorario(string Accion, byte DiasSemana, TimeSpan Hora, bool Activo);

/// <summary>Resultado de automation.PRC_HORARIO_GUARDAR: OK | NO_ENCONTRADO | PROTEGIDO | NO_CONTROLABLE | CONFLICTO.</summary>
public sealed record GuardadoHorario(string Resultado, int? HorarioId);

/// <summary>Comando creado por una ocurrencia de horario (automation.PRC_HORARIO_EJECUTAR_PENDIENTES).</summary>
public sealed record HorarioEjecutado(Guid ComandoId, int HogarId, int DispositivoId, string Accion);

/// <summary>Comando creado por un horario de la copia de una demostración, en su reloj virtual (RF-35).</summary>
public sealed record HorarioDemostracionEjecutado(Guid ComandoId, int HogarId, int DispositivoId, Guid SesionSimulacionId, string Accion);
