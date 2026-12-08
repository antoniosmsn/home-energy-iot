using System.Text.Json;
using HomeEnergy.Modules.Telemetry.Models;

namespace HomeEnergy.UnitTests.Telemetry;

/// <summary>El backend entiende el ejemplo del contrato MQTT que también valida el simulador (contracts/mqtt).</summary>
public sealed class MedicionMensajeContractTests
{
    private static string Ejemplo()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "contracts", "mqtt", "examples", "telemetry.v1.json");
            if (File.Exists(path))
                return File.ReadAllText(path);
        }
        throw new InvalidOperationException("No se encontró contracts/mqtt/examples/telemetry.v1.json");
    }

    [Fact]
    public void Ejemplo_del_contrato_se_deserializa_con_las_opciones_del_backend()
    {
        var m = JsonSerializer.Deserialize<MedicionMensaje>(Ejemplo(), MedicionMensaje.JsonOptions);

        Assert.NotNull(m);
        Assert.Equal(1, m.SchemaVersion);
        Assert.Equal(Guid.Parse("3f2b8c1e-5a4d-4e6f-9b7a-1c2d3e4f5a6b"), m.MensajeId);
        Assert.Equal((1, 1), (m.HogarId, m.DispositivoId));
        Assert.Null(m.SesionSimulacionId);
        Assert.Equal(1000m, m.PotenciaW);
        Assert.Equal(new DateTime(2026, 12, 7, 18, 0, 0, DateTimeKind.Utc), m.InstanteUtc);
        Assert.Equal(DateTimeKind.Utc, m.InstanteUtc.Kind);
    }

    [Theory]
    [InlineData("mensajeId")]
    [InlineData("potenciaW")]
    [InlineData("instanteUtc")]
    [InlineData("sesionSimulacionId")]
    public void Payload_sin_un_campo_requerido_del_contrato_se_rechaza(string campo)
    {
        var nodo = System.Text.Json.Nodes.JsonNode.Parse(Ejemplo())!.AsObject();
        nodo.Remove(campo);

        Assert.ThrowsAny<JsonException>(() => JsonSerializer.Deserialize<MedicionMensaje>(nodo.ToJsonString(), MedicionMensaje.JsonOptions));
    }

    [Fact]
    public void RecibidoVirtualSec_es_opcional()
    {
        var nodo = System.Text.Json.Nodes.JsonNode.Parse(Ejemplo())!.AsObject();
        nodo.Remove("recibidoVirtualSec");

        var m = JsonSerializer.Deserialize<MedicionMensaje>(nodo.ToJsonString(), MedicionMensaje.JsonOptions);

        Assert.Null(m!.RecibidoVirtualSec);
    }

    [Theory]
    [InlineData("instanteUtc", "2026-12-07T18:00:00")]
    [InlineData("instanteUtc", "2026-12-07T12:00:00-06:00")]
    [InlineData("enviadoUtc", "2026-12-07T18:00:00")]
    public void Fecha_que_no_termina_en_Z_se_rechaza(string campo, string valor)
    {
        var nodo = System.Text.Json.Nodes.JsonNode.Parse(Ejemplo())!.AsObject();
        nodo[campo] = valor;

        Assert.ThrowsAny<JsonException>(() => JsonSerializer.Deserialize<MedicionMensaje>(nodo.ToJsonString(), MedicionMensaje.JsonOptions));
    }

    [Theory]
    [InlineData("potenciaW", "500")]
    [InlineData("schemaVersion", "1")]
    public void Numero_enviado_como_texto_se_rechaza(string campo, string valor)
    {
        var nodo = System.Text.Json.Nodes.JsonNode.Parse(Ejemplo())!.AsObject();
        nodo[campo] = valor;

        Assert.ThrowsAny<JsonException>(() => JsonSerializer.Deserialize<MedicionMensaje>(nodo.ToJsonString(), MedicionMensaje.JsonOptions));
    }
}
