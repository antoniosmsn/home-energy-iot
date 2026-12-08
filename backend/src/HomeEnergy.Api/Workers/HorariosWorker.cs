using HomeEnergy.Modules.Automation.BusinessLogic;

namespace HomeEnergy.Api.Workers;

/// <summary>
/// Cada 10 s ejecuta las ocurrencias de horarios del modo normal vencidas en los últimos 60 s (RF-23). La ventana cubre
/// varios ciclos, así un ciclo lento o fallido no pierde la ocurrencia; la base garantiza que se ejecute una sola vez.
/// </summary>
public sealed partial class HorariosWorker(IServiceScopeFactory scopes, TimeProvider time, ILogger<HorariosWorker> logger) : BackgroundService
{
    public static readonly TimeSpan Periodo = TimeSpan.FromSeconds(10);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Periodo, time);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<HorariosService>().EjecutarPendientesAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogFallo(logger, ex);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "No se pudieron ejecutar los horarios pendientes; se reintenta en 10 s")]
    private static partial void LogFallo(ILogger logger, Exception ex);
}
