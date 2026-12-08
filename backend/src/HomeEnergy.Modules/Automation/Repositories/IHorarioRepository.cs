using HomeEnergy.Modules.Automation.Models;

namespace HomeEnergy.Modules.Automation.Repositories;

public interface IHorarioRepository
{
    /// <summary>Horarios del dispositivo; <c>null</c> si el dispositivo no existe en el hogar.</summary>
    Task<IReadOnlyList<Horario>?> ListarAsync(int hogarId, int dispositivoId, CancellationToken ct);

    Task<GuardadoHorario> GuardarAsync(int hogarId, int? usuarioId, int dispositivoId, int? horarioId, SolicitudHorario s, DateTime ahoraUtc, CancellationToken ct);

    /// <summary>OK | NO_ENCONTRADO.</summary>
    Task<string> EliminarAsync(int hogarId, int? usuarioId, int dispositivoId, int horarioId, CancellationToken ct);

    Task<IReadOnlyList<HorarioEjecutado>> EjecutarPendientesAsync(DateTime ahoraUtc, CancellationToken ct);

    Task<IReadOnlyList<HorarioDemostracionEjecutado>> EjecutarDemostracionesAsync(DateTime ahoraUtc, CancellationToken ct);
}
