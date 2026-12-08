using HomeEnergy.Modules.Devices.BusinessLogic;
using HomeEnergy.Modules.Simulation.Models;
using HomeEnergy.Modules.Simulation.Repositories;
using Microsoft.Extensions.Logging;

namespace HomeEnergy.Modules.Simulation.BusinessLogic;

/// <summary>
/// Coordinación de las demostraciones con Python (RF-35, RNF-16; XVI-G-5). Las órdenes start/stop salen del outbox y se
/// reenvían cada 5 s hasta su acuse. Contrapresión (H-020): Python declara en cada tick-ack cuántas muestras publicó; la
/// base confirma el paso cuando las integró y aquí se publica <c>avance</c> con el último paso confirmado, que además se
/// repite cada segundo como señal de vida. Sin actividad de Python en 30 s la sesión queda interrumpida.
/// </summary>
public sealed partial class CoordinadorSimulaciones(
    ISimulacionRepository simulaciones,
    ICanalSimulador canal,
    INotificadorSimulacion notificador,
    AvisosSimulacion avisos,
    TimeProvider timeProvider,
    ILogger<CoordinadorSimulaciones> logger)
{
    public const int ReintentoSegundos = 5;
    public const int PlazoSegundos = 30;
    public const int MaximoMuestrasPorPaso = 6;

    private static readonly HashSet<string> ResultadosAcuse = ["applied", "ignored", "error"];

    private DateTime Ahora => timeProvider.GetUtcNow().UtcDateTime;

    /// <summary>Trabajo de cada segundo: avance de la base, órdenes por enviar y señal de vida de las sesiones vigentes.</summary>
    public async Task TrabajarAsync(CancellationToken ct)
    {
        var ahora = Ahora;
        foreach (var p in await simulaciones.AvanzarAsync(ahora, PlazoSegundos, ct))
            await AvisarAsync(p, ahora, ct);

        foreach (var op in await simulaciones.PorEnviarAsync(ahora, ReintentoSegundos, ct))
        {
            try
            {
                var copias = op.Accion == "start"
                    ? [.. (await simulaciones.DispositivosAsync(op.SesionSimulacionId, ct)).Select(d => d.Snapshot())]
                    : Array.Empty<Devices.Models.SensorInventario>();
                await canal.PublicarSimulacionAsync(new SimulationConfigMensaje(1, Guid.NewGuid(), op.OperacionId, op.SesionSimulacionId,
                    op.HogarId, op.Accion, op.Velocidad, op.InicioVirtualUtc, copias, op.Revision, op.UltimoTickConfirmado, ahora), ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogPublicacionFallida(logger, op.Accion, op.SesionSimulacionId, ex.Message);
            }
        }

        foreach (var s in await simulaciones.ActivasAsync(ct))
            if (s.UltimoTickConfirmado is { } tick)
                await PublicarAvanceAsync(s.Id, s.HogarId, s.Velocidad, s.InicioVirtualUtc, s.Revision, tick, ahora, ct);
    }

    /// <summary>Python declaró un paso; si con él la base confirmó pasos, se publica el avance de inmediato.</summary>
    public async Task ProcesarTickAckAsync(TickAckMensaje m, CancellationToken ct)
    {
        if (m.SchemaVersion != 1 || m.SesionSimulacionId == Guid.Empty || m.Tick < 0 || m.Muestras is < 0 or > MaximoMuestrasPorPaso)
        {
            LogTickInvalido(logger, m.SesionSimulacionId, m.Tick);
            return;
        }
        var ahora = Ahora;
        var p = await simulaciones.TickAckAsync(m.SesionSimulacionId, m.Tick, m.InstanteVirtualUtc, m.Muestras, ahora, ct);
        if (p is not { Resultado: "OK", HogarId: { } hogarId, UltimoTickConfirmado: { } tick })
            return;
        await PublicarAvanceAsync(m.SesionSimulacionId, hogarId, null, null, null, tick, ahora, ct);
        await AvisarAsync(p, ahora, ct);
    }

    /// <summary>Acuse de Python a start/stop. Solo la base decide si es válido; el estado resultante se avisa a la PWA.</summary>
    public async Task ProcesarAcuseAsync(SimulationAckMensaje acuse, CancellationToken ct)
    {
        if (acuse.SchemaVersion != 1 || acuse.OperacionId == Guid.Empty || !ResultadosAcuse.Contains(acuse.Resultado))
        {
            LogAcuseInvalido(logger, acuse.OperacionId, acuse.Resultado);
            return;
        }
        var ahora = Ahora;
        var r = await simulaciones.AcuseAsync(acuse.OperacionId, acuse.SesionSimulacionId, acuse.Resultado, ahora, ct);
        if (r.Resultado == "RECHAZADA")
            LogStartRechazado(logger, acuse.SesionSimulacionId, acuse.Error);
        if (r is { Resultado: not "IGNORADO", HogarId: { } hogarId } && await simulaciones.ObtenerAsync(hogarId, acuse.SesionSimulacionId, ct) is { } s)
            await AvisarAsync(new ProgresoSimulacion("OK", s.Id, s.HogarId, s.Estado, s.UltimoTickConfirmado, s.InstanteVirtualUtc, s.VelocidadEfectiva), ahora, ct);
    }

    private async Task PublicarAvanceAsync(Guid sesion, int hogarId, short? velocidad, DateTime? inicio, long? revision, long tick, DateTime ahora, CancellationToken ct)
    {
        var id = Guid.NewGuid();
        try
        {
            await canal.PublicarSimulacionAsync(new SimulationConfigMensaje(1, id, id, sesion, hogarId, "avance", velocidad, inicio, [],
                revision, tick, ahora), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogPublicacionFallida(logger, "avance", sesion, ex.Message);
        }
    }

    /// <summary>Un cambio de estado se avisa siempre; el progreso de una sesión activa, como máximo cada 5 s.</summary>
    private async Task AvisarAsync(ProgresoSimulacion p, DateTime ahora, CancellationToken ct)
    {
        if (p is not { SesionSimulacionId: { } sesion, HogarId: { } hogarId, Estado: { } estado })
            return;
        if (estado == "activa" && !avisos.Corresponde("estado", sesion, ahora))
            return;
        if (estado is "cerrada" or "interrumpida")
            avisos.Olvidar(sesion);
        try
        {
            await notificador.EstadoSimulacionAsync(hogarId,
                new EstadoSimulacionEvento(sesion, estado, p.VelocidadEfectiva, p.InstanteVirtualUtc, p.UltimoTickConfirmado, ahora), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogAvisoFallido(logger, ex, sesion);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "No se pudo publicar {Accion} de la sesión {Sesion}; se reintenta: {Motivo}")]
    private static partial void LogPublicacionFallida(ILogger logger, string accion, Guid sesion, string motivo);

    [LoggerMessage(Level = LogLevel.Warning, Message = "tick-ack fuera del contrato descartado: sesión {Sesion}, paso {Tick}")]
    private static partial void LogTickInvalido(ILogger logger, Guid sesion, long tick);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Acuse de simulación fuera del contrato descartado: operación {OperacionId}, resultado {Resultado}")]
    private static partial void LogAcuseInvalido(ILogger logger, Guid operacionId, string resultado);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Python no pudo iniciar la sesión {Sesion}: queda interrumpida ({Error})")]
    private static partial void LogStartRechazado(ILogger logger, Guid sesion, string? error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No se pudo avisar el estado de la sesión {Sesion} a la PWA")]
    private static partial void LogAvisoFallido(ILogger logger, Exception ex, Guid sesion);
}
