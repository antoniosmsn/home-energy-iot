using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Dapper;
using HomeEnergy.IntegrationTests.Mqtt;
using Microsoft.Data.SqlClient;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using MQTTnet;
using MQTTnet.Protocol;

namespace HomeEnergy.IntegrationTests.Api;

/// <summary>Hub autenticado: hogar desde el token y cierre al revocar la sesión (RNF-02, RNF-06; CP-18, CP-22 parcial).</summary>
public sealed class EnergyHubTests(SqlServerFixture sql)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record Consumo(int DispositivoId, decimal PotenciaW, DateTime ActualizadoUtc, string Contexto);

    private sealed record Dispositivo(int DispositivoId);

    private sealed record Hogar(int HogarId);

    private static HubConnection Hub(ApiFactory api, string? token) =>
        new HubConnectionBuilder()
            .WithUrl(new Uri(api.Server.BaseAddress, "/hubs/energy"), o =>
            {
                o.HttpMessageHandlerFactory = _ => api.Server.CreateHandler();
                if (token is not null)
                    o.AccessTokenProvider = () => Task.FromResult<string?>(token);
            })
            .Build();

    private static string Token(HttpClient http) => http.DefaultRequestHeaders.Authorization!.Parameter!;

    private static async Task<TaskCompletionSource> CerradaAsync(HubConnection hub)
    {
        var cerrada = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        hub.Closed += _ => { cerrada.TrySetResult(); return Task.CompletedTask; };
        await hub.StartAsync(Ct);
        return cerrada;
    }

    [Fact]
    public async Task Sin_token_el_hub_rechaza_la_conexion()
    {
        await using var api = new ApiFactory(await ApiFactory.NuevaBaseInexistenteAsync(sql), MosquittoTestBroker.FreePort());
        await using var hub = Hub(api, null);

        var ex = await Assert.ThrowsAnyAsync<Exception>(() => hub.StartAsync(Ct));

        Assert.Contains("401", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task El_token_por_consulta_solo_se_acepta_en_la_ruta_del_hub()
    {
        await using var api = new ApiFactory(await ApiFactory.NuevaBaseInexistenteAsync(sql), MosquittoTestBroker.FreePort());
        var token = Token(await ApiSesion.RegistrarYEntrarAsync(api, "ana@example.com"));
        var anonimo = api.CreateHttpsClient();

        var negotiate = await anonimo.PostAsync($"/hubs/energy/negotiate?negotiateVersion=1&access_token={token}", null, Ct);
        var me = await anonimo.GetAsync($"/api/v1/me?access_token={token}", Ct);

        Assert.Equal(HttpStatusCode.OK, negotiate.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
    }

    [Fact]
    public async Task El_administrador_no_puede_conectarse_al_hub_de_consumos()
    {
        await using var api = new ApiFactory(await ApiFactory.NuevaBaseInexistenteAsync(sql), MosquittoTestBroker.FreePort());
        await using var hub = Hub(api, Token(await ApiSesion.EntrarComoAdminAsync(api)));

        var ex = await Assert.ThrowsAnyAsync<Exception>(() => hub.StartAsync(Ct));

        Assert.Contains("403", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Logout_cierra_de_inmediato_la_conexion_del_hub()
    {
        await using var api = new ApiFactory(await ApiFactory.NuevaBaseInexistenteAsync(sql), MosquittoTestBroker.FreePort());
        var ana = await ApiSesion.RegistrarYEntrarAsync(api, "ana@example.com");
        await using var hub = Hub(api, Token(ana));
        var cerrada = await CerradaAsync(hub);

        await ana.PostAsync("/api/v1/auth/logout", null, Ct);

        await cerrada.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
    }

    [Fact]
    public async Task CP18_deshabilitar_la_cuenta_cierra_su_conexion_del_hub()
    {
        await using var api = new ApiFactory(await ApiFactory.NuevaBaseInexistenteAsync(sql), MosquittoTestBroker.FreePort());
        var ana = await ApiSesion.RegistrarYEntrarAsync(api, "ana@example.com");
        var admin = await ApiSesion.EntrarComoAdminAsync(api);
        var id = (await ana.GetFromJsonAsync<JsonElement>("/api/v1/me", Ct)).GetProperty("usuarioId").GetInt32();
        await using var hub = Hub(api, Token(ana));
        var cerrada = await CerradaAsync(hub);

        await admin.PatchAsJsonAsync($"/api/v1/admin/users/{id}/status", new { activo = false }, Ct);

        await cerrada.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
    }

    [Fact]
    public async Task CP22_cada_hogar_recibe_por_SignalR_solo_sus_mediciones()
    {
        await using var broker = new MosquittoTestBroker();
        await broker.StartAsync();
        await using var api = new ApiFactory(await ApiFactory.NuevaBaseInexistenteAsync(sql), broker.Port);
        var a = await ApiSesion.RegistrarYEntrarAsync(api, "a@example.com");
        var b = await ApiSesion.RegistrarYEntrarAsync(api, "b@example.com");
        var hogarA = (await a.GetFromJsonAsync<Hogar>("/api/v1/household", JsonSerializerOptions.Web, Ct))!.HogarId;
        var tipos = await a.GetFromJsonAsync<List<JsonElement>>("/api/v1/device-types", Ct);
        var tv = tipos!.First(t => t.GetProperty("nombre").GetString() == "Televisor").GetProperty("tipoId").GetInt32();
        var alta = await a.PostAsJsonAsync("/api/v1/devices", new { nombre = "TV", tipoId = tv, habitacion = "Sala" }, Ct);
        var dispA = (await alta.Content.ReadFromJsonAsync<Dispositivo>(JsonSerializerOptions.Web, Ct))!.DispositivoId;

        await using var hubA = Hub(api, Token(a));
        await using var hubB = Hub(api, Token(b));
        var deA = new TaskCompletionSource<Consumo>(TaskCreationOptions.RunContinuationsAsynchronously);
        var deB = new TaskCompletionSource<Consumo>(TaskCreationOptions.RunContinuationsAsynchronously);
        hubA.On<Consumo>("ConsumptionUpdated", c => deA.TrySetResult(c));
        hubB.On<Consumo>("ConsumptionUpdated", c => deB.TrySetResult(c));
        await hubA.StartAsync(Ct);
        await hubB.StartAsync(Ct);
        await EsperarMqttAsync(api.CreateHttpsClient());

        await PublicarAsync(broker.Port, hogarA, dispA, 55.5m);

        Assert.Equal(dispA, (await deA.Task.WaitAsync(TimeSpan.FromSeconds(15), Ct)).DispositivoId);
        await Task.Delay(TimeSpan.FromSeconds(2), Ct);
        Assert.False(deB.Task.IsCompleted);
    }

    [Fact]
    public async Task CP22_el_grupo_de_una_sesion_de_demostracion_solo_admite_a_su_hogar()
    {
        await using var broker = new MosquittoTestBroker();
        await broker.StartAsync();
        await using var api = new ApiFactory(await ApiFactory.NuevaBaseInexistenteAsync(sql), broker.Port);
        var a = await ApiSesion.RegistrarYEntrarAsync(api, "a@example.com");
        var b = await ApiSesion.RegistrarYEntrarAsync(api, "b@example.com");
        var hogarA = (await a.GetFromJsonAsync<Hogar>("/api/v1/household", JsonSerializerOptions.Web, Ct))!.HogarId;
        var tipos = await a.GetFromJsonAsync<List<JsonElement>>("/api/v1/device-types", Ct);
        var tv = tipos!.First(t => t.GetProperty("nombre").GetString() == "Televisor").GetProperty("tipoId").GetInt32();
        var alta = await a.PostAsJsonAsync("/api/v1/devices", new { nombre = "TV", tipoId = tv, habitacion = "Sala" }, Ct);
        var dispA = (await alta.Content.ReadFromJsonAsync<Dispositivo>(JsonSerializerOptions.Web, Ct))!.DispositivoId;
        var sesion = Guid.NewGuid();
        await using (var c = new SqlConnection(api.ConnectionString))
            await c.ExecuteAsync("""
                INSERT INTO simulation.SesionSimulacion (SesionSimulacionId, HogarId, Velocidad, InicioVirtualUtc, InicioRealUtc, Estado, Revision)
                VALUES (@sesion, @hogarA, 60, '2026-12-07T06:00:00', SYSUTCDATETIME(), N'activa', 1);
                INSERT INTO simulation.DispositivoSimulacion (SesionSimulacionId, DispositivoId, PerfilJson, HorariosJson, Protegido,
                    ControlRemotoHabilitado, ApagadoAutomatico, BloqueadoPorLimite, Escenario, Revision)
                VALUES (@sesion, @dispA, N'{}', N'[]', 0, 0, 0, 0, N'normal', 1);
                """, new { sesion, hogarA, dispA });

        await using var hubA = Hub(api, Token(a));
        await using var hubB = Hub(api, Token(b));
        var normalA = new TaskCompletionSource<Consumo>(TaskCreationOptions.RunContinuationsAsynchronously);
        var demoA = new TaskCompletionSource<Consumo>(TaskCreationOptions.RunContinuationsAsynchronously);
        var deB = new TaskCompletionSource<Consumo>(TaskCreationOptions.RunContinuationsAsynchronously);
        hubA.On<Consumo>("ConsumptionUpdated", c => (c.Contexto == "normal" ? normalA : demoA).TrySetResult(c));
        hubB.On<Consumo>("ConsumptionUpdated", c => deB.TrySetResult(c));
        await hubA.StartAsync(Ct);
        await hubB.StartAsync(Ct);
        await hubA.InvokeAsync("UnirseSimulacion", sesion, Ct);
        await Assert.ThrowsAsync<HubException>(() => hubB.InvokeAsync("UnirseSimulacion", sesion, Ct));
        await EsperarMqttAsync(api.CreateHttpsClient());

        await PublicarAsync(broker.Port, hogarA, dispA, 55.5m, sesion);

        Assert.Equal($"sim:{sesion}", (await demoA.Task.WaitAsync(TimeSpan.FromSeconds(15), Ct)).Contexto);
        await Task.Delay(TimeSpan.FromSeconds(2), Ct);
        Assert.False(deB.Task.IsCompleted);
        Assert.False(normalA.Task.IsCompleted);

        // Al salir del grupo deja de recibir la demostración.
        await hubA.InvokeAsync("SalirSimulacion", sesion, Ct);
        var otra = new TaskCompletionSource<Consumo>(TaskCreationOptions.RunContinuationsAsynchronously);
        hubA.On<Consumo>("ConsumptionUpdated", c => otra.TrySetResult(c));
        await PublicarAsync(broker.Port, hogarA, dispA, 60m, sesion, "2026-12-07T18:00:05Z");
        await Task.Delay(TimeSpan.FromSeconds(2), Ct);
        Assert.False(otra.Task.IsCompleted);
    }

    private static async Task EsperarMqttAsync(HttpClient http)
    {
        var fin = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < fin)
        {
            var salud = await http.GetFromJsonAsync<JsonElement>("/api/v1/health");
            if (salud.GetProperty("mqtt").GetString() == "conectado") return;
            await Task.Delay(200);
        }
        throw new TimeoutException("El backend no se conectó al broker MQTT.");
    }

    private static async Task PublicarAsync(int port, int hogarId, int dispositivoId, decimal potenciaW, Guid? sesion = null,
        string instanteUtc = "2026-12-07T18:00:00Z")
    {
        var payload = JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            mensajeId = Guid.NewGuid(),
            hogarId,
            dispositivoId,
            sesionSimulacionId = sesion,
            revision = 1,
            instanteUtc,
            potenciaW,
            enviadoUtc = "2026-12-07T18:00:00Z",
        });
        using var client = new MqttClientFactory().CreateMqttClient();
        await client.ConnectAsync(new MqttClientOptionsBuilder().WithTcpServer("localhost", port)
            .WithProtocolVersion(MQTTnet.Formatter.MqttProtocolVersion.V500).Build());
        await client.PublishAsync(new MqttApplicationMessageBuilder().WithTopic($"energy/v1/telemetry/{hogarId}/{dispositivoId}")
            .WithPayload(Encoding.UTF8.GetBytes(payload)).WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce).Build());
        await client.DisconnectAsync();
    }
}
