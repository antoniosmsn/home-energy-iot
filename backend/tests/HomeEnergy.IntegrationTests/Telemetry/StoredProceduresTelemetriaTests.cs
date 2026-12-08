using System.Data;
using Dapper;
using Microsoft.Data.SqlClient;

namespace HomeEnergy.IntegrationTests.Telemetry;

/// <summary>SPs de la fase 0 contra SQL Server real (CP-03 a nivel de datos, RNF-08).</summary>
public sealed class StoredProceduresTelemetriaTests(SqlServerFixture sql)
{
    private sealed record InsertResult(string Resultado, long? MedicionId);

    private static async Task<InsertResult> InsertAsync(string cs, Guid mensajeId, decimal potenciaW, int dispositivoId = 1)
    {
        await using var conn = new SqlConnection(cs);
        return await conn.QuerySingleAsync<InsertResult>("telemetry.PRC_MEDICION_INSERT", new
        {
            MensajeId = mensajeId,
            DispositivoId = dispositivoId,
            PotenciaW = potenciaW,
            InstanteUtc = new DateTime(2026, 12, 7, 18, 0, 0, DateTimeKind.Utc),
            RecibidoUtc = new DateTime(2026, 12, 7, 18, 0, 1, DateTimeKind.Utc),
        }, commandType: CommandType.StoredProcedure);
    }

    private static async Task<int> CountMedicionesAsync(string cs, Guid mensajeId)
    {
        await using var conn = new SqlConnection(cs);
        return await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM telemetry.Medicion WHERE MensajeId = @mensajeId", new { mensajeId });
    }

    [Fact]
    public async Task PRC_MEDICION_INSERT_mensaje_nuevo_devuelve_INSERTADA_con_id()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);

        var r = await InsertAsync(cs, Guid.NewGuid(), 1000m);

        Assert.Equal("INSERTADA", r.Resultado);
        Assert.NotNull(r.MedicionId);
    }

    [Fact]
    public async Task PRC_MEDICION_INSERT_mismo_mensajeId_devuelve_DUPLICADA_y_una_sola_fila()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var id = Guid.NewGuid();

        await InsertAsync(cs, id, 1000m);
        var segunda = await InsertAsync(cs, id, 1000m);

        Assert.Equal("DUPLICADA", segunda.Resultado);
        Assert.Null(segunda.MedicionId);
        Assert.Equal(1, await CountMedicionesAsync(cs, id));
    }

    [Fact]
    public async Task PRC_MEDICION_INSERT_concurrente_mismo_mensajeId_una_fila()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var id = Guid.NewGuid();

        var resultados = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => InsertAsync(cs, id, 500m))));

        Assert.Single(resultados, r => r.Resultado == "INSERTADA");
        Assert.All(resultados.Where(r => r.Resultado != "INSERTADA"), r => Assert.Equal("DUPLICADA", r.Resultado));
        Assert.Equal(1, await CountMedicionesAsync(cs, id));
    }

    [Fact]
    public async Task PRC_MEDICION_INSERT_potencia_negativa_lanza()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);

        await Assert.ThrowsAsync<SqlException>(() => InsertAsync(cs, Guid.NewGuid(), -1m));
    }

    [Fact]
    public async Task PRC_DISPOSITIVO_GET_CONTEXTO_devuelve_hogar_y_activo()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        await using var conn = new SqlConnection(cs);

        var ctx = await conn.QuerySingleAsync<(int DispositivoId, int HogarId, bool Activo)>(
            "devices.PRC_DISPOSITIVO_GET_CONTEXTO", new { DispositivoId = 1 }, commandType: CommandType.StoredProcedure);

        Assert.Equal((1, 1, true), ctx);
    }

    [Fact]
    public async Task PRC_DISPOSITIVO_GET_CONTEXTO_dispositivo_eliminado_no_esta_activo()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        await using var conn = new SqlConnection(cs);
        await conn.ExecuteAsync("UPDATE devices.Dispositivo SET EliminadoUtc = SYSUTCDATETIME() WHERE DispositivoId = 1");

        var ctx = await conn.QuerySingleAsync<(int DispositivoId, int HogarId, bool Activo)>(
            "devices.PRC_DISPOSITIVO_GET_CONTEXTO", new { DispositivoId = 1 }, commandType: CommandType.StoredProcedure);

        Assert.False(ctx.Activo);
    }

    [Fact]
    public async Task PRC_DISPOSITIVO_GET_CONTEXTO_inexistente_no_devuelve_filas()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        await using var conn = new SqlConnection(cs);

        var filas = await conn.QueryAsync("devices.PRC_DISPOSITIVO_GET_CONTEXTO", new { DispositivoId = 999 }, commandType: CommandType.StoredProcedure);

        Assert.Empty(filas);
    }

    [Fact]
    public async Task PRC_SALUD_PING_devuelve_instante_utc()
    {
        var cs = await MigratedDatabase.CreateAsync(sql);
        await using var conn = new SqlConnection(cs);

        var instante = await conn.ExecuteScalarAsync<DateTime>("audit.PRC_SALUD_PING", commandType: CommandType.StoredProcedure);

        Assert.InRange(instante, DateTime.UtcNow.AddMinutes(-5), DateTime.UtcNow.AddMinutes(5));
    }
}
