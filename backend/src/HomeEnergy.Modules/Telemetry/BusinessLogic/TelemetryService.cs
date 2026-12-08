using System.Globalization;
using HomeEnergy.Modules.Audit.Repositories;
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
    ILogger<TelemetryService> logger) : ITelemetryService
{
    public const int SchemaVersionSoportada = 1;
    public const decimal PotenciaMaximaW = 999_999.99m;
    private const string ContextoNormal = "normal";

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

        // Las muestras de una demostración van al grupo de su sesión (tarea 6), nunca al consumo normal del hogar.
        if (mensaje.SesionSimulacionId is null)
            await notifier.ConsumoActualizadoAsync(
                mensaje.HogarId,
                new ConsumoActualizadoEvento(mensaje.DispositivoId, mensaje.PotenciaW, registro.ConsumoHoyKWh, mensaje.InstanteUtc, ContextoNormal),
                cancellationToken);
        return new ResultadoMedicion.Aceptada(registro.MedicionId!.Value);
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
