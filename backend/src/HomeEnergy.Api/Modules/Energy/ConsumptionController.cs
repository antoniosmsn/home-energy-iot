using HomeEnergy.Api.Security;
using HomeEnergy.Modules.Energy.BusinessLogic;
using HomeEnergy.Modules.Energy.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HomeEnergy.Api.Modules.Energy;

/// <summary>Filtros de período y contexto (XVI-F-4): period=day|month, date=AAAA-MM-DD (local), deviceId y sesionSimulacionId opcionales.</summary>
public sealed class ConsumoQuery
{
    [FromQuery(Name = "period")] public string? Period { get; init; }
    [FromQuery(Name = "date")] public string? Date { get; init; }
    [FromQuery(Name = "deviceId")] public int? DeviceId { get; init; }
    [FromQuery(Name = "sesionSimulacionId")] public Guid? SesionSimulacionId { get; init; }

    public FiltroConsumo Filtro() => new(Period, Date, DeviceId, SesionSimulacionId);
}

/// <summary>Consumo del hogar autenticado (CU-04, CU-05; RF-12, RF-13, RF-14, RF-28). Otro hogar o sesión ajena → 404.</summary>
[ApiController]
[Route("api/v1/consumption")]
[Authorize(Policy = Politicas.Hogar)]
public sealed class ConsumptionController(EnergyService energy) : ControllerBase
{
    [HttpGet("current")]
    [ProducesResponseType<ResumenActual>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Current(CancellationToken ct) => Ok(await energy.ActualAsync(User.HogarId(), ct));

    [HttpGet("history")]
    [ProducesResponseType<HistorialConsumo>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> History([FromQuery] ConsumoQuery q, CancellationToken ct) =>
        Resultado(await energy.HistorialAsync(User.HogarId(), q.Filtro(), ct));

    [HttpGet("comparison")]
    [ProducesResponseType<ComparacionConsumo>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Comparison([FromQuery] ConsumoQuery q, CancellationToken ct) =>
        Resultado(await energy.ComparacionAsync(User.HogarId(), q.Filtro(), ct));

    [HttpGet("cost")]
    [ProducesResponseType<CostoConsumo>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Cost([FromQuery] ConsumoQuery q, CancellationToken ct) =>
        Resultado(await energy.CostoAsync(User.HogarId(), q.Filtro(), ct));

    private IActionResult Resultado<T>(ResultadoConsulta<T> r)
    {
        switch (r)
        {
            case ResultadoConsulta<T>.Ok ok:
                return Ok(ok.Valor);
            case ResultadoConsulta<T>.Invalido inv:
                foreach (var (campo, mensajes) in inv.Errores)
                    foreach (var m in mensajes)
                        ModelState.AddModelError(campo, m);
                return ValidationProblem(ModelState);
            case ResultadoConsulta<T>.NoEncontrado nf:
                return Problem(statusCode: StatusCodes.Status404NotFound, title: nf.Motivo);
            default:
                throw new InvalidOperationException();
        }
    }
}
