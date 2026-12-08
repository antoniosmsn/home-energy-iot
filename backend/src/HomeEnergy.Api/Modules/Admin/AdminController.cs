using HomeEnergy.Api.Hubs;
using HomeEnergy.Api.Security;
using HomeEnergy.Integrations.Mqtt;
using HomeEnergy.Modules;
using HomeEnergy.Modules.Admin.BusinessLogic;
using HomeEnergy.Modules.Admin.Repositories;
using HomeEnergy.Modules.Audit.Repositories;
using HomeEnergy.Modules.Devices.BusinessLogic;
using HomeEnergy.Modules.Devices.Repositories;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HomeEnergy.Api.Modules.Admin;

/// <summary>
/// Supervisión administrativa (XVI-F-7; RF-33, RF-34; CU-20, CU-21). Solo rol Administrador; ninguna ruta expone
/// consumos, alertas, horarios, comandos ni tarifas de un hogar.
/// </summary>
[ApiController]
[Route("api/v1/admin")]
[Authorize(Policy = Politicas.Admin)]
public sealed partial class AdminController(
    IAdminRepository repo,
    AdminService admin,
    ITipoDispositivoRepository tipos,
    IBitacoraRepository bitacora,
    ISaludRepository salud,
    IMqttConnectionState mqtt,
    EstadoSimulador simulador,
    ConexionesHub conexiones,
    TimeProvider time,
    ILogger<AdminController> logger) : ControllerBase
{
    [HttpGet("users")]
    [ProducesResponseType<Pagina<UsuarioAdminResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Usuarios([FromQuery] PaginaQuery q, CancellationToken ct)
    {
        var p = await repo.ListarUsuariosAsync(q.Page, q.PageSize, ct);
        return Ok(new Pagina<UsuarioAdminResponse>([.. p.Items.Select(UsuarioAdminResponse.De)], p.Total, p.Page, p.PageSize));
    }

    /// <summary>Habilita o deshabilita una cuenta de hogar; deshabilitarla revoca sus sesiones y cierra su tiempo real.</summary>
    [HttpPatch("users/{id:int}/status")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> EstadoUsuario(int id, EstadoRequest req, CancellationToken ct) =>
        await admin.CambiarEstadoUsuarioAsync(id, req.Activo!.Value, User.UsuarioId(), ct) switch
        {
            ResultadoAdmin.Ok => NoContent(),
            ResultadoAdmin.NoPermitido => Problem(statusCode: StatusCodes.Status400BadRequest, title: "Las cuentas administradoras no se habilitan ni deshabilitan desde aquí."),
            _ => Problem(statusCode: StatusCodes.Status404NotFound, title: "Cuenta no encontrada."),
        };

    [HttpGet("device-types")]
    [ProducesResponseType<IReadOnlyList<TipoAdminResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Tipos(CancellationToken ct) =>
        Ok((await repo.ListarTiposAsync(ct)).Select(TipoAdminResponse.De));

    [HttpPost("device-types")]
    [ProducesResponseType<TipoAdminResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CrearTipo(TipoRequest req, CancellationToken ct)
    {
        if (AdminService.ValidarPeriodos(req.Datos(), out var datos) is { } error)
            return PeriodosInvalidos(error);
        var (r, id) = await admin.CrearTipoAsync(datos, User.UsuarioId(), ct);
        if (r != ResultadoAdmin.Ok)
            return NombreDuplicado();
        var tipo = (await tipos.ObtenerAsync(id!.Value, ct))!;
        return Created($"/api/v1/admin/device-types/{tipo.TipoId}", TipoAdminResponse.De(tipo));
    }

    /// <summary>Edita los valores sugeridos; los perfiles ya registrados no cambian (RF-33).</summary>
    [HttpPut("device-types/{id:int}")]
    [ProducesResponseType<TipoAdminResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> ActualizarTipo(int id, TipoRequest req, CancellationToken ct)
    {
        if (AdminService.ValidarPeriodos(req.Datos(), out var datos) is { } error)
            return PeriodosInvalidos(error);
        return await admin.ActualizarTipoAsync(id, datos, User.UsuarioId(), ct) switch
        {
            ResultadoAdmin.Ok => Ok(TipoAdminResponse.De((await tipos.ObtenerAsync(id, ct))!)),
            ResultadoAdmin.Duplicado => NombreDuplicado(),
            ResultadoAdmin.ProteccionFija => Problem(statusCode: StatusCodes.Status400BadRequest,
                title: "La protección de este tipo no se puede desactivar.", detail: "Refrigeradora, equipo médico, módem/router y alarma/cámaras son protegidos (RF-25)."),
            _ => TipoNoEncontrado(),
        };
    }

    /// <summary>Un tipo desactivado no se ofrece en nuevas altas; los dispositivos existentes no cambian.</summary>
    [HttpPatch("device-types/{id:int}/status")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> EstadoTipo(int id, EstadoRequest req, CancellationToken ct) =>
        await admin.CambiarEstadoTipoAsync(id, req.Activo!.Value, User.UsuarioId(), ct) == ResultadoAdmin.Ok ? NoContent() : TipoNoEncontrado();

    /// <summary>Disponibilidad de backend, SQL Server, broker y simulador (según el último simulator/status de Python).</summary>
    [HttpGet("health")]
    [ProducesResponseType<SaludAdminResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Salud(CancellationToken ct)
    {
        string estadoSql;
        try
        {
            await salud.PingAsync(ct);
            estadoSql = "ok";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogSqlNoDisponible(logger, ex);
            estadoSql = "error";
        }
        var (estadoSimulador, instancias) = simulador.Describir();
        return Ok(new SaludAdminResponse("ok", estadoSql, mqtt.Conectado ? "conectado" : "desconectado", estadoSimulador, instancias,
            conexiones.Cantidad, time.GetUtcNow().UtcDateTime));
    }

    /// <summary>Bitácora sanitizada (RNF-13), del evento más reciente al más antiguo.</summary>
    [HttpGet("logs")]
    [ProducesResponseType<Pagina<EventoBitacora>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Logs([FromQuery] PaginaQuery q, CancellationToken ct) =>
        Ok(await bitacora.ListarAsync(q.Page, q.PageSize, ct));

    private ObjectResult PeriodosInvalidos(string error)
    {
        ModelState.AddModelError("periodosUso", error);
        return (ObjectResult)ValidationProblem(ModelState);
    }

    private ObjectResult NombreDuplicado() => Problem(statusCode: StatusCodes.Status409Conflict, title: "Ya existe un tipo con ese nombre.");

    private ObjectResult TipoNoEncontrado() => Problem(statusCode: StatusCodes.Status404NotFound, title: "Tipo no encontrado.");

    [LoggerMessage(Level = LogLevel.Warning, Message = "SQL Server no responde (salud administrativa)")]
    private static partial void LogSqlNoDisponible(ILogger logger, Exception ex);
}
