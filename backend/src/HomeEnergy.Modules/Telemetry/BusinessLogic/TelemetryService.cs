using System.Globalization;
using HomeEnergy.Modules.Devices.Repositories;
using HomeEnergy.Modules.Telemetry.Models;
using HomeEnergy.Modules.Telemetry.Repositories;
using Microsoft.Extensions.Logging;

namespace HomeEnergy.Modules.Telemetry.BusinessLogic;

/// <summary>
/// Recepción y procesamiento de mediciones (RF-09): estructura, pertenencia del dispositivo al hogar, potencia no
/// negativa y descarte de duplicados por mensajeId. El evento a la PWA se emite después de persistir (XVI-B).
/// </summary>
public sealed class TelemetryService(
    IMedicionRepository mediciones,
    IDispositivoContextoRepository dispositivos,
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
        if (motivo is null)
        {
            var ctx = await dispositivos.ObtenerAsync(mensaje.DispositivoId, cancellationToken);
            motivo = ctx switch
            {
                null => "dispositivo inexistente",
                { Activo: false } => "dispositivo eliminado",
                _ when ctx.HogarId != mensaje.HogarId => "el dispositivo no pertenece al hogar indicado",
                _ => null,
            };
        }

        if (motivo is not null)
        {
            logger.LogWarning("Medición {MensajeId} descartada: {Motivo}", mensaje.MensajeId, motivo);
            return new ResultadoMedicion.Descartada(motivo);
        }

        var recibidoUtc = timeProvider.GetUtcNow().UtcDateTime;
        var (insertada, medicionId) = await mediciones.InsertarAsync(mensaje, recibidoUtc, cancellationToken);
        if (!insertada)
        {
            logger.LogInformation("Medición {MensajeId} duplicada: se ignora", mensaje.MensajeId);
            return new ResultadoMedicion.Duplicada();
        }

        // Las muestras de una sesión de simulación no deben mezclarse con el consumo normal del hogar. Hasta que
        // el incremento 2 agregue los grupos de simulación, se guardan pero no se notifican.
        if (mensaje.SesionSimulacionId is not null)
            return new ResultadoMedicion.Aceptada(medicionId!.Value);

        await notifier.ConsumoActualizadoAsync(
            mensaje.HogarId,
            new ConsumoActualizadoEvento(mensaje.DispositivoId, mensaje.PotenciaW, mensaje.InstanteUtc, ContextoNormal),
            cancellationToken);
        return new ResultadoMedicion.Aceptada(medicionId!.Value);
    }

    private static string? ValidarEstructura(string topicHogarId, string topicDispositivoId, MedicionMensaje m)
    {
        if (m.SchemaVersion != SchemaVersionSoportada) return $"schemaVersion {m.SchemaVersion} no soportada";
        if (m.MensajeId == Guid.Empty) return "mensajeId vacío";
        if (topicHogarId != m.HogarId.ToString(CultureInfo.InvariantCulture) ||
            topicDispositivoId != m.DispositivoId.ToString(CultureInfo.InvariantCulture))
            return "el tópico no coincide con el hogar o el dispositivo del mensaje";
        if (m.PotenciaW < 0) return "potencia negativa";
        if (m.PotenciaW > PotenciaMaximaW) return "potencia fuera de rango";
        return null;
    }
}
