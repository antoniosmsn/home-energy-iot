using System.ComponentModel.DataAnnotations;
using HomeEnergy.Api.Infrastructure;
using HomeEnergy.Api.Security;
using HomeEnergy.Modules;
using HomeEnergy.Modules.Automation.BusinessLogic;
using HomeEnergy.Modules.Automation.Models;
using HomeEnergy.Modules.Automation.Repositories;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HomeEnergy.Api.Modules.Automation;

/// <summary>POST /devices/{id}/commands (XVI-F-5).</summary>
public sealed class ComandoRequest : IValidatableObject
{
    [Required(ErrorMessage = "Indique la acción: encender o apagar.")]
    public string Accion { get; init; } = "";

    public bool ConfirmarDesbloqueo { get; init; }

    public Guid? RequestId { get; init; }

    public Guid? SesionSimulacionId { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!string.IsNullOrEmpty(Accion) && !Acciones.Valida(Accion))
            yield return new ValidationResult("La acción debe ser encender o apagar.", [nameof(Accion)]);
    }
}

public sealed record ComandoAceptadoResponse(Guid ComandoId, string Estado, string Origen, string Accion, DateTime EnviadoUtc);

public sealed record ComandoResponse(Guid ComandoId, int DispositivoId, string Dispositivo, Guid? SesionSimulacionId, string Accion, string Origen,
    string Estado, long Secuencia, DateTime CreadoUtc, DateTime? AcuseUtc, bool AcuseTardio, bool? EstadoConfirmado, string? Motivo)
{
    public static ComandoResponse De(Comando c) =>
        new(c.ComandoId, c.DispositivoId, c.Dispositivo, c.SesionSimulacionId, c.Accion, c.Origen, c.Estado, c.Secuencia, Utc(c.CreadoUtc),
            c.AcuseUtc is { } a ? Utc(a) : null, c.AcuseTardio, c.EstadoConfirmado, c.Motivo);

    private static DateTime Utc(DateTime d) => DateTime.SpecifyKind(d, DateTimeKind.Utc);
}

public sealed class ComandosQuery
{
    public int? DeviceId { get; init; }
    public DateTime? Desde { get; init; }
    public DateTime? Hasta { get; init; }
    public Guid? SesionSimulacionId { get; init; }

    [Range(1, int.MaxValue, ErrorMessage = "page inicia en 1.")]
    public int Page { get; init; } = 1;

    [Range(1, 100, ErrorMessage = "pageSize debe estar entre 1 y 100.")]
    public int PageSize { get; init; } = 20;
}

/// <summary>Control manual de dispositivos (RF-24). El backend verifica permiso y estado; la PWA no es la única barrera.</summary>
[ApiController]
[Route("api/v1/devices/{id:int}/commands")]
[Authorize(Policy = Politicas.Hogar)]
public sealed class DeviceCommandsController(ComandosService comandos) : ControllerBase
{
    [HttpPost]
    [ProducesResponseType<ComandoAceptadoResponse>(StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> Create(int id, ComandoRequest req, CancellationToken ct)
    {
        var r = await comandos.SolicitarAsync(User.HogarId(), id,
            new SolicitudComando(req.Accion, req.ConfirmarDesbloqueo, req.RequestId, req.SesionSimulacionId), ct);
        return r switch
        {
            ResultadoComando.Aceptado { Comando: var c } => Accepted($"/api/v1/commands/{c.ComandoId}",
                new ComandoAceptadoResponse(c.ComandoId!.Value, c.Estado!, c.Origen!, c.Accion!, DateTime.SpecifyKind(c.CreadoUtc!.Value, DateTimeKind.Utc))),
            ResultadoComando.Rechazado x => Problem(statusCode: StatusCodes.Status422UnprocessableEntity, title: x.Mensaje, type: Problemas.Tipo(x.Codigo)),
            ResultadoComando.Conflicto x => Problem(statusCode: StatusCodes.Status409Conflict, title: x.Mensaje, type: Problemas.Tipo(x.Codigo)),
            _ => Problem(statusCode: StatusCodes.Status404NotFound, title: "Dispositivo no encontrado."),
        };
    }
}

/// <summary>Historial y estado de los comandos (RF-31). Sin <c>sesionSimulacionId</c> se usa solo el contexto normal.</summary>
[ApiController]
[Route("api/v1/commands")]
[Authorize(Policy = Politicas.Hogar)]
public sealed class CommandsController(IComandoRepository comandos) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<Pagina<ComandoResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] ComandosQuery q, CancellationToken ct)
    {
        var p = await comandos.ListarAsync(User.HogarId(), new FiltroComandos(q.DeviceId, Utc(q.Desde), Utc(q.Hasta), q.SesionSimulacionId, q.Page, q.PageSize), ct);
        return Ok(new Pagina<ComandoResponse>([.. p.Items.Select(ComandoResponse.De)], p.Total, p.Page, p.PageSize));
    }

    [HttpGet("{comandoId:guid}")]
    [ProducesResponseType<ComandoResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(Guid comandoId, CancellationToken ct) =>
        await comandos.ObtenerAsync(User.HogarId(), comandoId, ct) is { } c
            ? Ok(ComandoResponse.De(c))
            : Problem(statusCode: StatusCodes.Status404NotFound, title: "Comando no encontrado.");

    // Las fechas de la consulta se interpretan en UTC (con Z o desplazamiento explícito).
    private static DateTime? Utc(DateTime? d) => d is { } v ? (v.Kind == DateTimeKind.Local ? v.ToUniversalTime() : DateTime.SpecifyKind(v, DateTimeKind.Utc)) : null;
}
