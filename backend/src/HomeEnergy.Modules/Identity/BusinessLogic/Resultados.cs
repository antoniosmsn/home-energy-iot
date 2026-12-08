namespace HomeEnergy.Modules.Identity.BusinessLogic;

/// <summary>Sesión creada o renovada: datos para emitir el JWT y el secreto de refresco en claro (solo para la cookie).</summary>
public sealed record SesionIniciada(Guid SesionId, int UsuarioId, string Rol, int? HogarId, string RefreshToken);

public abstract record ResultadoRegistro
{
    public sealed record Ok(int UsuarioId, int HogarId) : ResultadoRegistro;
    public sealed record CorreoDuplicado : ResultadoRegistro;
    public sealed record Invalido(IReadOnlyDictionary<string, string[]> Errores) : ResultadoRegistro;
}

public abstract record ResultadoLogin
{
    public sealed record Ok(SesionIniciada Sesion) : ResultadoLogin;
    public sealed record CredencialesInvalidas : ResultadoLogin;
    public sealed record Bloqueada : ResultadoLogin;
    public sealed record CuentaInactiva : ResultadoLogin;
}

public enum ResultadoRestablecer
{
    Ok,
    Vencido,
    Usado,
    Invalido,
    ContrasenaInvalida,
}

public abstract record ResultadoEliminacion
{
    public sealed record Eliminada(IReadOnlyList<int> Dispositivos) : ResultadoEliminacion;
    public sealed record ContrasenaIncorrecta : ResultadoEliminacion;
    public sealed record Bloqueada : ResultadoEliminacion;
    public sealed record NoPermitida : ResultadoEliminacion;
}

public sealed record PerfilUsuario(int UsuarioId, string Nombre, string Correo, string Rol, int? HogarId);
