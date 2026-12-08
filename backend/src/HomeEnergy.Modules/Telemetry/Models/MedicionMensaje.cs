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
    double? RecibidoVirtualSec,
    decimal PotenciaW,
    DateTime EnviadoUtc)
{
    /// <summary>Opciones de deserialización del contrato: camelCase y fechas normalizadas a UTC.</summary>
    public static JsonSerializerOptions JsonOptions { get; } = new(JsonSerializerDefaults.Web)
    {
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
