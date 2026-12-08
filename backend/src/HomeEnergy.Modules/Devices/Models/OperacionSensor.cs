namespace HomeEnergy.Modules.Devices.Models;

/// <summary>
/// Operación de aprovisionamiento por enviar (devices.PRC_OPERACION_SENSOR_POR_ENVIAR) o entrada del inventario
/// (devices.PRC_INVENTARIO_SENSORES, sin operación). Un <c>delete</c> no trae configuración.
/// </summary>
public sealed record OperacionSensor(
    Guid? OperacionId,
    int HogarId,
    int DispositivoId,
    long Revision,
    string Accion,
    decimal? PotenciaBaseW,
    decimal? VariacionPct,
    string? PeriodoUso,
    string? Escenario,
    bool? EstadoConfirmado,
    bool? BloqueadoPorLimite,
    bool? Protegido,
    int Intentos,
    long? SecuenciaAplicada = 0)
{
    /// <summary>Configuración que necesita Python; <c>null</c> para una baja.</summary>
    public ConfigSensor? Config() =>
        Accion == "delete" || PotenciaBaseW is null
            ? null
            : new ConfigSensor(PotenciaBaseW.Value, VariacionPct ?? 0m,
                (PeriodoUso ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries),
                Escenario ?? "normal", EstadoConfirmado, BloqueadoPorLimite ?? false, Protegido ?? false,
                SecuenciaAplicada ?? 0);
}

/// <summary>Resultado de devices.PRC_OPERACION_SENSOR_ACUSE: CONFIRMADA | RECHAZADA | IGNORADO y el cambio del sensor, si hubo.</summary>
public sealed record AcuseOperacion(string Resultado, int? HogarId, int? DispositivoId, long? Revision, string? EstadoSensor, DateTime? DesdeUtc);

/// <summary>Sensor que cambió de estado al vencer su operación (devices.PRC_OPERACION_SENSOR_VENCER).</summary>
public sealed record CambioSensorOperacion(int HogarId, int DispositivoId, long Revision, string EstadoSensor, DateTime DesdeUtc);
