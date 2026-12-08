using HomeEnergy.Modules.Telemetry.Models;
using HomeEnergy.Modules.Telemetry.Repositories;

namespace HomeEnergy.Modules.Telemetry.BusinessLogic;

/// <summary>
/// Detección de sensores desconectados (RF-11): 15 s sin muestras válidas, tres intervalos de 5 s, con el reloj real
/// aunque el contexto sea una demostración acelerada. Cada cambio se avisa a la PWA de ese contexto.
/// </summary>
public sealed class MonitorSensores(IEstadoSensorRepository estados, IConsumoNotifier notifier, TimeProvider timeProvider)
{
    public const int UmbralSegundos = 15;

    public async Task EjecutarAsync(CancellationToken ct)
    {
        var cambios = await estados.MarcarDesconectadosAsync(timeProvider.GetUtcNow().UtcDateTime, UmbralSegundos, ct);
        foreach (var c in cambios)
            await notifier.EstadoSensorCambiadoAsync(c.HogarId, c.SesionSimulacionId,
                new EstadoSensorEvento(c.DispositivoId, "desconectado", c.Revision, Contextos.De(c.SesionSimulacionId), c.DesdeUtc), ct);
    }
}
