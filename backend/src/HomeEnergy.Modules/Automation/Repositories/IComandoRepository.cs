using HomeEnergy.Modules.Automation.Models;

namespace HomeEnergy.Modules.Automation.Repositories;

public interface IComandoRepository
{
    Task<ResultadoSolicitud> SolicitarAsync(Guid comandoId, int hogarId, int dispositivoId, SolicitudComando s, DateTime ahoraUtc, CancellationToken ct);

    /// <summary>Pasa a sin respuesta los pendientes que vencieron (10 s reales).</summary>
    Task<IReadOnlyList<ComandoVencido>> VencerAsync(DateTime ahoraUtc, CancellationToken ct);

    /// <summary>Pendientes por publicar y marca el envío; con <paramref name="comandoId"/>, solo ese y sin esperar el reintento.</summary>
    Task<IReadOnlyList<ComandoPorEnviar>> PorEnviarAsync(DateTime ahoraUtc, int reintentoSegundos, Guid? comandoId, CancellationToken ct);

    Task<AcuseComando> AcuseAsync(CommandAckMensaje acuse, DateTime ahoraUtc, CancellationToken ct);

    Task<Pagina<Comando>> ListarAsync(int hogarId, FiltroComandos filtro, CancellationToken ct);

    Task<Comando?> ObtenerAsync(int hogarId, Guid comandoId, CancellationToken ct);
}
