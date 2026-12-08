using HomeEnergy.Modules.Telemetry.Models;

namespace HomeEnergy.Modules.Telemetry.Repositories;

public interface IMedicionRepository
{
    /// <summary>Guarda la muestra; devuelve Insertada = false si el mensajeId ya existía.</summary>
    Task<(bool Insertada, long? MedicionId)> InsertarAsync(MedicionMensaje mensaje, DateTime recibidoUtc, CancellationToken cancellationToken);
}
