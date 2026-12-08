using HomeEnergy.Modules.Identity.Repositories;

namespace HomeEnergy.Api.Hubs;

/// <summary>
/// Cierra las conexiones del hub cuya sesión dejó de ser válida por inactividad, vencimiento o un restablecimiento de
/// contraseña (RNF-06). Las revocaciones explícitas se cierran de inmediato desde <see cref="ConexionesHub"/>.
/// </summary>
public sealed partial class BarridoSesionesHub(ConexionesHub conexiones, IServiceScopeFactory scopes, IConfiguration config,
    TimeProvider time, ILogger<BarridoSesionesHub> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(config.GetValue("Hub:BarridoSegundos", 30)), time);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await BarrerAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogBarridoFallido(logger, ex);
            }
        }
    }

    private async Task BarrerAsync(CancellationToken ct)
    {
        var sesiones = conexiones.SesionesActivas();
        if (sesiones.Count == 0)
            return;
        await using var scope = scopes.CreateAsyncScope();
        var repo = scope.ServiceProvider.GetRequiredService<IIdentityRepository>();
        foreach (var s in sesiones)
        {
            try
            {
                // Se cierra en cuanto se detecta: una sesión inválida no espera al final del recorrido.
                if (!(await repo.ValidarSesionAsync(s, tocarActividad: false, ct)).Valida)
                    conexiones.CerrarSesiones([s]);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogBarridoFallido(logger, ex);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Falló el barrido de sesiones del hub")]
    private static partial void LogBarridoFallido(ILogger logger, Exception ex);
}
