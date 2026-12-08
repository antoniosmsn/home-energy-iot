namespace HomeEnergy.Modules.Automation.Models;

// Comandos de encendido y apagado (RF-24, RF-31; XVI-F-5, XVI-G-4).

/// <summary>Acciones y orígenes del contrato.</summary>
public static class Acciones
{
    public const string Encender = "encender";
    public const string Apagar = "apagar";

    public static bool Valida(string? accion) => accion is Encender or Apagar;
}

/// <summary>Solicitud manual de la PWA; <see cref="RequestId"/> hace idempotente el reintento de la misma solicitud.</summary>
public sealed record SolicitudComando(string Accion, bool ConfirmarDesbloqueo, Guid? RequestId, Guid? SesionSimulacionId);

/// <summary>Resultado de automation.PRC_COMANDO_SOLICITAR; las columnas del comando son nulas si no se creó.</summary>
public sealed record ResultadoSolicitud(string Resultado, Guid? ComandoId, int? DispositivoId, string? Accion, string? Origen, string? Estado,
    long? Secuencia, DateTime? CreadoUtc);

/// <summary>Comando que pasó a sin respuesta, con el estado vigente del equipo (que no cambió).</summary>
public sealed record ComandoVencido(Guid ComandoId, int HogarId, int DispositivoId, Guid? SesionSimulacionId, string Accion, string Origen, string Estado,
    bool? EstadoConfirmado, bool BloqueadoPorLimite);

/// <summary>Comando pendiente por publicar (primer envío o reintento).</summary>
public sealed record ComandoPorEnviar(Guid ComandoId, int HogarId, int DispositivoId, Guid? SesionSimulacionId, long Revision, long Secuencia, string Accion,
    string Origen, DateTime ExpiraUtc, bool Desbloqueo);

/// <summary>Resultado de automation.PRC_COMANDO_ACUSE: CONFIRMADO | RECHAZADO | TARDIO | IGNORADO, con el estado del equipo después.</summary>
public sealed record AcuseComando(string Resultado, Guid? ComandoId, int? HogarId, int? DispositivoId, Guid? SesionSimulacionId, string? Accion,
    string? Origen, string? Estado, bool? EstadoConfirmado, bool? BloqueadoPorLimite);

/// <summary>Fila del historial de comandos (RF-31).</summary>
public sealed class Comando
{
    public Guid ComandoId { get; init; }
    public int DispositivoId { get; init; }
    public string Dispositivo { get; init; } = "";
    public Guid? SesionSimulacionId { get; init; }
    public string Accion { get; init; } = "";
    public string Origen { get; init; } = "";
    public string Estado { get; init; } = "";
    public long Secuencia { get; init; }
    public DateTime CreadoUtc { get; init; }
    public DateTime ExpiraUtc { get; init; }
    public DateTime? AcuseUtc { get; init; }
    public bool AcuseTardio { get; init; }
    public bool? EstadoConfirmado { get; init; }
    public string? Motivo { get; init; }
}

/// <summary>Filtros de GET /commands: dispositivo, rango de creación [desde, hasta) y contexto.</summary>
public sealed record FiltroComandos(int? DispositivoId, DateTime? DesdeUtc, DateTime? HastaUtc, Guid? SesionSimulacionId, int Page, int PageSize);

/// <summary>Evento CommandStatusChanged para la PWA.</summary>
public sealed record ComandoEvento(Guid ComandoId, int DispositivoId, string Accion, string Origen, string Estado, bool? EstadoConfirmado,
    bool BloqueadoPorLimite, string Contexto);

/// <summary>energy/v1/devices/command/{hogarId}/{dispositivoId} (backend → Python).</summary>
public sealed record DeviceCommandMensaje(
    int SchemaVersion,
    Guid MensajeId,
    Guid ComandoId,
    int HogarId,
    int DispositivoId,
    Guid? SesionSimulacionId,
    long Revision,
    long Secuencia,
    string Accion,
    string Origen,
    DateTime ExpiraUtc,
    DateTime EnviadoUtc,
    bool Desbloqueo);

/// <summary>energy/v1/devices/command-ack/{hogarId}/{dispositivoId} (Python → backend). Resultado: applied | error.</summary>
public sealed record CommandAckMensaje(
    int SchemaVersion,
    Guid MensajeId,
    Guid ComandoId,
    int HogarId,
    int DispositivoId,
    Guid? SesionSimulacionId,
    long Revision,
    long Secuencia,
    string Resultado,
    bool? EstadoConfirmado,
    DateTime? InstanteAplicacionUtc,
    DateTime EnviadoUtc,
    string? Error = null);
