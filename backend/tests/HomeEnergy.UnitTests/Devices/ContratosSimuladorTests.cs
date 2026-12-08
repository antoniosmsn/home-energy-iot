using System.Text.Json;
using System.Text.Json.Nodes;
using HomeEnergy.Modules.Automation.Models;
using HomeEnergy.Modules.Devices.Models;
using HomeEnergy.Modules.Simulation.Models;
using HomeEnergy.Modules.Telemetry.Models;

namespace HomeEnergy.UnitTests.Devices;

/// <summary>
/// Los mensajes de aprovisionamiento, sincronización y estado coinciden con contracts/mqtt (XVI-G-3, XVI-G-5): el
/// backend entiende los ejemplos que publica Python y lo que publica tiene exactamente los campos de cada esquema.
/// </summary>
public sealed class ContratosSimuladorTests
{
    private static string Contrato(string relativo)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "contracts", "mqtt", relativo);
            if (File.Exists(path))
                return File.ReadAllText(path);
        }
        throw new InvalidOperationException($"No se encontró contracts/mqtt/{relativo}");
    }

    private static JsonObject Esquema(string archivo, string? def = null)
    {
        var raiz = JsonNode.Parse(Contrato(archivo))!.AsObject();
        return def is null ? raiz : raiz["$defs"]![def]!.AsObject();
    }

    private static string[] Propiedades(JsonObject esquema) => [.. esquema["properties"]!.AsObject().Select(p => p.Key).Order()];

    private static string[] Requeridas(JsonObject esquema) => [.. esquema["required"]!.AsArray().Select(r => r!.GetValue<string>()).Order()];

    private static string[] Claves(object mensaje) =>
        [.. JsonSerializer.SerializeToNode(mensaje, MedicionMensaje.JsonOptions)!.AsObject().Select(p => p.Key).Order()];

    private static readonly ConfigSensor Config = new(47m, 10m, ["19:00-23:00"], "normal", null, false, false);
    private static readonly DateTime Instante = new(2026, 12, 8, 18, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Config_publicado_tiene_los_campos_del_esquema_y_su_config_tambien()
    {
        var mensaje = new DeviceConfigMensaje(1, Guid.NewGuid(), Guid.NewGuid(), 1, 1, 2, "upsert", Config, Instante);

        Assert.Equal(Requeridas(Esquema("devices-config.v1.schema.json")), Claves(mensaje));
        Assert.Equal(Propiedades(Esquema("devices-config.v1.schema.json", "config")), Claves(Config));
        Assert.EndsWith("Z\"", JsonSerializer.Serialize(Instante, MedicionMensaje.JsonOptions));
    }

    [Fact]
    public void Sync_response_publicado_tiene_los_campos_del_esquema()
    {
        var mensaje = new SyncResponseMensaje(1, Guid.NewGuid(), Guid.NewGuid(), 1, [new SensorInventario(1, 1, 2, Config)], [], Instante);
        var esquema = Esquema("devices-sync.v1.schema.json", "response");

        Assert.Equal(Requeridas(esquema), Claves(mensaje));
        Assert.Equal(Requeridas(Esquema("devices-sync.v1.schema.json", "sensor")), Claves(mensaje.Devices[0]));
    }

    [Fact]
    public void Sync_response_con_sesiones_activas_tiene_los_campos_del_esquema()
    {
        var sesion = new SesionInventario(Guid.NewGuid(), 1, 60, Instante, 1, 4, [new SensorInventario(1, 1, 1, Config)]);
        var mensaje = new SyncResponseMensaje(1, Guid.NewGuid(), Guid.NewGuid(), 1, [], [sesion], Instante);

        Assert.Equal(Requeridas(Esquema("devices-sync.v1.schema.json", "simulacion")), Claves(sesion));
        Assert.Contains("\"activeSimulations\":[{", System.Text.Json.JsonSerializer.Serialize(mensaje, MedicionMensaje.JsonOptions));
    }

    [Fact]
    public void Orden_de_simulacion_publicada_tiene_los_campos_del_esquema()
    {
        var mensaje = new SimulationConfigMensaje(1, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 1, "start", 360, Instante,
            [new SensorInventario(1, 1, 1, Config)], 1, null, Instante);

        Assert.Equal(Requeridas(Esquema("simulations-config.v1.schema.json")), Claves(mensaje));
        Assert.Contains("\"tickConfirmado\":null", JsonSerializer.Serialize(mensaje, MedicionMensaje.JsonOptions));
    }

    [Fact]
    public void Ejemplos_de_simulacion_de_Python_se_deserializan()
    {
        var acuse = JsonSerializer.Deserialize<SimulationAckMensaje>(Contrato("examples/simulations-ack.v1.json"), MedicionMensaje.JsonOptions)!;
        var tick = JsonSerializer.Deserialize<TickAckMensaje>(Contrato("examples/simulations-tick-ack.v1.json"), MedicionMensaje.JsonOptions)!;

        Assert.Equal(("applied", Guid.Parse("2d3e4f50-6172-4839-a4b5-c6d7e8f90112")), (acuse.Resultado, acuse.SesionSimulacionId));
        Assert.Equal((12L, 2, new DateTime(2026, 12, 7, 6, 1, 0, DateTimeKind.Utc)), (tick.Tick, tick.Muestras, tick.InstanteVirtualUtc));
        Assert.Equal(Requeridas(Esquema("simulations-tick-ack.v1.schema.json")), Claves(tick));
    }

    [Fact]
    public void Ejemplos_de_Python_se_deserializan_con_las_opciones_del_backend()
    {
        var acuse = JsonSerializer.Deserialize<DeviceAckMensaje>(Contrato("examples/devices-ack.v1.json"), MedicionMensaje.JsonOptions)!;
        var sync = JsonSerializer.Deserialize<SyncRequestMensaje>(Contrato("examples/devices-sync-request.v1.json"), MedicionMensaje.JsonOptions)!;
        var estado = JsonSerializer.Deserialize<SimulatorStatusMensaje>(Contrato("examples/simulator-status.v1.json"), MedicionMensaje.JsonOptions)!;
        var config = JsonSerializer.Deserialize<DeviceConfigMensaje>(Contrato("examples/devices-config.v1.json"), MedicionMensaje.JsonOptions)!;

        Assert.Equal((1, 2L, "applied", (string?)null), (acuse.DispositivoId, acuse.Revision, acuse.Resultado, acuse.Error));
        Assert.Equal(Guid.Parse("9f8e7d6c-5b4a-4392-8170-6f5e4d3c2b1a"), sync.SolicitudId);
        Assert.Equal((3, "online", DateTimeKind.Utc), (estado.InstanciasActivas, estado.Estado, estado.EnviadoUtc.Kind));
        Assert.Equal(["19:00-23:00"], config.Config!.PeriodosUso);
    }

    [Fact]
    public void Ack_sin_operacionId_se_rechaza()
    {
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<DeviceAckMensaje>(
            """{"schemaVersion":1,"mensajeId":"5a6b7c8d-9e0f-4a1b-8c2d-3e4f5a6b7c8d","dispositivoId":1,"revision":2,"resultado":"applied","enviadoUtc":"2026-12-08T18:00:00Z"}""",
            MedicionMensaje.JsonOptions));
    }

    [Fact]
    public void Orden_de_encendido_publicada_tiene_los_campos_del_esquema()
    {
        var mensaje = new DeviceCommandMensaje(1, Guid.NewGuid(), Guid.NewGuid(), 1, 7, null, 2, 3, "apagar", "manual", Instante.AddSeconds(10), Instante, false);

        Assert.Equal(Requeridas(Esquema("devices-command.v1.schema.json")), Claves(mensaje));
        Assert.Contains("\"sesionSimulacionId\":null", JsonSerializer.Serialize(mensaje, MedicionMensaje.JsonOptions));
    }

    [Fact]
    public void Acuse_de_orden_de_Python_se_deserializa()
    {
        var acuse = JsonSerializer.Deserialize<CommandAckMensaje>(Contrato("examples/devices-command-ack.v1.json"), MedicionMensaje.JsonOptions)!;

        Assert.Equal((Guid.Parse("7f8a3c51-1b22-4f0e-9a4c-0d3e2b1a5c66"), 7, 3L, "applied", (bool?)false, (Guid?)null),
            (acuse.ComandoId, acuse.DispositivoId, acuse.Secuencia, acuse.Resultado, acuse.EstadoConfirmado, acuse.SesionSimulacionId));
        Assert.Equal(Requeridas(Esquema("devices-command-ack.v1.schema.json")), Claves(acuse with { Error = null }).Where(k => k != "error").ToArray());
    }
}
