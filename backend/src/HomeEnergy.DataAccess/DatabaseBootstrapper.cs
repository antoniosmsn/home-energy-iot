using Microsoft.Data.SqlClient;

namespace HomeEnergy.DataAccess;

/// <summary>Crea la base indicada en la cadena de conexión si todavía no existe (primer arranque en desarrollo).</summary>
public static class DatabaseBootstrapper
{
    public static async Task EnsureDatabaseAsync(string connectionString, CancellationToken cancellationToken)
    {
        var builder = new SqlConnectionStringBuilder(connectionString);
        var nombre = builder.InitialCatalog;
        if (string.IsNullOrWhiteSpace(nombre))
            throw new InvalidOperationException("La cadena de conexión no indica la base de datos (Initial Catalog).");
        builder.InitialCatalog = "master";
        await using var conn = new SqlConnection(builder.ConnectionString);
        await conn.OpenAsync(cancellationToken);
        await using var cmd = new SqlCommand("""
            IF DB_ID(@nombre) IS NULL
            BEGIN
                DECLARE @sql nvarchar(400) = N'CREATE DATABASE ' + QUOTENAME(@nombre);
                EXEC sys.sp_executesql @sql;
            END
            """, conn);
        cmd.Parameters.AddWithValue("@nombre", nombre);
        try
        {
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }
        catch (SqlException ex) when (ex.Number == 1801)
        {
            // Otra instancia la creó entre la consulta y el CREATE DATABASE: el resultado es el mismo.
        }
    }
}
