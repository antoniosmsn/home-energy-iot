namespace HomeEnergy.Modules.Audit.Repositories;

/// <summary>Comprueba que SQL Server responde (endpoint de salud).</summary>
public interface ISaludRepository
{
    /// <summary>Devuelve la hora UTC del servidor; lanza una excepción si la base no responde.</summary>
    Task<DateTime> PingAsync(CancellationToken cancellationToken);
}
