using HomeEnergy.Api.Security;
using HomeEnergy.Modules.Energy.BusinessLogic;
using HomeEnergy.Modules.Energy.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HomeEnergy.Api.Modules.Billing;

/// <summary>Recomendaciones de ahorro (RF-22). Sin <c>sesionSimulacionId</c> se usa el contexto normal.</summary>
[ApiController]
[Route("api/v1/recommendations")]
[Authorize(Policy = Politicas.Hogar)]
public sealed class RecommendationsController(RecomendacionesService recomendaciones) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<Recomendacion>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> List([FromQuery] Guid? sesionSimulacionId, CancellationToken ct) =>
        await recomendaciones.ListarAsync(User.HogarId(), sesionSimulacionId, ct) is { } lista
            ? Ok(lista)
            : Problem(statusCode: StatusCodes.Status404NotFound, title: "Sesión de demostración no encontrada.");
}
