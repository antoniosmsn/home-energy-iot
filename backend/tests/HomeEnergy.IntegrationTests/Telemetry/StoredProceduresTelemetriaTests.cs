using System.Data;
using Dapper;
using Microsoft.Data.SqlClient;

namespace HomeEnergy.IntegrationTests.Telemetry;

/// <summary>SP de salud contra SQL Server real. La integración de mediciones está en <see cref="IntegracionEnergiaTests"/>.</summary>
public sealed class StoredProceduresTelemetriaTests(SqlServerFixture sql)
{
    [Fact]
    public async Task PRC_SALUD_PING_devuelve_instante_utc()
    {
        var cs = await MigratedDatabase.CreateAsync(sql);
        await using var conn = new SqlConnection(cs);

        var instante = await conn.ExecuteScalarAsync<DateTime>("audit.PRC_SALUD_PING", commandType: CommandType.StoredProcedure);

        Assert.InRange(instante, DateTime.UtcNow.AddMinutes(-5), DateTime.UtcNow.AddMinutes(5));
    }
}
