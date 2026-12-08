using HomeEnergy.Modules.Automation.BusinessLogic;

namespace HomeEnergy.Api.Workers;

/// <summary>
/// Cada segundo vence los comandos sin acuse a los 10 s (RNF-08) y reenvía los pendientes con el mismo comandoId cada
/// 2 s (XVI-G-4). Un error de SQL se registra y el ciclo sigue.
/// </summary>
public sealed partial class PublicadorComandosWorker(IServiceScopeFactory scopes, TimeProvider time, ILogger<PublicadorComandosWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1), time);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<ComandosService>().PublicarPendientesAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogFallo(logger, ex);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "No se pudieron procesar los comandos pendientes; se reintenta en 1 s")]
    private static partial void LogFallo(ILogger logger, Exception ex);
}
