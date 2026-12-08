using Dapper;
using HomeEnergy.DataAccess;
using HomeEnergy.Modules.Automation.Models;

namespace HomeEnergy.Modules.Automation.Repositories;

public sealed class HorarioRepository(ISqlConnectionFactory db) : IHorarioRepository
{
    public async Task<IReadOnlyList<Horario>?> ListarAsync(int hogarId, int dispositivoId, CancellationToken ct)
    {
        await using var c = await db.CreateAsync(ct);
        using var grid = await c.QueryMultipleAsync(StoredProcedures.Cmd("automation.PRC_HORARIO_LISTAR",
            new { HogarId = hogarId, DispositivoId = dispositivoId }, ct));
        var existe = await grid.ReadSingleAsync<bool>();
        var horarios = (await grid.ReadAsync<Horario>()).ToList();
        return existe ? horarios : null;
    }

    public Task<GuardadoHorario> GuardarAsync(int hogarId, int? usuarioId, int dispositivoId, int? horarioId, SolicitudHorario s, DateTime ahoraUtc,
        CancellationToken ct) =>
        db.SingleAsync<GuardadoHorario>("automation.PRC_HORARIO_GUARDAR", new
        {
            HogarId = hogarId,
            UsuarioId = usuarioId,
            DispositivoId = dispositivoId,
            HorarioId = horarioId,
            s.Accion,
            s.DiasSemana,
            s.Hora,
            s.Activo,
            AhoraUtc = ahoraUtc,
        }, ct);

    public Task<string> EliminarAsync(int hogarId, int? usuarioId, int dispositivoId, int horarioId, CancellationToken ct) =>
        db.SingleAsync<string>("automation.PRC_HORARIO_ELIMINAR",
            new { HogarId = hogarId, UsuarioId = usuarioId, DispositivoId = dispositivoId, HorarioId = horarioId }, ct);

    public Task<IReadOnlyList<HorarioEjecutado>> EjecutarPendientesAsync(DateTime ahoraUtc, CancellationToken ct) =>
        db.ListAsync<HorarioEjecutado>("automation.PRC_HORARIO_EJECUTAR_PENDIENTES", new { AhoraUtc = ahoraUtc }, ct);

    public Task<IReadOnlyList<HorarioDemostracionEjecutado>> EjecutarDemostracionesAsync(DateTime ahoraUtc, CancellationToken ct) =>
        db.ListAsync<HorarioDemostracionEjecutado>("automation.PRC_HORARIO_EJECUTAR_DEMOSTRACIONES", new { AhoraUtc = ahoraUtc }, ct);
}
