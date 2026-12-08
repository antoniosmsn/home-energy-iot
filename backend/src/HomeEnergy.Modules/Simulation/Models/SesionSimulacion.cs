using HomeEnergy.Modules.Devices.Models;

namespace HomeEnergy.Modules.Simulation.Models;

/// <summary>Sesión de demostración (simulation.VW_SESION). Estado: iniciando | activa | cerrada | interrumpida.</summary>
public sealed record SesionSimulacion(
    Guid Id,
    int HogarId,
    string Estado,
    short Velocidad,
    decimal? VelocidadEfectiva,
    DateTime InicioVirtualUtc,
    DateTime? InstanteVirtualUtc,
    DateTime InicioRealUtc,
    DateTime? FinUtc,
    long? UltimoTickConfirmado,
    long Revision)
{
    public static readonly short[] Velocidades = [1, 60, 360, 1440];

    public bool Vigente => Estado is "iniciando" or "activa";
}

/// <summary>Copia de la configuración de un dispositivo dentro de la sesión (simulation.PRC_SIMULACION_DISPOSITIVOS).</summary>
public sealed record DispositivoSesion(
    int HogarId,
    int DispositivoId,
    long Revision,
    decimal? PotenciaBaseW,
    decimal? VariacionPct,
    string? PeriodoUso,
    string Escenario,
    bool? EstadoConfirmado,
    bool BloqueadoPorLimite,
    bool Protegido,
    string EstadoSensor,
    DateTime? UltimaLecturaUtc,
    long SecuenciaAplicada = 0)
{
    public SensorInventario Snapshot() =>
        new(HogarId, DispositivoId, Revision, new ConfigSensor(PotenciaBaseW ?? 0m, VariacionPct ?? 0m,
            (PeriodoUso ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries),
            Escenario, EstadoConfirmado, BloqueadoPorLimite, Protegido, SecuenciaAplicada));
}

/// <summary>
/// Progreso tras un tick-ack o el trabajo periódico (PRC_SIMULACION_TICK_ACK, PRC_SIMULACION_AVANZAR).
/// Resultado: OK | IGNORADO.
/// </summary>
public sealed record ProgresoSimulacion(
    string Resultado,
    Guid? SesionSimulacionId,
    int? HogarId,
    string? Estado,
    long? UltimoTickConfirmado,
    DateTime? InstanteVirtualUtc,
    decimal? VelocidadEfectiva);

/// <summary>Orden start/stop por enviar (simulation.PRC_OPERACION_SIMULACION_POR_ENVIAR). Sin sesión, los datos de ella son nulos.</summary>
public sealed record OperacionSimulacion(
    Guid OperacionId,
    Guid SesionSimulacionId,
    int HogarId,
    string Accion,
    short? Velocidad,
    DateTime? InicioVirtualUtc,
    long? Revision,
    long? UltimoTickConfirmado);

/// <summary>Resultado de simulation.PRC_SIMULACION_ACUSE: CONFIRMADA | RECHAZADA | IGNORADO y el estado de la sesión.</summary>
public sealed record AcuseSimulacion(string Resultado, int? HogarId, string? Estado);

/// <summary>Evento SimulationStatusChanged de SignalR (XVI-F-6), solo al grupo de la sesión.</summary>
public sealed record EstadoSimulacionEvento(
    Guid Id,
    string Estado,
    decimal? VelocidadEfectiva,
    DateTime? InstanteVirtualUtc,
    long? UltimoTickConfirmado,
    DateTime InstanteRealUtc);
