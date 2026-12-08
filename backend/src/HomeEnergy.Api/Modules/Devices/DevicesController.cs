using HomeEnergy.Api.Infrastructure;
using HomeEnergy.Api.Security;
using HomeEnergy.Modules.Devices.BusinessLogic;
using HomeEnergy.Modules.Devices.Repositories;
using HomeEnergy.Modules.Households.Repositories;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HomeEnergy.Api.Modules.Devices;

/// <summary>Hogar de la persona autenticada (XVI-F-3; RF-04).</summary>
[ApiController]
[Route("api/v1/household")]
[Authorize(Policy = Politicas.Hogar)]
public sealed class HouseholdController(IHogarRepository hogares) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<HogarResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(CancellationToken ct) =>
        await hogares.ObtenerAsync(User.HogarId(), ct) is { } h ? Ok(new HogarResponse(h.HogarId)) : NotFound();
}

/// <summary>Tipos activos del catálogo para registrar dispositivos (RF-33).</summary>
[ApiController]
[Route("api/v1/device-types")]
[Authorize(Policy = Politicas.Hogar)]
public sealed class DeviceTypesController(ITipoDispositivoRepository tipos) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<TipoDispositivoResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(CancellationToken ct) =>
        Ok((await tipos.ListarAsync(soloActivos: true, ct)).Select(TipoDispositivoResponse.De));
}

/// <summary>Dispositivos del hogar (XVI-F-3; CU-02; RF-05, RF-06). Un dispositivo de otro hogar responde 404 (CP-10).</summary>
[ApiController]
[Route("api/v1/devices")]
[Authorize(Policy = Politicas.Hogar)]
public sealed class DevicesController(DevicesService devices) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<DispositivoResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List(CancellationToken ct) =>
        Ok((await devices.ListarAsync(User.HogarId(), ct)).Select(DispositivoResponse.De));

    [HttpGet("{id:int}")]
    [ProducesResponseType<DispositivoResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(int id, CancellationToken ct) =>
        await devices.ObtenerAsync(User.HogarId(), id, ct) is { } d ? Ok(DispositivoResponse.De(d)) : NoEncontrado();

    [HttpPost]
    [ProducesResponseType<DispositivoResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Create(DispositivoRequest req, CancellationToken ct) =>
        Resultado(await devices.CrearAsync(User.HogarId(), req.Solicitud(), ct), creado: true);

    [HttpPut("{id:int}")]
    [ProducesResponseType<DispositivoResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Update(int id, DispositivoUpdateRequest req, CancellationToken ct) =>
        Resultado(await devices.ActualizarAsync(User.HogarId(), id, req.Revision, req.Solicitud(), ct), creado: false);

    /// <summary>Perfil de simulación y escenario con la revisión vigente (RF-07).</summary>
    [HttpGet("{id:int}/profile")]
    [ProducesResponseType<PerfilDispositivoResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetProfile(int id, CancellationToken ct) =>
        await devices.ObtenerAsync(User.HogarId(), id, ct) is { } d ? Ok(PerfilDispositivoResponse.De(d)) : NoEncontrado();

    /// <summary>Cambia perfil y escenario; el sensor queda pendiente hasta que el simulador confirme la nueva revisión (RF-32).</summary>
    [HttpPut("{id:int}/profile")]
    [ProducesResponseType<PerfilDispositivoResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UpdateProfile(int id, PerfilUpdateRequest req, CancellationToken ct)
    {
        var r = await devices.ActualizarPerfilAsync(User.HogarId(), id, req.Revision, req.Perfil(), req.Escenario, ct);
        return r is ResultadoDispositivo.Ok ok ? Ok(PerfilDispositivoResponse.De(ok.Dispositivo)) : Resultado(r, creado: false);
    }

    /// <summary>Límite diario del dispositivo (RF-17); aplica desde la siguiente muestra.</summary>
    [HttpPut("{id:int}/limit")]
    [ProducesResponseType<DispositivoResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateLimit(int id, LimiteRequest req, CancellationToken ct) =>
        Resultado(await devices.GuardarLimiteAsync(User.HogarId(), User.UsuarioId(), id, req.KWhDiarios, req.Fuente, ct), creado: false);

    /// <summary>Control remoto y apagado automático (RF-24, RF-25). Un tipo protegido rechaza el apagado automático (CP-09).</summary>
    [HttpPut("{id:int}/control")]
    [ProducesResponseType<DispositivoResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> UpdateControl(int id, ControlRequest req, CancellationToken ct) =>
        Resultado(await devices.GuardarControlAsync(User.HogarId(), User.UsuarioId(), id, req.ControlRemotoHabilitado, req.ApagadoAutomatico, ct), creado: false);

    /// <summary>Baja lógica: conserva mediciones y comandos anteriores (RF-06).</summary>
    [HttpDelete("{id:int}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(int id, CancellationToken ct) =>
        await devices.EliminarAsync(User.HogarId(), id, ct) ? NoContent() : NoEncontrado();

    private IActionResult Resultado(ResultadoDispositivo r, bool creado)
    {
        switch (r)
        {
            case ResultadoDispositivo.Ok ok:
                var dto = DispositivoResponse.De(ok.Dispositivo);
                return creado ? Created($"/api/v1/devices/{dto.DispositivoId}", dto) : Ok(dto);
            case ResultadoDispositivo.Conflicto c:
                return Problem(statusCode: StatusCodes.Status409Conflict, title: "El dispositivo cambió mientras lo editaba.",
                    detail: $"Recargue los datos: la revisión actual es {c.RevisionActual}.");
            case ResultadoDispositivo.Rechazado rechazo:
                return Problem(statusCode: StatusCodes.Status422UnprocessableEntity, title: rechazo.Mensaje, type: Problemas.Tipo(rechazo.Codigo));
            case ResultadoDispositivo.Invalido inv:
                foreach (var (campo, mensajes) in inv.Errores)
                    foreach (var m in mensajes)
                        ModelState.AddModelError(campo, m);
                return ValidationProblem(ModelState);
            default:
                return NoEncontrado();
        }
    }

    private ObjectResult NoEncontrado() => Problem(statusCode: StatusCodes.Status404NotFound, title: "Dispositivo no encontrado.");
}
