using Microsoft.Data.SqlClient;

namespace HomeEnergy.DataAccess;

public sealed class SqlConnectionFactory(string connectionString) : ISqlConnectionFactory
{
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
