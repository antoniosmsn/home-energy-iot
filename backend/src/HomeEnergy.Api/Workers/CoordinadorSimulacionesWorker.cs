using HomeEnergy.Modules.Simulation.BusinessLogic;

namespace HomeEnergy.Api.Workers;

/// <summary>
/// Cada segundo: confirma pasos de las demostraciones, interrumpe las que llevan 30 s sin actividad de Python, publica
/// las órdenes start/stop que tocan y repite el avance de las sesiones vigentes (RF-35; H-020). Un error se registra y
/// el ciclo sigue.
/// </summary>
public sealed partial class CoordinadorSimulacionesWorker(IServiceScopeFactory scopes, TimeProvider time, ILogger<CoordinadorSimulacionesWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1), time);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<CoordinadorSimulaciones>().TrabajarAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogFallo(logger, ex);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "No se pudo coordinar las demostraciones; se reintenta en 1 s")]
    private static partial void LogFallo(ILogger logger, Exception ex);
}
