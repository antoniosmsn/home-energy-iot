using System.Text.Json;
using System.Text.Json.Serialization;

namespace HomeEnergy.Modules.Telemetry.Models;

/// <summary>
/// Payload MQTT de telemetría v1 (sección XVI-G-2; contracts/mqtt/telemetry.v1.schema.json).
/// Tópico: energy/v1/telemetry/{hogarId}/{dispositivoId}.
/// </summary>
public sealed record MedicionMensaje(
    int SchemaVersion,
    Guid MensajeId,
    int HogarId,
    int DispositivoId,
    Guid? SesionSimulacionId,
    long Revision,
    DateTime InstanteUtc,
    decimal PotenciaW,
    DateTime EnviadoUtc,
    double? RecibidoVirtualSec = null)
{
    /// <summary>
    /// Opciones de deserialización del contrato: camelCase, números estrictos, fechas UTC con sufijo Z y campos
    /// requeridos obligatorios (solo <c>recibidoVirtualSec</c> es opcional, como en el JSON Schema).
    /// </summary>
    public static JsonSerializerOptions JsonOptions { get; } = new(JsonSerializerDefaults.Web)
    {
        RespectRequiredConstructorParameters = true,
        NumberHandling = JsonNumberHandling.Strict,
        Converters = { new UtcDateTimeConverter() },
    };

    private sealed class UtcDateTimeConverter : JsonConverter<DateTime>
    {
        /// <summary>El contrato exige UTC con sufijo Z: una fecha sin zona se interpretaría con la hora del servidor.</summary>
        public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var texto = reader.GetString();
            if (texto is null || !texto.EndsWith('Z') ||
                !DateTimeOffset.TryParse(texto, System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.AssumeUniversal, out var valor))
                throw new JsonException($"La fecha '{texto}' debe estar en UTC con sufijo Z (ISO 8601).");
            return valor.UtcDateTime;
        }

        public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options) =>
            writer.WriteStringValue(DateTime.SpecifyKind(value.ToUniversalTime(), DateTimeKind.Utc));
    }
}
