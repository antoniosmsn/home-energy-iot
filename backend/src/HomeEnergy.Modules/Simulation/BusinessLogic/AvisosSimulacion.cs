using System.Collections.Concurrent;

namespace HomeEnergy.Modules.Simulation.BusinessLogic;

/// <summary>
/// Limita los avisos de progreso de una demostración a uno cada 5 s reales por sesión y tipo (XVI-F-6): a 1440× Python
/// produce cientos de pasos por segundo y la PWA solo necesita un resumen. Los cambios de estado no pasan por aquí.
/// Singleton.
/// </summary>
public sealed class AvisosSimulacion
{
    public static readonly TimeSpan Intervalo = TimeSpan.FromSeconds(5);

    private readonly ConcurrentDictionary<(string Tipo, Guid Sesion), DateTime> _ultimos = new();

    /// <summary>true si corresponde avisar ahora; en ese caso registra el aviso.</summary>
    public bool Corresponde(string tipo, Guid sesion, DateTime ahoraUtc)
    {
        while (true)
        {
            if (!_ultimos.TryGetValue((tipo, sesion), out var ultimo))
            {
                if (_ultimos.TryAdd((tipo, sesion), ahoraUtc)) return true;
                continue;
            }
            if (ahoraUtc - ultimo < Intervalo) return false;
            if (_ultimos.TryUpdate((tipo, sesion), ahoraUtc, ultimo)) return true;
        }
    }

    /// <summary>Olvida una sesión terminada.</summary>
    public void Olvidar(Guid sesion)
    {
        foreach (var clave in _ultimos.Keys.Where(k => k.Sesion == sesion))
            _ultimos.TryRemove(clave, out _);
    }
}
