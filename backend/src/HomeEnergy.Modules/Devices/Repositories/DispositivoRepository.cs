using HomeEnergy.DataAccess;
using HomeEnergy.Modules.Devices.Models;

namespace HomeEnergy.Modules.Devices.Repositories;

public sealed class DispositivoRepository(ISqlConnectionFactory db) : IDispositivoRepository
{
    public Task<IReadOnlyList<DispositivoDetalle>> ListarAsync(int hogarId, CancellationToken ct) =>
        db.ListAsync<DispositivoDetalle>("devices.PRC_DISPOSITIVO_LIST", new { HogarId = hogarId }, ct);

    public Task<DispositivoDetalle?> ObtenerAsync(int hogarId, int dispositivoId, CancellationToken ct) =>
        db.SingleOrDefaultAsync<DispositivoDetalle>("devices.PRC_DISPOSITIVO_GET", new { HogarId = hogarId, DispositivoId = dispositivoId }, ct);

    public async Task<(string Resultado, int? DispositivoId)> InsertarAsync(int hogarId, SolicitudDispositivo s, CancellationToken ct)
    {
        var r = await db.SingleAsync<(string Resultado, int? DispositivoId, long? Revision)>("devices.PRC_DISPOSITIVO_INSERT", new
        {
            HogarId = hogarId,
            s.Nombre,
            s.TipoId,
            s.Habitacion,
            s.Perfil?.PotenciaBaseW,
            s.Perfil?.VariacionPct,
            PeriodoUso = s.Perfil?.PeriodosUso,
        }, ct);
        return (r.Resultado, r.DispositivoId);
    }

    public Task<ResultadoEscritura> ActualizarAsync(int hogarId, int dispositivoId, long revision, SolicitudDispositivo s, CancellationToken ct) =>
        db.SingleAsync<ResultadoEscritura>("devices.PRC_DISPOSITIVO_UPDATE", new
        {
            HogarId = hogarId,
            DispositivoId = dispositivoId,
            Revision = revision,
            s.Nombre,
            s.TipoId,
            s.Habitacion,
            s.Perfil?.PotenciaBaseW,
            s.Perfil?.VariacionPct,
            PeriodoUso = s.Perfil?.PeriodosUso,
        }, ct);

    public Task<ResultadoEscritura> ActualizarPerfilAsync(int hogarId, int dispositivoId, long revision, PerfilSolicitado perfil, string escenario, CancellationToken ct) =>
        db.SingleAsync<ResultadoEscritura>("devices.PRC_PERFIL_UPDATE", new
        {
            HogarId = hogarId,
            DispositivoId = dispositivoId,
            Revision = revision,
            perfil.PotenciaBaseW,
            perfil.VariacionPct,
            PeriodoUso = perfil.PeriodosUso,
            Escenario = escenario,
        }, ct);

    public Task<ResultadoEscritura> EliminarAsync(int hogarId, int dispositivoId, CancellationToken ct) =>
        db.SingleAsync<ResultadoEscritura>("devices.PRC_DISPOSITIVO_DELETE", new { HogarId = hogarId, DispositivoId = dispositivoId }, ct);

    public Task<string> GuardarLimiteAsync(int hogarId, int dispositivoId, decimal kWhDiarios, string? fuente, CancellationToken ct) =>
        db.SingleAsync<string>("alerts.PRC_LIMITE_GUARDAR", new { HogarId = hogarId, DispositivoId = dispositivoId, KWhDiarios = kWhDiarios, Fuente = fuente }, ct);

    public Task<string> GuardarControlAsync(int hogarId, int dispositivoId, bool controlRemotoHabilitado, bool apagadoAutomatico, CancellationToken ct) =>
        db.SingleAsync<string>("devices.PRC_CONTROL_GUARDAR", new
        {
            HogarId = hogarId,
            DispositivoId = dispositivoId,
            ControlRemotoHabilitado = controlRemotoHabilitado,
            ApagadoAutomatico = apagadoAutomatico,
        }, ct);
}

public sealed class TipoDispositivoRepository(ISqlConnectionFactory db) : ITipoDispositivoRepository
{
    public Task<IReadOnlyList<TipoDispositivo>> ListarAsync(bool soloActivos, CancellationToken ct) =>
        db.ListAsync<TipoDispositivo>("devices.PRC_TIPO_DISPOSITIVO_LIST", new { SoloActivos = soloActivos }, ct);

    public Task<TipoDispositivo?> ObtenerAsync(int tipoId, CancellationToken ct) =>
        db.SingleOrDefaultAsync<TipoDispositivo>("devices.PRC_TIPO_DISPOSITIVO_GET", new { TipoId = tipoId }, ct);
}
