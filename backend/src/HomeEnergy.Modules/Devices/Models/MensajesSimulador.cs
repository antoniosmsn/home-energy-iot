using HomeEnergy.Modules.Simulation.Models;

namespace HomeEnergy.Modules.Devices.Models;

// Contrato MQTT v1 de aprovisionamiento, sincronización y estado del simulador (XVI-G-3, XVI-G-5). Se serializa con
// MedicionMensaje.JsonOptions: camelCase, números estrictos y fechas UTC con sufijo Z. Esquemas en contracts/mqtt.

/// <summary>Configuración de un sensor virtual: perfil, escenario, estado confirmado, bloqueo, protección y la última secuencia de
/// comando aplicada (XVI-G-4).</summary>
public sealed record ConfigSensor(
    decimal PotenciaBaseW,
    decimal VariacionPct,
    IReadOnlyList<string> PeriodosUso,
    string Escenario,
    bool? EstadoConfirmado,
    bool BloqueadoPorLimite,
    bool Protegido,
    long SecuenciaAplicada = 0);

/// <summary>energy/v1/devices/config (backend → Python).</summary>
public sealed record DeviceConfigMensaje(
    int SchemaVersion,
    Guid MensajeId,
    Guid OperacionId,
    int HogarId,
    int DispositivoId,
    long Revision,
    string Accion,
    ConfigSensor? Config,
    DateTime EnviadoUtc);

/// <summary>energy/v1/devices/ack (Python → backend). Resultado: applied | ignored | error.</summary>
public sealed record DeviceAckMensaje(
    int SchemaVersion,
    Guid MensajeId,
    Guid OperacionId,
    int DispositivoId,
    long Revision,
    string Resultado,
    DateTime EnviadoUtc,
    string? Error = null);

/// <summary>energy/v1/devices/sync/request (Python → backend).</summary>
public sealed record SyncRequestMensaje(int SchemaVersion, Guid MensajeId, Guid SolicitudId, DateTime EnviadoUtc);

/// <summary>Un dispositivo vigente de la instantánea.</summary>
public sealed record SensorInventario(int HogarId, int DispositivoId, long Revision, ConfigSensor Config);

/// <summary>energy/v1/devices/sync/response (backend → Python): instantánea autorizada completa, con las demostraciones vigentes.</summary>
public sealed record SyncResponseMensaje(
    int SchemaVersion,
    Guid MensajeId,
    Guid SolicitudId,
    long InventarioRevision,
    IReadOnlyList<SensorInventario> Devices,
    IReadOnlyList<SesionInventario> ActiveSimulations,
    DateTime EnviadoUtc);

/// <summary>energy/v1/simulator/status (Python → backend, retenido; LWT con estado offline).</summary>
public sealed record SimulatorStatusMensaje(
    int SchemaVersion,
    Guid MensajeId,
    int InstanciasActivas,
    int ContextosActivos,
    string Estado,
    DateTime EnviadoUtc);
