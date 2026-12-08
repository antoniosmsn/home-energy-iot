using HomeEnergy.Modules.Automation.BusinessLogic;

namespace HomeEnergy.Api.Workers;

/// <summary>
/// Cada segundo ejecuta las ocurrencias de horarios del modo normal vencidas en los últimos 60 s (RF-23) y las de las
/// demostraciones que su reloj virtual ya alcanzó (RF-35). La ventana normal cubre muchos ciclos, así un ciclo lento o
/// fallido no pierde la ocurrencia; la base garantiza que cada una se ejecute una sola vez. El ciclo es corto porque el
/// reloj de una demostración espera en cada ocurrencia hasta que se evalúa.
/// </summary>
public sealed partial class HorariosWorker(IServiceScopeFactory scopes, TimeProvider time, ILogger<HorariosWorker> logger) : BackgroundService
{
    public static readonly TimeSpan Periodo = TimeSpan.FromSeconds(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Periodo, time);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var service = scope.ServiceProvider.GetRequiredService<HorariosService>();
                await service.EjecutarPendientesAsync(stoppingToken);
                await service.EjecutarDemostracionesAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogFallo(logger, ex);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "No se pudieron ejecutar los horarios pendientes; se reintenta en 1 s")]
    private static partial void LogFallo(ILogger logger, Exception ex);
}
