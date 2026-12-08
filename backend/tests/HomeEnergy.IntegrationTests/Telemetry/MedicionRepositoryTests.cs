using Dapper;
using HomeEnergy.DataAccess;
using HomeEnergy.Modules.Devices.Repositories;
using HomeEnergy.Modules.Telemetry.Models;
using HomeEnergy.Modules.Telemetry.Repositories;
using Microsoft.Data.SqlClient;

namespace HomeEnergy.IntegrationTests.Telemetry;

/// <summary>Repositorios Dapper sobre los SPs reales (RF-09, RF-10 persistencia; CP-03 a nivel de datos).</summary>
public sealed class MedicionRepositoryTests(SqlServerFixture sql)
{
    private static MedicionMensaje Muestra(Guid id, decimal potenciaW = 1000m) =>
        new(1, id, HogarId: 1, DispositivoId: 1, SesionSimulacionId: null, Revision: 1,
            InstanteUtc: new DateTime(2026, 12, 7, 18, 0, 0, 250, DateTimeKind.Utc), RecibidoVirtualSec: null,
            PotenciaW: potenciaW, EnviadoUtc: new DateTime(2026, 12, 7, 18, 0, 0, 300, DateTimeKind.Utc));

    [Fact]
    public async Task InsertarAsync_guarda_W_e_instantes_UTC_y_detecta_duplicado()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var repo = new MedicionRepository(new SqlConnectionFactory(cs));
        var id = Guid.NewGuid();
        var recibido = new DateTime(2026, 12, 7, 18, 0, 1, DateTimeKind.Utc);

        var primera = await repo.InsertarAsync(Muestra(id, 482.37m), recibido, CancellationToken.None);
        var segunda = await repo.InsertarAsync(Muestra(id, 482.37m), recibido, CancellationToken.None);

        Assert.True(primera.Insertada);
        Assert.NotNull(primera.MedicionId);
        Assert.Equal((false, (long?)null), segunda);
        await using var conn = new SqlConnection(cs);
        var fila = await conn.QuerySingleAsync<(decimal PotenciaW, DateTime InstanteUtc, DateTime RecibidoUtc)>(
            "SELECT PotenciaW, InstanteUtc, RecibidoUtc FROM telemetry.Medicion WHERE MensajeId = @id", new { id });
        Assert.Equal(482.37m, fila.PotenciaW);
        Assert.Equal(new DateTime(2026, 12, 7, 18, 0, 0, 250), fila.InstanteUtc);
        Assert.Equal(new DateTime(2026, 12, 7, 18, 0, 1), fila.RecibidoUtc);
    }

    [Fact]
    public async Task InsertarAsync_conserva_los_milisegundos_exactos_datetime2()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var repo = new MedicionRepository(new SqlConnectionFactory(cs));
        var id = Guid.NewGuid();
        var instante = new DateTime(2026, 12, 7, 18, 0, 0, 121, DateTimeKind.Utc);

        await repo.InsertarAsync(Muestra(id) with { InstanteUtc = instante }, instante.AddMilliseconds(1), CancellationToken.None);

        await using var conn = new SqlConnection(cs);
        var fila = await conn.QuerySingleAsync<(DateTime InstanteUtc, DateTime RecibidoUtc)>(
            "SELECT InstanteUtc, RecibidoUtc FROM telemetry.Medicion WHERE MensajeId = @id", new { id });
        Assert.Equal((121, 122), (fila.InstanteUtc.Millisecond, fila.RecibidoUtc.Millisecond));
    }

    [Fact]
    public async Task InsertarAsync_actualiza_la_ultima_lectura_normal_sin_retroceder_ni_contar_simulaciones()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var repo = new MedicionRepository(new SqlConnectionFactory(cs));
        var t1 = new DateTime(2026, 12, 7, 18, 0, 5, DateTimeKind.Utc);

        await repo.InsertarAsync(Muestra(Guid.NewGuid()) with { InstanteUtc = t1 }, t1, CancellationToken.None);
        await repo.InsertarAsync(Muestra(Guid.NewGuid()) with { InstanteUtc = t1.AddSeconds(-5) }, t1, CancellationToken.None);
        await repo.InsertarAsync(Muestra(Guid.NewGuid()) with { InstanteUtc = t1.AddHours(1), SesionSimulacionId = Guid.NewGuid() }, t1, CancellationToken.None);

        await using var conn = new SqlConnection(cs);
        Assert.Equal(new DateTime(2026, 12, 7, 18, 0, 5), await conn.ExecuteScalarAsync<DateTime>("SELECT UltimaLecturaUtc FROM devices.Dispositivo WHERE DispositivoId = 1"));
    }

    [Fact]
    public async Task ObtenerAsync_devuelve_contexto_del_dispositivo_o_null()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var repo = new DispositivoContextoRepository(new SqlConnectionFactory(cs));

        Assert.Equal(new DispositivoContexto(1, 1, true), await repo.ObtenerAsync(1, CancellationToken.None));
        Assert.Null(await repo.ObtenerAsync(404, CancellationToken.None));
    }
}
