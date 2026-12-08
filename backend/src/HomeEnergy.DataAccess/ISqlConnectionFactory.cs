using Microsoft.Data.SqlClient;

namespace HomeEnergy.DataAccess;

/// <summary>Crea conexiones abiertas a la base del sistema. Los repositorios solo llaman stored procedures (H-001).</summary>
public interface ISqlConnectionFactory
{
    Task<SqlConnection> CreateAsync(CancellationToken cancellationToken);
}
