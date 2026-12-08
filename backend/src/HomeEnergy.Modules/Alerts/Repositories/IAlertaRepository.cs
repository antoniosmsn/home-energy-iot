using HomeEnergy.Modules.Alerts.Models;

namespace HomeEnergy.Modules.Alerts.Repositories;

/// <summary>Alertas del hogar (RF-19). Una alerta de otro hogar no se encuentra (RNF-02).</summary>
public interface IAlertaRepository
{
    /// <summary>Alertas del contexto: el normal si <paramref name="sesionSimulacionId"/> es nulo. Más recientes primero.</summary>
    Task<IReadOnlyList<Alerta>> ListarAsync(int hogarId, Guid? sesionSimulacionId, CancellationToken ct);

    Task<Alerta?> ObtenerAsync(int hogarId, int alertaId, CancellationToken ct);

    /// <summary>Marca como leída sin borrar; falso si no existe en el hogar.</summary>
    Task<bool> MarcarLeidaAsync(int hogarId, int alertaId, DateTime ahoraUtc, CancellationToken ct);
}
