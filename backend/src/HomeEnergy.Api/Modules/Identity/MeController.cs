using HomeEnergy.Api.Security;
using HomeEnergy.Modules.Identity.BusinessLogic;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HomeEnergy.Api.Modules.Identity;

/// <summary>Identidad de la sesión y eliminación de la cuenta (XVI-F-2; RF-29, CU-17).</summary>
[ApiController]
[Route("api/v1/me")]
[Authorize]
public sealed class MeController(AccountService cuentas) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<PerfilUsuario>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(CancellationToken ct) =>
        await cuentas.ObtenerPerfilAsync(User.UsuarioId(), ct) is { } perfil ? Ok(perfil) : Unauthorized();

    [HttpDelete]
    [Authorize(Policy = Politicas.Hogar)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Delete(EliminarCuentaRequest req, CancellationToken ct) =>
        await cuentas.EliminarCuentaAsync(User.UsuarioId(), req.Contrasena, ct) switch
        {
            ResultadoEliminacion.Eliminada => NoContent(),
            ResultadoEliminacion.ContrasenaIncorrecta => Problem(statusCode: StatusCodes.Status400BadRequest, title: "La contraseña no es correcta."),
            ResultadoEliminacion.Bloqueada => Problem(statusCode: StatusCodes.Status400BadRequest, title: "Cuenta bloqueada temporalmente.",
                detail: "Hubo cinco intentos fallidos consecutivos. Intente de nuevo en 15 minutos."),
            _ => Forbid(),
        };
}
