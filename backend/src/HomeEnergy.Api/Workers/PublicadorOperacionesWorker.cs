using HomeEnergy.Modules.Devices.BusinessLogic;

namespace HomeEnergy.Api.Workers;

/// <summary>
/// Publica cada segundo las operaciones del sensor que tocan (primer envío o reintento a los 5 s) y vence las que
/// llevan 30 s sin acuse (RF-32, RNF-15). Un error de SQL se registra y el ciclo sigue.
/// </summary>
public sealed partial class PublicadorOperacionesWorker(IServiceScopeFactory scopes, TimeProvider time, ILogger<PublicadorOperacionesWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1), time);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<InventarioSensores>().PublicarPendientesAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogFallo(logger, ex);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "No se pudieron publicar las operaciones del sensor; se reintenta en 1 s")]
    private static partial void LogFallo(ILogger logger, Exception ex);
}
