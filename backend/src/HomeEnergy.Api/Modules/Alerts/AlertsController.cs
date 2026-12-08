using HomeEnergy.Api.Security;
using HomeEnergy.Modules.Alerts.Models;
using HomeEnergy.Modules.Alerts.Repositories;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HomeEnergy.Api.Modules.Alerts;

public sealed record AlertaResponse(int AlertaId, int DispositivoId, string Dispositivo, Guid? SesionSimulacionId, DateOnly DiaLocal, decimal LimiteKWh,
    decimal ConsumoKWh, DateTime CreadaUtc, bool Leida, DateTime? LeidaUtc)
{
    public static AlertaResponse De(Alerta a) =>
        new(a.AlertaId, a.DispositivoId, a.Dispositivo, a.SesionSimulacionId, DateOnly.FromDateTime(a.DiaLocal), a.LimiteKWh, a.ConsumoKWh,
            DateTime.SpecifyKind(a.CreadaUtc, DateTimeKind.Utc), a.LeidaUtc is not null,
            a.LeidaUtc is { } l ? DateTime.SpecifyKind(l, DateTimeKind.Utc) : null);
}

/// <summary>Historial de alertas del hogar (XVI-F-4; RF-19). Sin <c>sesionSimulacionId</c> se usa solo el contexto normal.</summary>
[ApiController]
[Route("api/v1/alerts")]
[Authorize(Policy = Politicas.Hogar)]
public sealed class AlertsController(IAlertaRepository alertas, TimeProvider time) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<AlertaResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] Guid? sesionSimulacionId, CancellationToken ct) =>
        Ok((await alertas.ListarAsync(User.HogarId(), sesionSimulacionId, ct)).Select(AlertaResponse.De));

    /// <summary>Marca la alerta como leída y la conserva en el historial.</summary>
    [HttpPatch("{id:int}/read")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> MarkRead(int id, CancellationToken ct) =>
        await alertas.MarcarLeidaAsync(User.HogarId(), id, time.GetUtcNow().UtcDateTime, ct)
            ? NoContent()
            : Problem(statusCode: StatusCodes.Status404NotFound, title: "Alerta no encontrada.");
}
