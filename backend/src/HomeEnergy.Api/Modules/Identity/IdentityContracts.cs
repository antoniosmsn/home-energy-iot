using System.ComponentModel.DataAnnotations;
using HomeEnergy.Api.Infrastructure;
using HomeEnergy.Modules.Identity.BusinessLogic;

namespace HomeEnergy.Api.Modules.Identity;

// Contratos de identidad (XVI-F-2).

public sealed class RegistroRequest
{
    [Required(ErrorMessage = "El nombre es obligatorio.")]
    [StringLength(100, MinimumLength = 1, ErrorMessage = "El nombre debe tener entre 1 y 100 caracteres.")]
    public string Nombre { get; init; } = "";

    [Required(ErrorMessage = "El correo es obligatorio.")]
    [EmailAddress(ErrorMessage = "El correo no es válido.")]
    [StringLength(254, ErrorMessage = "El correo admite como máximo 254 caracteres.")]
    public string Correo { get; init; } = "";

    [Required(ErrorMessage = "La contraseña es obligatoria.")]
    [StringLength(PoliticaContrasena.Maximo, MinimumLength = PoliticaContrasena.Minimo, ErrorMessage = "La contraseña debe tener entre 12 y 128 caracteres.")]
    public string Contrasena { get; init; } = "";

    [DebeSerVerdadero(ErrorMessage = "Debe aceptar el aviso de privacidad para crear la cuenta.")]
    public bool AceptaPrivacidad { get; init; }
}

public sealed record RegistroResponse(int UsuarioId, int HogarId);

public sealed class LoginRequest
{
    [Required(ErrorMessage = "El correo es obligatorio.")]
    [StringLength(254)]
    public string Correo { get; init; } = "";

    [Required(ErrorMessage = "La contraseña es obligatoria.")]
    [StringLength(PoliticaContrasena.Maximo)]
    public string Contrasena { get; init; } = "";
}

public sealed record LoginResponse(string AccessToken, DateTime ExpiresUtc, string Rol, int? HogarId);

public sealed class RecuperacionRequest
{
    [Required(ErrorMessage = "El correo es obligatorio.")]
    [StringLength(254)]
    public string Correo { get; init; } = "";
}

public sealed class RestablecerRequest
{
    [Required(ErrorMessage = "El enlace de recuperación no es válido.")]
    [StringLength(100)]
    public string Token { get; init; } = "";

    [Required(ErrorMessage = "La contraseña es obligatoria.")]
    [StringLength(PoliticaContrasena.Maximo, MinimumLength = PoliticaContrasena.Minimo, ErrorMessage = "La contraseña debe tener entre 12 y 128 caracteres.")]
    public string NuevaContrasena { get; init; } = "";
}

public sealed class EliminarCuentaRequest
{
    [Required(ErrorMessage = "Confirme su contraseña.")]
    [StringLength(PoliticaContrasena.Maximo)]
    public string Contrasena { get; init; } = "";
}

public sealed record MensajeResponse(string Mensaje);
