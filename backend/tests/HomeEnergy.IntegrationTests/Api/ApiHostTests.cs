using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Dapper;
using HomeEnergy.IntegrationTests.Mqtt;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Data.SqlClient;
using MQTTnet;
using MQTTnet.Protocol;

namespace HomeEnergy.IntegrationTests.Api;

/// <summary>Arranque del backend, salud y flujo MQTT → SQL → SignalR autenticado del hogar demo (RF-09, RF-10, RF-15 parcial).</summary>
public sealed class ApiHostTests(SqlServerFixture sql)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record Salud(string Sql, string Mqtt, DateTime InstanteUtc);

    private sealed record Consumo(int DispositivoId, decimal PotenciaW, DateTime ActualizadoUtc, string Contexto);

    [Fact]
    public async Task Arranque_crea_la_base_aplica_migraciones_y_semilla_de_desarrollo()
    {
        var cs = await ApiFactory.NuevaBaseInexistenteAsync(sql);
        await using var api = new ApiFactory(cs, MosquittoTestBroker.FreePort());

        _ = api.CreateClient();

        await using var conn = new SqlConnection(cs);
        Assert.Equal(Directory.GetFiles(RepoPaths.Migrations, "*.sql").Length, await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.SchemaVersion"));
        Assert.Equal(1, await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM devices.Dispositivo WHERE DispositivoId = 1"));
    }

    [Fact]
    public async Task Health_con_sql_disponible_y_broker_caido_devuelve_200_sql_ok_mqtt_desconectado()
    {
        var cs = await ApiFactory.NuevaBaseInexistenteAsync(sql);
        await using var api = new ApiFactory(cs, MosquittoTestBroker.FreePort());
        var http = api.CreateClient();

        var resp = await http.GetAsync("/api/v1/health", Ct);

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var salud = await resp.Content.ReadFromJsonAsync<Salud>(JsonSerializerOptions.Web, Ct);
        Assert.Equal(("ok", "desconectado"), (salud!.Sql, salud.Mqtt));
        Assert.Equal(DateTimeKind.Utc, salud.InstanteUtc.Kind);
    }

    [Fact]
    public async Task Health_con_sql_caido_devuelve_503()
    {
        var cs = await ApiFactory.NuevaBaseInexistenteAsync(sql);
        await using var api = new ApiFactory(cs, MosquittoTestBroker.FreePort());
        var http = api.CreateClient();
        var nombre = new SqlConnectionStringBuilder(cs).InitialCatalog;
        SqlConnection.ClearAllPools();
        await using (var master = new SqlConnection(new SqlConnectionStringBuilder(cs) { InitialCatalog = "master" }.ConnectionString))
            await master.ExecuteAsync($"ALTER DATABASE [{nombre}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{nombre}];");

        var resp = await http.GetAsync("/api/v1/health", Ct);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, resp.StatusCode);
        var salud = await resp.Content.ReadFromJsonAsync<Salud>(JsonSerializerOptions.Web, Ct);
        Assert.Equal("error", salud!.Sql);
    }

    [Fact]
    public async Task Medicion_publicada_por_MQTT_se_guarda_y_llega_por_SignalR_ConsumptionUpdated()
    {
        await using var broker = new MosquittoTestBroker();
        await broker.StartAsync();
        var cs = await ApiFactory.NuevaBaseInexistenteAsync(sql);
        await using var api = new ApiFactory(cs, broker.Port);
        var http = api.CreateClient();

        // La cuenta demo de la semilla administra el hogar 1 (contraseña de desarrollo Seed:DemoPassword).
        var demo = await ApiSesion.EntrarAsync(api, "demo@local.test", ApiFactory.DemoContrasena);
        var token = demo.DefaultRequestHeaders.Authorization!.Parameter;
        var hub = new HubConnectionBuilder()
            .WithUrl(new Uri(api.Server.BaseAddress, "/hubs/energy"), o =>
            {
                o.HttpMessageHandlerFactory = _ => api.Server.CreateHandler();
                o.AccessTokenProvider = () => Task.FromResult<string?>(token);
            })
            .Build();
        var recibido = new TaskCompletionSource<Consumo>(TaskCreationOptions.RunContinuationsAsynchronously);
        hub.On<Consumo>("ConsumptionUpdated", c => recibido.TrySetResult(c));
        await hub.StartAsync(Ct);
        try
        {
            await EsperarMqttConectadoAsync(http);
            var id = Guid.NewGuid();
            await PublicarAsync(broker.Port, id, potenciaW: 1234.5m);

            var consumo = await recibido.Task.WaitAsync(TimeSpan.FromSeconds(15), Ct);

            Assert.Equal(new Consumo(1, 1234.5m, new DateTime(2026, 12, 7, 18, 0, 0, DateTimeKind.Utc), "normal"), consumo);
            await using var conn = new SqlConnection(cs);
            Assert.Equal(1, await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM telemetry.Medicion WHERE MensajeId = @id", new { id }));
        }
        finally
        {
            await hub.DisposeAsync();
        }
    }

    private static async Task EsperarMqttConectadoAsync(HttpClient http)
    {
        var fin = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < fin)
        {
            var salud = await http.GetFromJsonAsync<Salud>("/api/v1/health", JsonSerializerOptions.Web);
            if (salud!.Mqtt == "conectado") return;
            await Task.Delay(200);
        }
        throw new TimeoutException("El backend no se conectó al broker MQTT.");
    }

    private static async Task PublicarAsync(int port, Guid mensajeId, decimal potenciaW)
    {
        var payload = JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            mensajeId,
            hogarId = 1,
            dispositivoId = 1,
            sesionSimulacionId = (Guid?)null,
            revision = 1,
            instanteUtc = "2026-12-07T18:00:00Z",
            potenciaW,
            enviadoUtc = "2026-12-07T18:00:00Z",
        });
        using var client = new MqttClientFactory().CreateMqttClient();
        await client.ConnectAsync(new MqttClientOptionsBuilder().WithTcpServer("localhost", port)
            .WithProtocolVersion(MQTTnet.Formatter.MqttProtocolVersion.V500).Build());
        await client.PublishAsync(new MqttApplicationMessageBuilder().WithTopic("energy/v1/telemetry/1/1")
            .WithPayload(Encoding.UTF8.GetBytes(payload)).WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce).Build());
        await client.DisconnectAsync();
    }
}
