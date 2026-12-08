using System.Globalization;
using HomeEnergy.Modules.Alerts.Models;
using HomeEnergy.Modules.Alerts.Repositories;
using HomeEnergy.Modules.Audit.Repositories;
using HomeEnergy.Modules.Automation.BusinessLogic;
using HomeEnergy.Modules.Automation.Models;
using HomeEnergy.Modules.Telemetry.Models;
using HomeEnergy.Modules.Telemetry.Repositories;
using Microsoft.Extensions.Logging;

namespace HomeEnergy.Modules.Telemetry.BusinessLogic;

/// <summary>
/// Recepción y procesamiento de mediciones (RF-09, RF-10). Aquí se valida la estructura del mensaje; la pertenencia,
/// el contexto, la revisión, la deduplicación y la integración energética las resuelve el SP en una transacción. Los
/// descartes quedan en la bitácora (CP-04) y el evento a la PWA se emite después de persistir (XVI-B).
/// </summary>
public sealed class TelemetryService(
    IMedicionRepository mediciones,
    IBitacoraRepository bitacora,
    IConsumoNotifier notifier,
    TimeProvider timeProvider,
    ILogger<TelemetryService> logger,
    Simulation.BusinessLogic.AvisosSimulacion avisos,
    IAlertaRepository alertas,
    IPublicadorComandos publicador) : ITelemetryService
{
    public const int SchemaVersionSoportada = 1;
    public const decimal PotenciaMaximaW = 999_999.99m;

    public async Task<ResultadoMedicion> ProcesarAsync(
        string topicHogarId, string topicDispositivoId, MedicionMensaje mensaje, CancellationToken cancellationToken)
    {
        var motivo = ValidarEstructura(topicHogarId, topicDispositivoId, mensaje);
        if (motivo is not null)
            return await DescartarAsync(mensaje, motivo, cancellationToken);

        var recibidoUtc = timeProvider.GetUtcNow().UtcDateTime;
        var registro = await mediciones.RegistrarAsync(mensaje, recibidoUtc, cancellationToken);
        switch (registro.Resultado)
        {
            case "DUPLICADA":
                logger.LogInformation("Medición {MensajeId} duplicada: se ignora", mensaje.MensajeId);
                return new ResultadoMedicion.Duplicada();
            case "RECHAZADA":
                return await DescartarAsync(mensaje, registro.Motivo ?? "rechazada", cancellationToken);
        }

        // SignalR es un aviso, no la fuente de verdad: si un envío falla se registra y se intenta el siguiente; la PWA
        // repone el estado por REST al reconectar (RF-15). Cada contexto avisa solo a su grupo: el normal o el de su sesión.
        // Una demostración acelerada avisa un resumen por dispositivo como máximo cada 5 s reales (XVI-F-6).
        if (mensaje.SesionSimulacionId is not { } sesion
            || avisos.Corresponde($"consumo:{mensaje.DispositivoId.ToString(CultureInfo.InvariantCulture)}", sesion, recibidoUtc))
            await AvisarAsync(() => notifier.ConsumoActualizadoAsync(mensaje.HogarId, mensaje.SesionSimulacionId,
                new ConsumoActualizadoEvento(mensaje.DispositivoId, mensaje.PotenciaW, registro.ConsumoHoyKWh, mensaje.InstanteUtc,
                    Contextos.De(mensaje.SesionSimulacionId)),
                cancellationToken), mensaje.MensajeId);
        if (registro.CambioAActivo)
            await AvisarAsync(() => notifier.EstadoSensorCambiadoAsync(mensaje.HogarId, mensaje.SesionSimulacionId,
                new EstadoSensorEvento(mensaje.DispositivoId, "activo", registro.Revision, Contextos.De(mensaje.SesionSimulacionId), recibidoUtc),
                cancellationToken), mensaje.MensajeId);
        // La alerta ya quedó guardada en la misma transacción que la muestra: el aviso sale enseguida (RNF-07, CP-13).
        if (registro.AlertaId is { } alertaId)
            await AvisarAsync(async () =>
            {
                if (await alertas.ObtenerAsync(mensaje.HogarId, alertaId, cancellationToken) is { } alerta)
                    await notifier.AlertaCreadaAsync(mensaje.HogarId, mensaje.SesionSimulacionId,
                        AlertaEvento.De(alerta, Contextos.De(mensaje.SesionSimulacionId)), cancellationToken);
            }, mensaje.MensajeId);
        // El apagado por límite (RF-25) ya está en el outbox: se avisa pendiente y se publica sin esperar al trabajador.
        if (registro.ComandoId is { } comandoId)
        {
            await AvisarAsync(() => notifier.ComandoCambiadoAsync(mensaje.HogarId, mensaje.SesionSimulacionId,
                new ComandoEvento(comandoId, mensaje.DispositivoId, Acciones.Apagar, "limite", "pendiente", null, false,
                    Contextos.De(mensaje.SesionSimulacionId)), cancellationToken), mensaje.MensajeId);
            await AvisarAsync(() => publicador.PublicarAsync(comandoId, cancellationToken), mensaje.MensajeId);
        }
        return new ResultadoMedicion.Aceptada(registro.MedicionId!.Value);
    }

    private async Task AvisarAsync(Func<Task> aviso, Guid mensajeId)
    {
        try
        {
            await aviso();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "No se pudo avisar a la PWA la medición {MensajeId}", mensajeId);
        }
    }

    private async Task<ResultadoMedicion> DescartarAsync(MedicionMensaje mensaje, string motivo, CancellationToken ct)
    {
        logger.LogWarning("Medición {MensajeId} descartada: {Motivo}", mensaje.MensajeId, motivo);
        // Sin datos personales: identificadores técnicos y el motivo.
        await bitacora.RegistrarAsync(null, "MEDICION_DESCARTADA", "mqtt",
            Recortar($"DispositivoId={mensaje.DispositivoId} MensajeId={mensaje.MensajeId} Motivo={motivo}"), ct);
        return new ResultadoMedicion.Descartada(motivo);
    }

    private static string Recortar(string texto) => texto.Length <= 400 ? texto : texto[..400];

    private static string? ValidarEstructura(string topicHogarId, string topicDispositivoId, MedicionMensaje m)
    {
        if (m.SchemaVersion != SchemaVersionSoportada) return $"schemaVersion {m.SchemaVersion} no soportada";
        if (m.MensajeId == Guid.Empty) return "mensajeId vacío";
        if (topicHogarId != m.HogarId.ToString(CultureInfo.InvariantCulture) ||
            topicDispositivoId != m.DispositivoId.ToString(CultureInfo.InvariantCulture))
            return "el tópico no coincide con el hogar o el dispositivo del mensaje";
        if (m.PotenciaW < 0) return "potencia negativa";
        if (m.PotenciaW > PotenciaMaximaW) return "potencia fuera de rango";
        // La base guarda W con dos decimales: una potencia más precisa no se redondea en silencio.
        if (decimal.Round(m.PotenciaW, 2) != m.PotenciaW) return "potencia con más de dos decimales";
        if (m.Revision < 1) return "revisión inválida";
        return null;
    }
}
