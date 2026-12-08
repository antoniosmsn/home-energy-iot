namespace HomeEnergy.Modules.Identity.Models;

/// <summary>Usuario de ASP.NET Core Identity respaldado por <c>identity.Usuario</c> (XVI-A). El correo es el nombre de usuario.</summary>
public sealed class UsuarioIdentity
{
    public int UsuarioId { get; set; }
    public string Correo { get; set; } = "";
    public string Nombre { get; set; } = "";
    public string Rol { get; set; } = Roles.UsuarioHogar;
    public bool Activo { get; set; } = true;
    public int? HogarId { get; set; }
    public string HashContrasena { get; set; } = "";
    /// <summary>Bloqueo temporal vigente según el reloj de SQL Server (RNF-06).</summary>
    public bool Bloqueado { get; set; }
    public DateTime AvisoAceptadoUtc { get; set; }
    /// <summary>Hash leído de la base antes de un cambio en memoria; el almacén solo escribe si sigue vigente.</summary>
    public string? HashAnterior { get; set; }
}
