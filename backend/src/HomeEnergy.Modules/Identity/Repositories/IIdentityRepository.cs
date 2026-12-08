using HomeEnergy.Modules.Identity.Models;

namespace HomeEnergy.Modules.Identity.Repositories;

public sealed record ResultadoRegistroSp(string Resultado, int? UsuarioId, int? HogarId);

public sealed record FalloLogin(byte IntentosFallidos, DateTime? BloqueoHastaUtc);

public sealed record SesionValidada(bool Valida, string? Motivo, int? UsuarioId, string? Rol, int? HogarId);

public sealed record SesionRefrescada(Guid SesionId, int UsuarioId, string Rol, int? HogarId);

/// <summary>SPs de identidad (0006, 0009): cuentas, intentos, sesiones, recuperación y eliminación.</summary>
public interface IIdentityRepository
{
    Task<UsuarioIdentity?> ObtenerPorCorreoAsync(string correo, CancellationToken ct);
    Task<UsuarioIdentity?> ObtenerPorIdAsync(int usuarioId, CancellationToken ct);
    Task<ResultadoRegistroSp> RegistrarAsync(string nombre, string correo, string hashContrasena, DateTime avisoAceptadoUtc, CancellationToken ct);
    /// <summary>Con <paramref name="hashAnterior"/>, solo escribe si el hash actual sigue siendo ese.</summary>
    Task ActualizarAsync(int usuarioId, string nombre, string hashContrasena, string? hashAnterior, CancellationToken ct);
    Task<FalloLogin> RegistrarFalloAsync(int usuarioId, CancellationToken ct);
    /// <summary>Reinicia el contador; devuelve <c>true</c> si la cuenta quedó bloqueada mientras se verificaba.</summary>
    Task<bool> RegistrarExitoAsync(int usuarioId, CancellationToken ct);
    Task CrearSesionAsync(Guid sesionId, int usuarioId, byte[] hashRefresh, CancellationToken ct);
    /// <summary>Crea la sesión solo si el hash verificado sigue vigente y la cuenta está activa y sin bloqueo.</summary>
    Task<bool> CrearSesionVerificadaAsync(Guid sesionId, int usuarioId, byte[] hashRefresh, string hashContrasena, CancellationToken ct);
    Task<SesionValidada> ValidarSesionAsync(Guid sesionId, bool tocarActividad, CancellationToken ct);
    Task<SesionRefrescada?> RefrescarSesionAsync(byte[] hashActual, byte[] hashNuevo, CancellationToken ct);
    Task RevocarSesionAsync(Guid sesionId, CancellationToken ct);
    Task<IReadOnlyList<Guid>> RevocarSesionesUsuarioAsync(int usuarioId, CancellationToken ct);
    Task CrearTokenRecuperacionAsync(int usuarioId, byte[] hashToken, CancellationToken ct);
    /// <summary>OK | VENCIDO | USADO | INVALIDO.</summary>
    Task<string> ConsumirTokenRecuperacionAsync(byte[] hashToken, string nuevoHash, CancellationToken ct);
    /// <summary>Elimina la cuenta y sus datos (RF-29); devuelve los dispositivos eliminados.</summary>
    Task<IReadOnlyList<int>> EliminarCuentaAsync(int usuarioId, CancellationToken ct);
    Task<int> AsegurarAdminAsync(string nombre, string correo, string hashContrasena, CancellationToken ct);
}
