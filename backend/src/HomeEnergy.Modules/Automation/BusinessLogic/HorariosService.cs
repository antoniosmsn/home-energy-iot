using HomeEnergy.Modules.Automation.Models;
using HomeEnergy.Modules.Automation.Repositories;
using HomeEnergy.Modules.Telemetry.BusinessLogic;
using HomeEnergy.Modules.Telemetry.Models;
using Microsoft.Extensions.Logging;

namespace HomeEnergy.Modules.Automation.BusinessLogic;

public abstract record ResultadoHorario
{
    public sealed record Ok(Horario Horario) : ResultadoHorario;
    public sealed record NoEncontrado : ResultadoHorario;
    /// <summary>422. <see cref="Codigo"/> es el sufijo del tipo de problema.</summary>
    public sealed record Rechazado(string Codigo, string Mensaje) : ResultadoHorario;
    /// <summary>409: otro horario activo del equipo a la misma hora con días en común.</summary>
    public sealed record Conflicto(string Codigo, string Mensaje) : ResultadoHorario;
}

/// <summary>
/// Horarios de encendido y apagado (RF-23), del modo normal y de las copias de las demostraciones. La base decide si se pueden guardar (control, protección,
/// contradicción) y ejecuta cada ocurrencia una sola vez; aquí se avisa a la PWA y se publica el comando creado.
/// </summary>
public sealed partial class HorariosService(
    IHorarioRepository horarios,
    IPublicadorComandos publicador,
    IConsumoNotifier notifier,
    TimeProvider timeProvider,
    ILogger<HorariosService> logger)
{
    private DateTime Ahora => timeProvider.GetUtcNow().UtcDateTime;

    public Task<IReadOnlyList<Horario>?> ListarAsync(int hogarId, int dispositivoId, CancellationToken ct) =>
        horarios.ListarAsync(hogarId, dispositivoId, ct);

    public async Task<ResultadoHorario> GuardarAsync(int hogarId, int? usuarioId, int dispositivoId, int? horarioId, SolicitudHorario s,
        CancellationToken ct)
    {
        var r = await horarios.GuardarAsync(hogarId, usuarioId, dispositivoId, horarioId, s, Ahora, ct);
        switch (r.Resultado)
        {
            case "OK":
                var lista = await horarios.ListarAsync(hogarId, dispositivoId, ct);
                return lista?.FirstOrDefault(h => h.HorarioId == r.HorarioId) is { } h
                    ? new ResultadoHorario.Ok(h)
                    : new ResultadoHorario.NoEncontrado();
            case "PROTEGIDO":
                return new ResultadoHorario.Rechazado("protegido", "Un horario no puede apagar un equipo protegido.");
            case "NO_CONTROLABLE":
                return new ResultadoHorario.Rechazado("no-controlable", "El equipo no admite control remoto o no está habilitado.");
            case "CONFLICTO":
                return new ResultadoHorario.Conflicto("horario-contradictorio",
                    "Ya hay otro horario activo del equipo a la misma hora en alguno de esos días.");
            default:
                return new ResultadoHorario.NoEncontrado();
        }
    }

    public async Task<bool> EliminarAsync(int hogarId, int? usuarioId, int dispositivoId, int horarioId, CancellationToken ct) =>
        await horarios.EliminarAsync(hogarId, usuarioId, dispositivoId, horarioId, ct) == "OK";

    /// <summary>Un ciclo del trabajador: ejecuta las ocurrencias vencidas, avisa y publica los comandos creados.</summary>
    public async Task EjecutarPendientesAsync(CancellationToken ct)
    {
        foreach (var e in await horarios.EjecutarPendientesAsync(Ahora, ct))
        {
            try
            {
                await notifier.ComandoCambiadoAsync(e.HogarId, null,
                    new ComandoEvento(e.ComandoId, e.DispositivoId, e.Accion, "horario", "pendiente", null, false, Contextos.De(null)), ct);
                await publicador.PublicarAsync(e.ComandoId, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // El comando ya está en el outbox: el trabajador de comandos lo reenvía.
                LogAvisoFallido(logger, ex, e.ComandoId);
            }
        }
    }

    /// <summary>
    /// Horarios de las demostraciones vigentes: ejecuta las ocurrencias que su reloj virtual ya alcanzó y avisa los
    /// comandos en el contexto de cada sesión.
    /// </summary>
    public async Task EjecutarDemostracionesAsync(CancellationToken ct)
    {
        foreach (var e in await horarios.EjecutarDemostracionesAsync(Ahora, ct))
        {
            try
            {
                await notifier.ComandoCambiadoAsync(e.HogarId, e.SesionSimulacionId,
                    new ComandoEvento(e.ComandoId, e.DispositivoId, e.Accion, "horario", "pendiente", null, false, Contextos.De(e.SesionSimulacionId)), ct);
                await publicador.PublicarAsync(e.ComandoId, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogAvisoFallido(logger, ex, e.ComandoId);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "No se pudo avisar o publicar el comando {ComandoId} de un horario; se reintenta")]
    private static partial void LogAvisoFallido(ILogger logger, Exception ex, Guid comandoId);
}
