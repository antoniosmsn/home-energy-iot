namespace HomeEnergy.Modules.Devices.Repositories;

/// <summary>Hogar dueño del dispositivo y si sigue activo; lo usa Telemetry para validar muestras (RF-09).</summary>
public sealed record DispositivoContexto(int DispositivoId, int HogarId, bool Activo);

public interface IDispositivoContextoRepository
{
    Task<DispositivoContexto?> ObtenerAsync(int dispositivoId, CancellationToken cancellationToken);
}
