using Dapper;
using HomeEnergy.DataAccess.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging.Abstractions;

namespace HomeEnergy.IntegrationTests.Migrations;

public sealed class SqlMigratorTests(SqlServerFixture sql)
{
    private static SqlMigrator Migrator(string cs, string dir) => new(cs, dir, NullLogger<SqlMigrator>.Instance);

    private static async Task<T> ScalarAsync<T>(string cs, string query)
    {
        await using var conn = new SqlConnection(cs);
        return await conn.ExecuteScalarAsync<T>(query) ?? throw new InvalidOperationException("sin resultado");
    }

    [Fact]
    public async Task ApplyAsync_base_vacia_aplica_todos_los_scripts_una_vez()
    {
        var cs = await sql.CreateDatabaseAsync();
        using var dir = new TempDir()
            .With("0001_a.sql", "CREATE TABLE dbo.A (Id int)")
            .With("0002_b.sql", "CREATE TABLE dbo.B (Id int)");

        var primera = await Migrator(cs, dir.Path).ApplyAsync(TestContext.Current.CancellationToken);
        var segunda = await Migrator(cs, dir.Path).ApplyAsync(TestContext.Current.CancellationToken);

        Assert.Equal(2, primera);
        Assert.Equal(0, segunda);
        Assert.Equal(2, await ScalarAsync<int>(cs, "SELECT COUNT(*) FROM dbo.SchemaVersion WHERE DATALENGTH(Checksum) = 32"));
        Assert.Equal("0002_b.sql", await ScalarAsync<string>(cs, "SELECT Nombre FROM dbo.SchemaVersion WHERE Version = 2"));
    }

    [Fact]
    public async Task ApplyAsync_aplica_en_orden_numerico_no_alfabetico()
    {
        var cs = await sql.CreateDatabaseAsync();
        using var dir = new TempDir()
            .With("0010_usa_tabla.sql", "INSERT INTO dbo.T VALUES (1)")
            .With("0002_crea_tabla.sql", "CREATE TABLE dbo.T (Id int)");

        await Migrator(cs, dir.Path).ApplyAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, await ScalarAsync<int>(cs, "SELECT COUNT(*) FROM dbo.T"));
    }

    [Fact]
    public async Task ApplyAsync_script_aplicado_modificado_lanza_MigrationException()
    {
        var cs = await sql.CreateDatabaseAsync();
        using var dir = new TempDir().With("0001_a.sql", "CREATE TABLE dbo.A (Id int)");
        await Migrator(cs, dir.Path).ApplyAsync(TestContext.Current.CancellationToken);

        dir.With("0001_a.sql", "CREATE TABLE dbo.A (Id int, Otro int)");

        var ex = await Assert.ThrowsAsync<MigrationException>(() => Migrator(cs, dir.Path).ApplyAsync(TestContext.Current.CancellationToken));
        Assert.Contains("0001_a.sql", ex.Message);
    }

    [Fact]
    public async Task ApplyAsync_script_con_error_a_mitad_hace_rollback_y_no_registra_version()
    {
        var cs = await sql.CreateDatabaseAsync();
        using var dir = new TempDir().With("0001_falla.sql", "CREATE TABLE dbo.T1 (Id int)\nGO\nSELECT 1/0\n");

        await Assert.ThrowsAsync<MigrationException>(() => Migrator(cs, dir.Path).ApplyAsync(TestContext.Current.CancellationToken));

        Assert.Equal(0, await ScalarAsync<int>(cs, "SELECT COUNT(*) FROM sys.tables WHERE name = 'T1'"));
        Assert.Equal(0, await ScalarAsync<int>(cs, "SELECT COUNT(*) FROM dbo.SchemaVersion"));
    }

    [Fact]
    public async Task ApplyAsync_divide_lotes_GO_sin_importar_mayusculas_ni_espacios()
    {
        var cs = await sql.CreateDatabaseAsync();
        using var dir = new TempDir().With("0001_sp.sql",
            "CREATE TABLE dbo.T (Id int)\r\n  go  \r\nCREATE PROCEDURE dbo.P AS SELECT COUNT(*) FROM dbo.T\r\nGo\r\n");

        await Migrator(cs, dir.Path).ApplyAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, await ScalarAsync<int>(cs, "SELECT COUNT(*) FROM sys.procedures WHERE name = 'P'"));
    }

    [Fact]
    public async Task ApplyAsync_no_divide_GO_dentro_de_un_identificador()
    {
        var cs = await sql.CreateDatabaseAsync();
        using var dir = new TempDir().With("0001_t.sql", "CREATE TABLE dbo.GOAL (GOTO_Id int)");

        await Migrator(cs, dir.Path).ApplyAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, await ScalarAsync<int>(cs, "SELECT COUNT(*) FROM sys.tables WHERE name = 'GOAL'"));
    }

    [Fact]
    public async Task ApplyAsync_concurrente_dos_instancias_aplican_una_sola_vez()
    {
        var cs = await sql.CreateDatabaseAsync();
        using var dir = new TempDir()
            .With("0001_a.sql", "CREATE TABLE dbo.A (Id int)\nGO\nWAITFOR DELAY '00:00:01'")
            .With("0002_b.sql", "CREATE TABLE dbo.B (Id int)");

        var resultados = await Task.WhenAll(
            Migrator(cs, dir.Path).ApplyAsync(TestContext.Current.CancellationToken),
            Migrator(cs, dir.Path).ApplyAsync(TestContext.Current.CancellationToken));

        Assert.Equal(2, resultados.Sum());
        Assert.Equal(2, await ScalarAsync<int>(cs, "SELECT COUNT(*) FROM dbo.SchemaVersion"));
    }

    [Fact]
    public async Task ApplySeedAsync_es_idempotente_y_no_registra_versiones()
    {
        var cs = await sql.CreateDatabaseAsync();
        using var mig = new TempDir().With("0001_t.sql", "CREATE TABLE dbo.T (Id int PRIMARY KEY)");
        using var seed = new TempDir().With("0001_seed.sql", "IF NOT EXISTS (SELECT 1 FROM dbo.T WHERE Id = 1) INSERT INTO dbo.T VALUES (1)");
        var migrator = Migrator(cs, mig.Path);
        await migrator.ApplyAsync(TestContext.Current.CancellationToken);

        await migrator.ApplySeedAsync(seed.Path, TestContext.Current.CancellationToken);
        await migrator.ApplySeedAsync(seed.Path, TestContext.Current.CancellationToken);

        Assert.Equal(1, await ScalarAsync<int>(cs, "SELECT COUNT(*) FROM dbo.T"));
        Assert.Equal(1, await ScalarAsync<int>(cs, "SELECT COUNT(*) FROM dbo.SchemaVersion"));
    }
}
