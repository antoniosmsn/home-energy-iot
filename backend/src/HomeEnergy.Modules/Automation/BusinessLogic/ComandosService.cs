using HomeEnergy.Modules.Automation.Models;
using HomeEnergy.Modules.Automation.Repositories;
using HomeEnergy.Modules.Devices.BusinessLogic;
using HomeEnergy.Modules.Telemetry.BusinessLogic;
using HomeEnergy.Modules.Telemetry.Models;
using Microsoft.Extensions.Logging;

namespace HomeEnergy.Modules.Automation.BusinessLogic;

public abstract record ResultadoComando
{
    public sealed record Aceptado(ResultadoSolicitud Comando) : ResultadoComando;
    public sealed record NoEncontrado : ResultadoComando;
    /// <summary>422: el equipo no admite la acción. <see cref="Codigo"/> es el sufijo del tipo de problema.</summary>
    public sealed record Rechazado(string Codigo, string Mensaje) : ResultadoComando;
    /// <summary>409: la acción choca con el estado actual (otro pendiente, bloqueo sin confirmar, requestId repetido).</summary>
    public sealed record Conflicto(string Codigo, string Mensaje) : ResultadoComando;
}

/// <summary>
/// Comandos de encendido y apagado (RF-24, RF-31, RNF-08; XVI-G-4). El comando se registra antes de publicarse y se
/// reenvía con el mismo comandoId cada <see cref="ReintentoSegundos"/> hasta el acuse; a los 10 s reales sin acuse pasa a
/// sin respuesta y el equipo conserva su estado. El estado real lo informa el simulador en el acuse.
/// </summary>
public sealed partial class ComandosService(
    IComandoRepository comandos,
    ICanalSimulador canal,
    IConsumoNotifier notifier,
    TimeProvider timeProvider,
    ILogger<ComandosService> logger) : IPublicadorComandos
{
    public const int ReintentoSegundos = 2;

    private DateTime Ahora => timeProvider.GetUtcNow().UtcDateTime;

    public async Task<ResultadoComando> SolicitarAsync(int hogarId, int dispositivoId, SolicitudComando s, CancellationToken ct)
    {
        var r = await comandos.SolicitarAsync(Guid.NewGuid(), hogarId, dispositivoId, s, Ahora, ct);
        switch (r.Resultado)
        {
            case "CREADO":
                await AvisarAsync(hogarId, s.SesionSimulacionId, new ComandoEvento(r.ComandoId!.Value, dispositivoId, r.Accion!, r.Origen!, r.Estado!,
                    null, false, Contextos.De(s.SesionSimulacionId)), ct);
                await PublicarAsync(r.ComandoId.Value, ct);
                return new ResultadoComando.Aceptado(r);
            case "EXISTENTE":
                return new ResultadoComando.Aceptado(r);
            case "NO_CONTROLABLE":
                return new ResultadoComando.Rechazado("no-controlable", "El equipo no admite control remoto o no está habilitado.");
            case "PENDIENTE":
                return new ResultadoComando.Conflicto("comando-pendiente", "El equipo tiene otro comando pendiente de confirmación.");
            case "REQUIERE_CONFIRMACION":
                return new ResultadoComando.Conflicto("requiere-confirmacion",
                    "El equipo está bloqueado por superar su límite diario: confirme el desbloqueo para encenderlo.");
            case "CONFLICTO_SOLICITUD":
                return new ResultadoComando.Conflicto("solicitud-distinta", "El identificador de la solicitud ya se usó para otra acción.");
            default:
                return new ResultadoComando.NoEncontrado();
        }
    }

    /// <summary>Publica un comando recién creado sin esperar al ciclo del trabajador; si falla, el ciclo lo reintenta.</summary>
    public async Task PublicarAsync(Guid comandoId, CancellationToken ct)
    {
        foreach (var c in await comandos.PorEnviarAsync(Ahora, ReintentoSegundos, comandoId, ct))
            await EnviarAsync(c, ct);
    }

    /// <summary>Un ciclo del trabajador: vence los pendientes sin acuse y publica los que toca reenviar.</summary>
    public async Task PublicarPendientesAsync(CancellationToken ct)
    {
        var ahora = Ahora;
        foreach (var v in await comandos.VencerAsync(ahora, ct))
        {
            LogSinRespuesta(logger, v.ComandoId, v.DispositivoId);
            await AvisarAsync(v.HogarId, v.SesionSimulacionId, new ComandoEvento(v.ComandoId, v.DispositivoId, v.Accion, v.Origen, v.Estado,
                v.EstadoConfirmado, v.BloqueadoPorLimite, Contextos.De(v.SesionSimulacionId)), ct);
        }
        foreach (var c in await comandos.PorEnviarAsync(ahora, ReintentoSegundos, null, ct))
            await EnviarAsync(c, ct);
    }

    /// <summary>Acuse del simulador. Solo la base decide si vale (secuencia, contexto, duplicado); un cambio se avisa a la PWA.</summary>
    public async Task ProcesarAcuseAsync(CommandAckMensaje acuse, CancellationToken ct)
    {
        // Un applied debe traer el estado real que quedó: el backend no lo deduce de la acción.
        if (acuse.SchemaVersion != 1 || acuse.ComandoId == Guid.Empty || acuse.Resultado is not ("applied" or "error")
            || (acuse.Resultado == "applied" && acuse.EstadoConfirmado is null))
        {
            LogAcuseInvalido(logger, acuse.ComandoId, acuse.Resultado);
            return;
        }
        var error = acuse.Error is { Length: > 200 } e ? e[..200] : acuse.Error;
        var r = await comandos.AcuseAsync(acuse with { Error = error }, Ahora, ct);
        if (r.Resultado == "IGNORADO")
        {
            LogAcuseIgnorado(logger, acuse.ComandoId, acuse.Secuencia);
            return;
        }
        if (r.Resultado == "TARDIO")
            LogAcuseTardio(logger, acuse.ComandoId, acuse.Resultado);
        await AvisarAsync(r.HogarId!.Value, r.SesionSimulacionId, new ComandoEvento(r.ComandoId!.Value, r.DispositivoId!.Value, r.Accion!, r.Origen!,
            r.Estado!, r.EstadoConfirmado, r.BloqueadoPorLimite ?? false, Contextos.De(r.SesionSimulacionId)), ct);
    }

    private async Task EnviarAsync(ComandoPorEnviar c, CancellationToken ct)
    {
        try
        {
            await canal.PublicarComandoAsync(new DeviceCommandMensaje(1, Guid.NewGuid(), c.ComandoId, c.HogarId, c.DispositivoId, c.SesionSimulacionId,
                c.Revision, c.Secuencia, c.Accion, c.Origen, DateTime.SpecifyKind(c.ExpiraUtc, DateTimeKind.Utc), Ahora, c.Desbloqueo), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogPublicacionFallida(logger, c.ComandoId, ex.Message);
        }
    }

    private async Task AvisarAsync(int hogarId, Guid? sesion, ComandoEvento evento, CancellationToken ct)
    {
        try
        {
            await notifier.ComandoCambiadoAsync(hogarId, sesion, evento, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogAvisoFallido(logger, ex, evento.ComandoId);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Comando {ComandoId} del dispositivo {DispositivoId} sin acuse en 10 s: sin respuesta")]
    private static partial void LogSinRespuesta(ILogger logger, Guid comandoId, int dispositivoId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No se pudo publicar el comando {ComandoId}; se reintenta: {Motivo}")]
    private static partial void LogPublicacionFallida(ILogger logger, Guid comandoId, string motivo);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Acuse de comando fuera del contrato descartado: {ComandoId}, resultado {Resultado}")]
    private static partial void LogAcuseInvalido(ILogger logger, Guid comandoId, string resultado);

    [LoggerMessage(Level = LogLevel.Information, Message = "Acuse de comando sin efecto: {ComandoId}, secuencia {Secuencia}")]
    private static partial void LogAcuseIgnorado(ILogger logger, Guid comandoId, long secuencia);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Acuse tardío del comando {ComandoId} ({Resultado}): se adopta lo que informa el simulador")]
    private static partial void LogAcuseTardio(ILogger logger, Guid comandoId, string resultado);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No se pudo avisar a la PWA el comando {ComandoId}")]
    private static partial void LogAvisoFallido(ILogger logger, Exception ex, Guid comandoId);
}
