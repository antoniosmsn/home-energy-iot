using System.ComponentModel.DataAnnotations;
using System.Globalization;
using HomeEnergy.Api.Infrastructure;
using HomeEnergy.Api.Security;
using HomeEnergy.Modules.Automation.BusinessLogic;
using HomeEnergy.Modules.Automation.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HomeEnergy.Api.Modules.Automation;

/// <summary>Cuerpo de POST y PUT /devices/{id}/schedules (RF-23). Hora local "HH:mm" de 00:00 a 23:59.</summary>
public sealed class HorarioRequest : IValidatableObject
{
    [Required(ErrorMessage = "Indique la acción: encender o apagar.")]
    public string Accion { get; init; } = "";

    [Range(1, 127, ErrorMessage = "Seleccione al menos un día de la semana.")]
    public int DiasSemana { get; init; }

    [Required(ErrorMessage = "Indique la hora (HH:mm).")]
    public string Hora { get; init; } = "";

    public bool Activo { get; init; } = true;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!string.IsNullOrEmpty(Accion) && !Acciones.Valida(Accion))
            yield return new ValidationResult("La acción debe ser encender o apagar.", [nameof(Accion)]);
        if (!string.IsNullOrEmpty(Hora) && HoraLocal() is null)
            yield return new ValidationResult("La hora debe tener el formato HH:mm entre 00:00 y 23:59.", [nameof(Hora)]);
    }

    public TimeSpan? HoraLocal() =>
        TimeOnly.TryParseExact(Hora, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t.ToTimeSpan() : null;

    public SolicitudHorario Solicitud() => new(Accion, (byte)DiasSemana, HoraLocal()!.Value, Activo);
}

public sealed record HorarioResponse(int HorarioId, int DispositivoId, string Accion, int DiasSemana, string Hora, bool Activo)
{
    public static HorarioResponse De(Horario h) =>
        new(h.HorarioId, h.DispositivoId, h.Accion, h.DiasSemana, h.Hora.ToString(@"hh\:mm", CultureInfo.InvariantCulture), h.Activo);
}

/// <summary>Horarios de encendido y apagado de un dispositivo del hogar (RF-23).</summary>
[ApiController]
[Route("api/v1/devices/{id:int}/schedules")]
[Authorize(Policy = Politicas.Hogar)]
public sealed class SchedulesController(HorariosService horarios) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<HorarioResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> List(int id, CancellationToken ct) =>
        await horarios.ListarAsync(User.HogarId(), id, ct) is { } lista
            ? Ok(lista.Select(HorarioResponse.De).ToList())
            : NoEncontrado();

    [HttpPost]
    [ProducesResponseType<HorarioResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> Create(int id, HorarioRequest req, CancellationToken ct) =>
        Resultado(await horarios.GuardarAsync(User.HogarId(), User.UsuarioId(), id, null, req.Solicitud(), ct), id, creado: true);

    [HttpPut("{horarioId:int}")]
    [ProducesResponseType<HorarioResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> Update(int id, int horarioId, HorarioRequest req, CancellationToken ct) =>
        Resultado(await horarios.GuardarAsync(User.HogarId(), User.UsuarioId(), id, horarioId, req.Solicitud(), ct), id, creado: false);

    [HttpDelete("{horarioId:int}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(int id, int horarioId, CancellationToken ct) =>
        await horarios.EliminarAsync(User.HogarId(), User.UsuarioId(), id, horarioId, ct) ? NoContent() : NoEncontrado();

    private IActionResult Resultado(ResultadoHorario r, int id, bool creado) => r switch
    {
        ResultadoHorario.Ok { Horario: var h } when creado => Created($"/api/v1/devices/{id}/schedules/{h.HorarioId}", HorarioResponse.De(h)),
        ResultadoHorario.Ok { Horario: var h } => Ok(HorarioResponse.De(h)),
        ResultadoHorario.Rechazado x => Problem(statusCode: StatusCodes.Status422UnprocessableEntity, title: x.Mensaje, type: Problemas.Tipo(x.Codigo)),
        ResultadoHorario.Conflicto x => Problem(statusCode: StatusCodes.Status409Conflict, title: x.Mensaje, type: Problemas.Tipo(x.Codigo)),
        _ => NoEncontrado(),
    };

    private ObjectResult NoEncontrado() => Problem(statusCode: StatusCodes.Status404NotFound, title: "Dispositivo u horario no encontrado.");
}
