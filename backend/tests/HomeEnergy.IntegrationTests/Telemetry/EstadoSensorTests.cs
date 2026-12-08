using System.Data;
using Dapper;
using Microsoft.Data.SqlClient;

namespace HomeEnergy.IntegrationTests.Telemetry;

/// <summary>Detección de sensores desconectados con el reloj real (RF-11; CP-05 a nivel de datos).</summary>
public sealed class EstadoSensorTests(SqlServerFixture sql)
{
    private static readonly DateTime Ahora = new(2026, 12, 7, 18, 0, 0, DateTimeKind.Utc);

    public sealed record Cambio(int HogarId, int DispositivoId, Guid? SesionSimulacionId, long Revision, DateTime DesdeUtc);

    private static async Task<IReadOnlyList<Cambio>> MarcarAsync(string cs)
    {
        await using var c = new SqlConnection(cs);
        return [.. await c.QueryAsync<Cambio>("devices.PRC_SENSOR_MARCAR_DESCONECTADOS",
            new { AhoraUtc = Ahora, UmbralSegundos = 15 }, commandType: CommandType.StoredProcedure)];
    }

    private static async Task EstadoAsync(string cs, string estado, DateTime? recepcion, DateTime? lectura = null, DateTime? desde = null)
    {
        await using var c = new SqlConnection(cs);
        await c.ExecuteAsync(
            "UPDATE devices.Dispositivo SET EstadoSensor = @estado, UltimaRecepcionUtc = @recepcion, UltimaLecturaUtc = @lectura, EstadoDesdeUtc = @desde WHERE DispositivoId = 1",
            new { estado, recepcion, lectura, desde = desde ?? Ahora.AddMinutes(-10) });
    }

    private static async Task<(string Estado, DateTime? Lectura)> LeerAsync(string cs)
    {
        await using var c = new SqlConnection(cs);
        return await c.QuerySingleAsync<(string, DateTime?)>("SELECT EstadoSensor, UltimaLecturaUtc FROM devices.Dispositivo WHERE DispositivoId = 1");
    }

    [Fact]
    public async Task CP05_sensor_sin_muestras_20_s_queda_desconectado_con_su_ultima_lectura()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var lectura = Ahora.AddSeconds(-21);
        await EstadoAsync(cs, "activo", recepcion: Ahora.AddSeconds(-20), lectura: lectura);

        var cambios = await MarcarAsync(cs);

        Assert.Equal(new Cambio(1, 1, null, 1, Ahora), Assert.Single(cambios));
        Assert.Equal(("desconectado", (DateTime?)lectura), await LeerAsync(cs));
        Assert.Empty(await MarcarAsync(cs));
    }

    [Fact]
    public async Task Activo_con_recepcion_reciente_no_cambia()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        await EstadoAsync(cs, "activo", recepcion: Ahora.AddSeconds(-14));

        Assert.Empty(await MarcarAsync(cs));
        Assert.Equal("activo", (await LeerAsync(cs)).Estado);
    }

    [Fact]
    public async Task Activo_sin_ninguna_muestra_usa_el_inicio_del_estado()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        await EstadoAsync(cs, "activo", recepcion: null, desde: Ahora.AddSeconds(-15));

        Assert.Single(await MarcarAsync(cs));
    }

    [Theory]
    [InlineData("pendiente")]
    [InlineData("error")]
    public async Task Aprovisionamiento_pendiente_o_con_error_no_se_marca_desconectado(string estado)
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        await EstadoAsync(cs, estado, recepcion: Ahora.AddMinutes(-5));

        Assert.Empty(await MarcarAsync(cs));
        Assert.Equal(estado, (await LeerAsync(cs)).Estado);
    }

    [Fact]
    public async Task Dispositivo_eliminado_no_se_marca()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        await EstadoAsync(cs, "activo", recepcion: Ahora.AddMinutes(-5));
        await using (var c = new SqlConnection(cs))
            await c.ExecuteAsync("UPDATE devices.Dispositivo SET EliminadoUtc = SYSUTCDATETIME() WHERE DispositivoId = 1");

        Assert.Empty(await MarcarAsync(cs));
    }

    [Fact]
    public async Task Contexto_de_demostracion_se_marca_aparte_sin_cambiar_el_estado_normal()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        await EstadoAsync(cs, "activo", recepcion: Ahora.AddSeconds(-1));
        var sesion = Guid.NewGuid();
        await using (var c = new SqlConnection(cs))
            await c.ExecuteAsync("""
                INSERT INTO simulation.SesionSimulacion (SesionSimulacionId, HogarId, Velocidad, InicioVirtualUtc, InicioRealUtc, Estado, Revision)
                VALUES (@sesion, 1, 60, '2026-01-01', SYSUTCDATETIME(), N'activa', 1);
                INSERT INTO simulation.DispositivoSimulacion (SesionSimulacionId, DispositivoId, PerfilJson, HorariosJson, Protegido,
                    ControlRemotoHabilitado, ApagadoAutomatico, BloqueadoPorLimite, Escenario, Revision, EstadoSensor, UltimaRecepcionUtc)
                VALUES (@sesion, 1, N'{}', N'[]', 0, 0, 0, 0, N'normal', 1, N'activo', @recepcion);
                """, new { sesion, recepcion = Ahora.AddSeconds(-30) });

        var cambio = Assert.Single(await MarcarAsync(cs));

        Assert.Equal(sesion, cambio.SesionSimulacionId);
        Assert.Equal("activo", (await LeerAsync(cs)).Estado);
    }
}
