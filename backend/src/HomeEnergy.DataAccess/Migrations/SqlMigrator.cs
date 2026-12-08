using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;

namespace HomeEnergy.DataAccess.Migrations;

/// <summary>
/// Aplica los scripts numerados de <c>database/migrations</c> (sección XVI-E-5 del paper): tabla SchemaVersion con
/// checksum, una transacción por script, bloqueo exclusivo entre instancias y fallo si se altera un script aplicado.
/// Es la excepción explícita a la regla de acceso solo mediante SPs (hallazgo H-008).
/// </summary>
public sealed class SqlMigrator(string connectionString, string migrationsDirectory, ILogger<SqlMigrator> logger)
{
    private const string LockResource = "HomeEnergy.Migrations";
    private const int CommandTimeoutSeconds = 300;

    /// <summary>Aplica los scripts pendientes y devuelve cuántos aplicó.</summary>
    public async Task<int> ApplyAsync(CancellationToken cancellationToken)
    {
        var scripts = MigrationScript.LoadAll(migrationsDirectory);
        await using var conn = await OpenLockedAsync(cancellationToken);
        try
        {
            return await ApplyLockedAsync(conn, scripts, cancellationToken);
        }
        finally
        {
            await ReleaseLockAsync(conn);
        }
    }

    private async Task<int> ApplyLockedAsync(SqlConnection conn, IReadOnlyList<MigrationScript> scripts, CancellationToken cancellationToken)
    {

        await conn.ExecuteAsync(new CommandDefinition("""
            IF OBJECT_ID(N'dbo.SchemaVersion', N'U') IS NULL
            CREATE TABLE dbo.SchemaVersion (
                Version     int            NOT NULL CONSTRAINT PK_SchemaVersion PRIMARY KEY,
                Nombre      nvarchar(200)  NOT NULL,
                Checksum    varbinary(32)  NOT NULL,
                AplicadoUtc datetime2(3)   NOT NULL CONSTRAINT DF_SchemaVersion_AplicadoUtc DEFAULT SYSUTCDATETIME()
            );
            """, cancellationToken: cancellationToken));

        var applied = (await conn.QueryAsync<(int Version, byte[] Checksum)>(
                new CommandDefinition("SELECT Version, Checksum FROM dbo.SchemaVersion", cancellationToken: cancellationToken)))
            .ToDictionary(r => r.Version, r => r.Checksum);

        var count = 0;
        foreach (var script in scripts)
        {
            if (applied.TryGetValue(script.Version, out var checksum))
            {
                if (!checksum.AsSpan().SequenceEqual(script.Checksum))
                    throw new MigrationException(
                        $"El script ya aplicado '{script.Name}' fue modificado. Los scripts aplicados no se editan: cree uno nuevo.");
                continue;
            }

            await RunInTransactionAsync(conn, script, async (tx) =>
                await conn.ExecuteAsync(new CommandDefinition(
                    "INSERT INTO dbo.SchemaVersion (Version, Nombre, Checksum) VALUES (@Version, @Name, @Checksum)",
                    new { script.Version, script.Name, script.Checksum }, tx, cancellationToken: cancellationToken)),
                cancellationToken);
            logger.LogInformation("Migración aplicada: {Script}", script.Name);
            count++;
        }
        return count;
    }

    /// <summary>Ejecuta los scripts de datos de desarrollo. Deben ser idempotentes; no se registran en SchemaVersion.</summary>
    public async Task ApplySeedAsync(string seedDirectory, CancellationToken cancellationToken)
    {
        var scripts = MigrationScript.LoadAll(seedDirectory);
        await using var conn = await OpenLockedAsync(cancellationToken);
        try
        {
            foreach (var script in scripts)
            {
                await RunInTransactionAsync(conn, script, null, cancellationToken);
                logger.LogInformation("Semilla de desarrollo aplicada: {Script}", script.Name);
            }
        }
        finally
        {
            await ReleaseLockAsync(conn);
        }
    }

    // El pool de conexiones conserva la sesión al cerrar, y con ella el applock: hay que liberarlo explícitamente.
    private static async Task ReleaseLockAsync(SqlConnection conn)
    {
        if (conn.State == System.Data.ConnectionState.Open)
            await conn.ExecuteAsync("EXEC sp_releaseapplock @Resource = @Resource, @LockOwner = 'Session'", new { Resource = LockResource });
    }

    private async Task<SqlConnection> OpenLockedAsync(CancellationToken cancellationToken)
    {
        var conn = new SqlConnection(connectionString);
        await conn.OpenAsync(cancellationToken);
        var result = await conn.ExecuteScalarAsync<int>(new CommandDefinition("""
            DECLARE @r int;
            EXEC @r = sp_getapplock @Resource = @Resource, @LockMode = 'Exclusive', @LockOwner = 'Session', @LockTimeout = 120000;
            SELECT @r;
            """, new { Resource = LockResource }, commandTimeout: CommandTimeoutSeconds, cancellationToken: cancellationToken));
        if (result < 0)
        {
            await conn.DisposeAsync();
            throw new MigrationException($"No se obtuvo el bloqueo de migraciones (código {result}).");
        }
        return conn;
    }

    private static async Task RunInTransactionAsync(
        SqlConnection conn, MigrationScript script, Func<SqlTransaction, Task>? afterBatches, CancellationToken cancellationToken)
    {
        await using var tx = (SqlTransaction)await conn.BeginTransactionAsync(cancellationToken);
        try
        {
            foreach (var batch in script.Batches)
                await conn.ExecuteAsync(new CommandDefinition(batch, transaction: tx, commandTimeout: CommandTimeoutSeconds, cancellationToken: cancellationToken));
            if (afterBatches is not null)
                await afterBatches(tx);
            await tx.CommitAsync(cancellationToken);
        }
        catch (SqlException ex)
        {
            // Algunos errores ya abortaron la transacción en el servidor; Rollback puede fallar en ese caso.
            try { await tx.RollbackAsync(CancellationToken.None); } catch (InvalidOperationException) { }
            throw new MigrationException($"Falló el script '{script.Name}': {ex.Message}", ex);
        }
    }
}
