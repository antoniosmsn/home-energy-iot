using Dapper;
using HomeEnergy.DataAccess;
using HomeEnergy.Modules.Automation.Models;

namespace HomeEnergy.Modules.Automation.Repositories;

public sealed class ComandoRepository(ISqlConnectionFactory db) : IComandoRepository
{
    public Task<ResultadoSolicitud> SolicitarAsync(Guid comandoId, int hogarId, int dispositivoId, SolicitudComando s, DateTime ahoraUtc, CancellationToken ct) =>
        db.SingleAsync<ResultadoSolicitud>("automation.PRC_COMANDO_SOLICITAR", new
        {
            ComandoId = comandoId,
            HogarId = hogarId,
            DispositivoId = dispositivoId,
            s.SesionSimulacionId,
            s.Accion,
            Origen = "manual",
            Desbloqueo = s.ConfirmarDesbloqueo,
            s.RequestId,
            AhoraUtc = ahoraUtc,
        }, ct);

    public Task<IReadOnlyList<ComandoVencido>> VencerAsync(DateTime ahoraUtc, CancellationToken ct) =>
        db.ListAsync<ComandoVencido>("automation.PRC_COMANDO_VENCER", new { AhoraUtc = ahoraUtc }, ct);

    public Task<IReadOnlyList<ComandoPorEnviar>> PorEnviarAsync(DateTime ahoraUtc, int reintentoSegundos, Guid? comandoId, CancellationToken ct) =>
        db.ListAsync<ComandoPorEnviar>("automation.PRC_COMANDO_POR_ENVIAR",
            new { AhoraUtc = ahoraUtc, ReintentoSegundos = reintentoSegundos, ComandoId = comandoId }, ct);

    public Task<AcuseComando> AcuseAsync(CommandAckMensaje a, DateTime ahoraUtc, CancellationToken ct) =>
        db.SingleAsync<AcuseComando>("automation.PRC_COMANDO_ACUSE", new
        {
            a.ComandoId,
            a.HogarId,
            a.DispositivoId,
            a.SesionSimulacionId,
            a.Secuencia,
            a.Resultado,
            a.EstadoConfirmado,
            a.Error,
            AhoraUtc = ahoraUtc,
        }, ct);

    public async Task<Pagina<Comando>> ListarAsync(int hogarId, FiltroComandos f, CancellationToken ct)
    {
        await using var c = await db.CreateAsync(ct);
        using var grid = await c.QueryMultipleAsync(StoredProcedures.Cmd("automation.PRC_COMANDO_LISTAR", new
        {
            HogarId = hogarId,
            f.DispositivoId,
            f.DesdeUtc,
            f.HastaUtc,
            f.SesionSimulacionId,
            f.Page,
            f.PageSize,
        }, ct));
        var total = await grid.ReadSingleAsync<int>();
        var items = (await grid.ReadAsync<Comando>()).ToList();
        return new Pagina<Comando>(items, total, f.Page, f.PageSize);
    }

    public Task<Comando?> ObtenerAsync(int hogarId, Guid comandoId, CancellationToken ct) =>
        db.SingleOrDefaultAsync<Comando>("automation.PRC_COMANDO_OBTENER", new { HogarId = hogarId, ComandoId = comandoId }, ct);
}
