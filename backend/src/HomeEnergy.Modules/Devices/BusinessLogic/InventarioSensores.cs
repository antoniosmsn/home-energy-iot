using HomeEnergy.Modules.Devices.Models;
using HomeEnergy.Modules.Devices.Repositories;
using HomeEnergy.Modules.Simulation.Models;
using HomeEnergy.Modules.Simulation.Repositories;
using HomeEnergy.Modules.Telemetry.BusinessLogic;
using HomeEnergy.Modules.Telemetry.Models;
using Microsoft.Extensions.Logging;

namespace HomeEnergy.Modules.Devices.BusinessLogic;

/// <summary>
/// Propagación del inventario al simulador (RF-32, RNF-15; XVI-G-3). Las operaciones se registran en la misma
/// transacción que el cambio (outbox) y aquí se publican: se reenvían cada 5 s hasta un acuse con la misma operación y
/// revisión, y a los 30 s sin acuse el sensor muestra error sin dejar de reintentar. Python pide la instantánea
/// completa al arrancar o reconectar (sync/request).
/// </summary>
public sealed partial class InventarioSensores(
    IOperacionSensorRepository operaciones,
    ISimulacionRepository simulaciones,
    ICanalSimulador canal,
    IConsumoNotifier notifier,
    TimeProvider timeProvider,
    ILogger<InventarioSensores> logger)
{
    public const int ReintentoSegundos = 5;
    public const int PlazoSegundos = 30;

    private static readonly HashSet<string> ResultadosAcuse = ["applied", "ignored", "error"];

    private DateTime Ahora => timeProvider.GetUtcNow().UtcDateTime;

    /// <summary>Vence las operaciones sin acuse y publica las que tocan; una publicación fallida se reintenta en el próximo ciclo.</summary>
    public async Task PublicarPendientesAsync(CancellationToken ct)
    {
        var ahora = Ahora;
        foreach (var c in await operaciones.VencerAsync(ahora, PlazoSegundos, ct))
        {
            LogVencida(logger, c.DispositivoId, c.Revision);
            await AvisarAsync(c.HogarId, new EstadoSensorEvento(c.DispositivoId, c.EstadoSensor, c.Revision, Contextos.Normal, c.DesdeUtc), ct);
        }

        foreach (var op in await operaciones.PorEnviarAsync(ahora, ReintentoSegundos, ct))
        {
            try
            {
                await canal.PublicarConfigAsync(new DeviceConfigMensaje(1, Guid.NewGuid(), op.OperacionId!.Value, op.HogarId, op.DispositivoId,
                    op.Revision, op.Accion, op.Config(), ahora), ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogPublicacionFallida(logger, op.DispositivoId, op.Revision, ex.Message);
            }
        }
    }

    /// <summary>Acuse de Python (devices/ack). Solo la base decide si es válido; un cambio de estado del sensor se avisa a la PWA.</summary>
    public async Task ProcesarAcuseAsync(DeviceAckMensaje acuse, CancellationToken ct)
    {
        if (acuse.SchemaVersion != 1 || acuse.OperacionId == Guid.Empty || !ResultadosAcuse.Contains(acuse.Resultado))
        {
            LogAcuseInvalido(logger, acuse.OperacionId, acuse.Resultado);
            return;
        }
        var error = acuse.Error is { Length: > 200 } e ? e[..200] : acuse.Error;
        var r = await operaciones.AcuseAsync(acuse.OperacionId, acuse.DispositivoId, acuse.Revision, acuse.Resultado, error, Ahora, ct);
        if (r.Resultado == "IGNORADO")
            LogAcuseIgnorado(logger, acuse.OperacionId, acuse.DispositivoId, acuse.Revision);
        if (r is { HogarId: { } hogarId, DispositivoId: { } dispositivoId, Revision: { } revision, EstadoSensor: { } estado, DesdeUtc: { } desde })
            await AvisarAsync(hogarId, new EstadoSensorEvento(dispositivoId, estado, revision, Contextos.Normal, desde), ct);
    }

    /// <summary>Responde la instantánea autorizada de los dispositivos vigentes y de las demostraciones vigentes con sus copias.</summary>
    public async Task ResponderSyncAsync(SyncRequestMensaje solicitud, CancellationToken ct)
    {
        if (solicitud.SchemaVersion != 1 || solicitud.SolicitudId == Guid.Empty)
        {
            LogSyncInvalido(logger, solicitud.SolicitudId);
            return;
        }
        var ahora = Ahora;
        var devices = (await operaciones.InventarioAsync(ct))
            .Select(d => new SensorInventario(d.HogarId, d.DispositivoId, d.Revision, d.Config()!))
            .ToList();
        var sesiones = new List<SesionInventario>();
        foreach (var s in await simulaciones.ActivasAsync(ct))
            sesiones.Add(new SesionInventario(s.Id, s.HogarId, s.Velocidad, s.InicioVirtualUtc, s.Revision, s.UltimoTickConfirmado,
                [.. (await simulaciones.DispositivosAsync(s.Id, ct)).Select(d => d.Snapshot())]));
        // La revisión del inventario identifica la instantánea: milisegundos UTC, creciente entre respuestas.
        var inventarioRevision = new DateTimeOffset(ahora).ToUnixTimeMilliseconds();
        await canal.PublicarInventarioAsync(new SyncResponseMensaje(1, Guid.NewGuid(), solicitud.SolicitudId, inventarioRevision, devices, sesiones, ahora), ct);
    }

    private async Task AvisarAsync(int hogarId, EstadoSensorEvento evento, CancellationToken ct)
    {
        try
        {
            await notifier.EstadoSensorCambiadoAsync(hogarId, null, evento, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogAvisoFallido(logger, ex, evento.DispositivoId);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Operación del dispositivo {DispositivoId} (revisión {Revision}) sin acuse en 30 s: el sensor queda en error y se sigue reintentando")]
    private static partial void LogVencida(ILogger logger, int dispositivoId, long revision);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No se pudo publicar la operación del dispositivo {DispositivoId} (revisión {Revision}); se reintenta en 5 s: {Motivo}")]
    private static partial void LogPublicacionFallida(ILogger logger, int dispositivoId, long revision, string motivo);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Acuse fuera del contrato descartado: operación {OperacionId}, resultado {Resultado}")]
    private static partial void LogAcuseInvalido(ILogger logger, Guid operacionId, string resultado);

    [LoggerMessage(Level = LogLevel.Information, Message = "Acuse sin efecto: operación {OperacionId}, dispositivo {DispositivoId}, revisión {Revision}")]
    private static partial void LogAcuseIgnorado(ILogger logger, Guid operacionId, int dispositivoId, long revision);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Solicitud de inventario fuera del contrato descartada: {SolicitudId}")]
    private static partial void LogSyncInvalido(ILogger logger, Guid solicitudId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No se pudo avisar el estado del sensor {DispositivoId} a la PWA")]
    private static partial void LogAvisoFallido(ILogger logger, Exception ex, int dispositivoId);
}
