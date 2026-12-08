using HomeEnergy.Modules.Devices.Models;

namespace HomeEnergy.Modules.Simulation.Models;

// Contrato MQTT v1 de las demostraciones (XVI-G-5; H-020). Se serializa con MedicionMensaje.JsonOptions. Esquemas en
// contracts/mqtt/simulations-*.v1.schema.json.

/// <summary>energy/v1/simulations/config (backend → Python). Accion: start | stop | avance.</summary>
public sealed record SimulationConfigMensaje(
    int SchemaVersion,
    Guid MensajeId,
    Guid OperacionId,
    Guid SesionSimulacionId,
    int HogarId,
    string Accion,
    short? Velocidad,
    DateTime? InicioVirtualUtc,
    IReadOnlyList<SensorInventario> DeviceSnapshots,
    long? Revision,
    long? TickConfirmado,
    DateTime EnviadoUtc);

/// <summary>energy/v1/simulations/ack (Python → backend). Resultado: applied | ignored | error.</summary>
public sealed record SimulationAckMensaje(
    int SchemaVersion,
    Guid MensajeId,
    Guid OperacionId,
    Guid SesionSimulacionId,
    string Resultado,
    DateTime EnviadoUtc,
    string? Error = null);

/// <summary>energy/v1/simulations/tick-ack (Python → backend): un paso de 5 s virtuales con las muestras publicadas.</summary>
public sealed record TickAckMensaje(
    int SchemaVersion,
    Guid MensajeId,
    Guid SesionSimulacionId,
    long Tick,
    DateTime InstanteVirtualUtc,
    string Estado,
    int ComandosPendientes,
    int Muestras,
    DateTime EnviadoUtc);

/// <summary>Sesión vigente dentro de sync/response: Python reanuda desde tickConfirmado + 1 y detiene las que no aparezcan.</summary>
public sealed record SesionInventario(
    Guid SesionSimulacionId,
    int HogarId,
    short Velocidad,
    DateTime InicioVirtualUtc,
    long Revision,
    long? TickConfirmado,
    IReadOnlyList<SensorInventario> DeviceSnapshots);
