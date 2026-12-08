using HomeEnergy.DataAccess;
using HomeEnergy.Modules.Telemetry.Models;

namespace HomeEnergy.Modules.Telemetry.Repositories;

public sealed class MedicionRepository(ISqlConnectionFactory connections) : IMedicionRepository
{
    public Task<RegistroMedicion> RegistrarAsync(MedicionMensaje m, DateTime recibidoUtc, CancellationToken cancellationToken) =>
        connections.SingleAsync<RegistroMedicion>("telemetry.PRC_MEDICION_REGISTRAR", new
        {
            m.MensajeId,
            m.HogarId,
            m.DispositivoId,
            m.SesionSimulacionId,
            m.Revision,
            m.PotenciaW,
            m.InstanteUtc,
            RecibidoUtc = recibidoUtc,
        }, cancellationToken);
}
