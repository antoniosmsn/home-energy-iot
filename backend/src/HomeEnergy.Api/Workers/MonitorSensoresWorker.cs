using HomeEnergy.Modules.Telemetry.BusinessLogic;

namespace HomeEnergy.Api.Workers;

/// <summary>Ejecuta <see cref="MonitorSensores"/> cada segundo (RF-11). Un error de SQL se registra y el ciclo sigue.</summary>
public sealed partial class MonitorSensoresWorker(IServiceScopeFactory scopes, TimeProvider time, ILogger<MonitorSensoresWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1), time);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<MonitorSensores>().EjecutarAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogFallo(logger, ex);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "No se pudo revisar el estado de los sensores; se reintenta en 1 s")]
    private static partial void LogFallo(ILogger logger, Exception ex);
}
