using HomeEnergy.DataAccess.Migrations;
using Microsoft.Extensions.Logging.Abstractions;

namespace HomeEnergy.IntegrationTests;

public static class MigratedDatabase
{
    /// <summary>Crea una base nueva, aplica todas las migraciones reales y, si se pide, la semilla de desarrollo.</summary>
    public static async Task<string> CreateAsync(SqlServerFixture sql, bool withDevSeed = false)
    {
        var cs = await sql.CreateDatabaseAsync();
        var migrator = new SqlMigrator(cs, RepoPaths.Migrations, NullLogger<SqlMigrator>.Instance);
        await migrator.ApplyAsync(CancellationToken.None);
        if (withDevSeed)
            await migrator.ApplySeedAsync(RepoPaths.DevSeed, CancellationToken.None);
        return cs;
    }
}
