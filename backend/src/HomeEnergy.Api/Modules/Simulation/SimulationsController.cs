using HomeEnergy.Api.Security;
using HomeEnergy.Modules.Simulation.BusinessLogic;
using HomeEnergy.Modules.Simulation.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HomeEnergy.Api.Modules.Simulation;

/// <summary>Solicitud de POST /simulations: 1 a 6 dispositivos, velocidad 1|60|360|1440 e inicio virtual (UTC) opcional.</summary>
public sealed record SimulacionRequest(IReadOnlyList<int>? DeviceIds, int Velocidad, DateTime? InicioVirtualUtc);

public sealed record DispositivoSimulacionResponse(int DispositivoId, string EstadoSensor, string Escenario, DateTime? UltimaLecturaUtc);

/// <summary>Estado de una demostración (XVI-F-5). instanteRealUtc es la hora del servidor al responder.</summary>
public sealed record SimulacionResponse(
    Guid Id,
    string Estado,
    int VelocidadSolicitada,
    decimal? VelocidadEfectiva,
    DateTime InicioVirtualUtc,
    DateTime? InstanteVirtualUtc,
    DateTime InstanteRealUtc,
    DateTime? FinUtc,
    IReadOnlyList<DispositivoSimulacionResponse> Dispositivos)
{
    public static SimulacionResponse De(SesionSimulacion s, IReadOnlyList<DispositivoSesion> d, DateTime ahora) =>
        new(s.Id, s.Estado, s.Velocidad, s.VelocidadEfectiva, s.InicioVirtualUtc, s.InstanteVirtualUtc, ahora, s.FinUtc,
            [.. d.Select(x => new DispositivoSimulacionResponse(x.DispositivoId, x.EstadoSensor, x.Escenario, x.UltimaLecturaUtc))]);
}

/// <summary>Demostraciones aceleradas del hogar autenticado (CU-09; RF-35, RNF-16). Sesión de otro hogar → 404.</summary>
[ApiController]
[Route("api/v1/simulations")]
[Authorize(Policy = Politicas.Hogar)]
public sealed class SimulationsController(SimulacionesService simulaciones, TimeProvider time) : ControllerBase
{
    [HttpPost]
    [ProducesResponseType<SimulacionResponse>(StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Create(SimulacionRequest req, CancellationToken ct)
    {
        var r = await simulaciones.CrearAsync(User.HogarId(), req.DeviceIds, req.Velocidad, req.InicioVirtualUtc, ct);
        return r is ResultadoSimulacion.Ok ok
            ? Accepted($"/api/v1/simulations/{ok.Sesion.Id}", Respuesta(ok))
            : Resultado(r);
    }

    /// <summary>La sesión vigente (iniciando o activa) del hogar; 204 si no hay.</summary>
    [HttpGet("active")]
    [ProducesResponseType<SimulacionResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Active(CancellationToken ct) =>
        await simulaciones.ActivaAsync(User.HogarId(), ct) is ResultadoSimulacion.Ok ok ? Ok(Respuesta(ok)) : NoContent();

    [HttpGet("{id:guid}")]
    [ProducesResponseType<SimulacionResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct) => Resultado(await simulaciones.ObtenerAsync(User.HogarId(), id, ct));

    /// <summary>Detiene la demostración: queda cerrada y rechaza nuevas lecturas. Repetirlo no cambia nada.</summary>
    [HttpPost("{id:guid}/stop")]
    [ProducesResponseType<SimulacionResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Stop(Guid id, CancellationToken ct) => Resultado(await simulaciones.DetenerAsync(User.HogarId(), id, ct));

    /// <summary>Borra una demostración terminada con sus mediciones, acumulados y copias.</summary>
    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct) =>
        await simulaciones.EliminarAsync(User.HogarId(), id, ct) is { } r ? Resultado(r) : NoContent();

    private SimulacionResponse Respuesta(ResultadoSimulacion.Ok ok) => SimulacionResponse.De(ok.Sesion, ok.Dispositivos, time.GetUtcNow().UtcDateTime);

    private IActionResult Resultado(ResultadoSimulacion r)
    {
        switch (r)
        {
            case ResultadoSimulacion.Ok ok:
                return Ok(Respuesta(ok));
            case ResultadoSimulacion.Invalido inv:
                foreach (var (campo, mensajes) in inv.Errores)
                    foreach (var m in mensajes)
                        ModelState.AddModelError(campo, m);
                return ValidationProblem(ModelState);
            case ResultadoSimulacion.Conflicto c:
                return Problem(statusCode: StatusCodes.Status409Conflict, title: c.Motivo);
            default:
                return Problem(statusCode: StatusCodes.Status404NotFound, title: "Demostración no encontrada.");
        }
    }
}
