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
    /// Opciones de deserialización del contrato: camelCase, fechas normalizadas a UTC y campos requeridos
    /// obligatorios (solo <c>recibidoVirtualSec</c> es opcional, como en el JSON Schema).
    /// </summary>
    public static JsonSerializerOptions JsonOptions { get; } = new(JsonSerializerDefaults.Web)
    {
        RespectRequiredConstructorParameters = true,
        Converters = { new UtcDateTimeConverter() },
    };

    private sealed class UtcDateTimeConverter : JsonConverter<DateTime>
    {
        public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            reader.GetDateTimeOffset().UtcDateTime;

        public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options) =>
            writer.WriteStringValue(DateTime.SpecifyKind(value.ToUniversalTime(), DateTimeKind.Utc));
    }
}
