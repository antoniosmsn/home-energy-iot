namespace HomeEnergy.Modules.Identity.BusinessLogic;

/// <summary>Cierra las conexiones de tiempo real de sesiones revocadas (RNF-06: la revocación aplica también a SignalR).</summary>
public interface IConexionesTiempoReal
{
    void CerrarSesiones(IEnumerable<Guid> sesiones);
    void CerrarUsuario(int usuarioId);
}
