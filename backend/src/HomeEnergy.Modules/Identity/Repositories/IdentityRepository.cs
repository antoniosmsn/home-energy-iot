using HomeEnergy.DataAccess;
using HomeEnergy.Modules.Identity.Models;

namespace HomeEnergy.Modules.Identity.Repositories;

public sealed class IdentityRepository(ISqlConnectionFactory db) : IIdentityRepository
{
    public Task<UsuarioIdentity?> ObtenerPorCorreoAsync(string correo, CancellationToken ct) =>
        db.SingleOrDefaultAsync<UsuarioIdentity>("[identity].PRC_USUARIO_GET_BY_CORREO", new { Correo = correo }, ct);

    public Task<UsuarioIdentity?> ObtenerPorIdAsync(int usuarioId, CancellationToken ct) =>
        db.SingleOrDefaultAsync<UsuarioIdentity>("[identity].PRC_USUARIO_GET_BY_ID", new { UsuarioId = usuarioId }, ct);

    public Task<ResultadoRegistroSp> RegistrarAsync(string nombre, string correo, string hashContrasena, DateTime avisoAceptadoUtc, CancellationToken ct) =>
        db.SingleAsync<ResultadoRegistroSp>("[identity].PRC_CUENTA_REGISTRAR",
            new { Nombre = nombre, Correo = correo, HashContrasena = hashContrasena, AvisoAceptadoUtc = avisoAceptadoUtc }, ct);

    public Task ActualizarAsync(int usuarioId, string nombre, string hashContrasena, string? hashAnterior, CancellationToken ct) =>
        db.ExecuteAsync("[identity].PRC_USUARIO_ACTUALIZAR",
            new { UsuarioId = usuarioId, Nombre = nombre, HashContrasena = hashContrasena, HashAnterior = hashAnterior }, ct);

    public Task<FalloLogin> RegistrarFalloAsync(int usuarioId, CancellationToken ct) =>
        db.SingleAsync<FalloLogin>("[identity].PRC_USUARIO_REGISTRAR_FALLO", new { UsuarioId = usuarioId }, ct);

    public Task<bool> RegistrarExitoAsync(int usuarioId, CancellationToken ct) =>
        db.SingleAsync<bool>("[identity].PRC_USUARIO_REGISTRAR_EXITO", new { UsuarioId = usuarioId }, ct);

    public Task CrearSesionAsync(Guid sesionId, int usuarioId, byte[] hashRefresh, CancellationToken ct) =>
        db.ExecuteAsync("[identity].PRC_SESION_CREAR", new { SesionId = sesionId, UsuarioId = usuarioId, HashRefresh = hashRefresh }, ct);

    public Task<bool> CrearSesionVerificadaAsync(Guid sesionId, int usuarioId, byte[] hashRefresh, string hashContrasena, CancellationToken ct) =>
        db.SingleAsync<bool>("[identity].PRC_SESION_CREAR_VERIFICADA",
            new { SesionId = sesionId, UsuarioId = usuarioId, HashRefresh = hashRefresh, HashContrasena = hashContrasena }, ct);

    public Task<SesionValidada> ValidarSesionAsync(Guid sesionId, bool tocarActividad, CancellationToken ct) =>
        db.SingleAsync<SesionValidada>("[identity].PRC_SESION_VALIDAR", new { SesionId = sesionId, TocarActividad = tocarActividad }, ct);

    public Task<SesionRefrescada?> RefrescarSesionAsync(byte[] hashActual, byte[] hashNuevo, CancellationToken ct) =>
        db.SingleOrDefaultAsync<SesionRefrescada>("[identity].PRC_SESION_REFRESCAR", new { HashRefreshActual = hashActual, HashRefreshNuevo = hashNuevo }, ct);

    public Task RevocarSesionAsync(Guid sesionId, CancellationToken ct) =>
        db.ExecuteAsync("[identity].PRC_SESION_REVOCAR", new { SesionId = sesionId }, ct);

    public Task<IReadOnlyList<Guid>> RevocarSesionesUsuarioAsync(int usuarioId, CancellationToken ct) =>
        db.ListAsync<Guid>("[identity].PRC_SESION_REVOCAR_USUARIO", new { UsuarioId = usuarioId }, ct);

    public Task CrearTokenRecuperacionAsync(int usuarioId, byte[] hashToken, CancellationToken ct) =>
        db.ExecuteAsync("[identity].PRC_TOKEN_RECUPERACION_CREAR", new { UsuarioId = usuarioId, HashToken = hashToken }, ct);

    public Task<string> ConsumirTokenRecuperacionAsync(byte[] hashToken, string nuevoHash, CancellationToken ct) =>
        db.SingleAsync<string>("[identity].PRC_TOKEN_RECUPERACION_CONSUMIR", new { HashToken = hashToken, NuevoHash = nuevoHash }, ct);

    public Task<IReadOnlyList<int>> EliminarCuentaAsync(int usuarioId, CancellationToken ct) =>
        db.ListAsync<int>("[identity].PRC_CUENTA_ELIMINAR", new { UsuarioId = usuarioId }, ct);

    public Task<int> AsegurarAdminAsync(string nombre, string correo, string hashContrasena, CancellationToken ct) =>
        db.SingleAsync<int>("[identity].PRC_ADMIN_ASEGURAR", new { Nombre = nombre, Correo = correo, HashContrasena = hashContrasena }, ct);
}
