using HomeEnergy.Modules.Telemetry.Models;

namespace HomeEnergy.Modules.Telemetry.Repositories;

public interface IMedicionRepository
{
    /// <summary>Valida, deduplica, guarda e integra la muestra en una sola transacción (telemetry.PRC_MEDICION_REGISTRAR).</summary>
    Task<RegistroMedicion> RegistrarAsync(MedicionMensaje mensaje, DateTime recibidoUtc, CancellationToken cancellationToken);
}
