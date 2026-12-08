using HomeEnergy.Modules.Telemetry.Models;

namespace HomeEnergy.Modules.Telemetry.BusinessLogic;

public interface ITelemetryService
{
    /// <summary>Valida, deduplica y persiste una muestra; notifica solo si quedó guardada.</summary>
    Task<ResultadoMedicion> ProcesarAsync(string topicHogarId, string topicDispositivoId, MedicionMensaje mensaje, CancellationToken cancellationToken);
}
