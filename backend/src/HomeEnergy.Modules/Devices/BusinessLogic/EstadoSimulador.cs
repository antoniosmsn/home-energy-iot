using HomeEnergy.Modules.Devices.Models;

namespace HomeEnergy.Modules.Devices.BusinessLogic;

/// <summary>
/// Último estado del simulador (energy/v1/simulator/status, retenido; Python lo publica cada 5 s y su LWT lo deja
/// offline). Se considera disponible si el estado es online y tiene a lo sumo 15 s: tres publicaciones perdidas.
/// </summary>
public sealed class EstadoSimulador(TimeProvider timeProvider)
{
    public const int VigenciaSegundos = 15;

    private SimulatorStatusMensaje? _ultimo;

    public void Actualizar(SimulatorStatusMensaje estado)
    {
        // Un online retenido o retrasado más viejo que el guardado no lo reemplaza. El LWT offline siempre aplica: su
        // payload se fija al conectar, así que llega con una hora anterior al último online.
        SimulatorStatusMensaje? actual;
        do
        {
            actual = Volatile.Read(ref _ultimo);
            if (actual is not null && estado.Estado != "offline" && actual.EnviadoUtc > estado.EnviadoUtc)
                return;
        }
        while (Interlocked.CompareExchange(ref _ultimo, estado, actual) != actual);
    }

    /// <summary>disponible (con sus instancias activas) | no disponible | desconocido (nunca se recibió un estado).</summary>
    public (string Estado, int? InstanciasActivas) Describir()
    {
        var ultimo = Volatile.Read(ref _ultimo);
        if (ultimo is null)
            return ("desconocido", null);
        var vigente = timeProvider.GetUtcNow().UtcDateTime - ultimo.EnviadoUtc <= TimeSpan.FromSeconds(VigenciaSegundos);
        return ultimo.Estado == "online" && vigente ? ("disponible", ultimo.InstanciasActivas) : ("no disponible", null);
    }
}
