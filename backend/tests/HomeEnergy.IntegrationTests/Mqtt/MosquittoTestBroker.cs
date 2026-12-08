using System.Net;
using System.Net.Sockets;
using System.Text;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Configurations;
using DotNet.Testcontainers.Containers;

namespace HomeEnergy.IntegrationTests.Mqtt;

/// <summary>
/// Mosquitto para pruebas del listener, sin TLS ni autenticación: aquí se prueba la lógica del listener.
/// El TLS y la ACL reales se verifican con infrastructure/scripts/verify-dev-infra.sh y la prueba E2E.
/// </summary>
public sealed class MosquittoTestBroker : IAsyncDisposable
{
    private const string Config = "listener 1883\nallow_anonymous true\n";
    private readonly IContainer _container;

    public int Port { get; }

    public MosquittoTestBroker(int? fixedHostPort = null)
    {
        Port = fixedHostPort ?? FreePort();
        _container = new ContainerBuilder("eclipse-mosquitto:2")
            .WithResourceMapping(Encoding.UTF8.GetBytes(Config), FilePath.Of("/mosquitto/config/mosquitto.conf"))
            .WithPortBinding(Port, 1883)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("mosquitto version .+ running"))
            .Build();
    }

    /// <summary>Arranca el broker; falla en 60 s como máximo para que una prueba nunca quede colgada.</summary>
    public async Task StartAsync()
    {
        using var limite = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        limite.CancelAfter(TimeSpan.FromSeconds(60));
        await _container.StartAsync(limite.Token);
    }

    public ValueTask DisposeAsync() => _container.DisposeAsync();

    public static int FreePort()
    {
        using var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        return ((IPEndPoint)l.LocalEndpoint).Port;
    }
}
