using Microsoft.Data.SqlClient;

namespace HomeEnergy.DataAccess;

public sealed class SqlConnectionFactory(string connectionString) : ISqlConnectionFactory
{
    // Todo acceso a datos pasa por esta fábrica: garantiza el mapeo datetime2 antes de la primera consulta.
    static SqlConnectionFactory() => DapperConfiguration.Apply();

    public async Task<SqlConnection> CreateAsync(CancellationToken cancellationToken)
    {
        var conn = new SqlConnection(connectionString);
        try
        {
            await conn.OpenAsync(cancellationToken);
            return conn;
        }
        catch
        {
            await conn.DisposeAsync();
            throw;
        }
    }
}
