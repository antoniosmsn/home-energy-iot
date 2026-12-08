using System.Data;
using Dapper;
using HomeEnergy.IntegrationTests.Alerts;
using Microsoft.Data.SqlClient;

namespace HomeEnergy.IntegrationTests.Energy;

/// <summary>
/// Recomendaciones de ahorro (RF-22) con los valores de la Tabla XIII, en SQL Server real:
/// R1 hoy ≥ 80 % del límite sin superarlo; R2 más de 10 W durante 2 h continuas entre 00:00 y 05:00 (no refrigeradora);
/// R3 últimos 7 días completos &gt; 1,20 × el promedio de las 4 semanas anteriores.
/// </summary>
public sealed class RecomendacionesSqlTests(SqlServerFixture sql)
{
    private static readonly DateTime Hoy = new(2026, 12, 7);

    public sealed record Recomendacion(string Regla, int DispositivoId, string Dispositivo, bool Controlable, decimal Valor, decimal Referencia);

    private static async Task<List<Recomendacion>> RecomendacionesAsync(string cs, Guid? sesion = null)
    {
        await using var c = new SqlConnection(cs);
        return [.. await c.QueryAsync<Recomendacion>("telemetry.PRC_RECOMENDACIONES",
            new { HogarId = 1, SesionSimulacionId = sesion, HoyLocal = Hoy }, commandType: CommandType.StoredProcedure)];
    }

    private static async Task DiaAsync(string cs, int dispositivoId, DateTime dia, decimal kwh, Guid? sesion = null)
    {
        await using var c = new SqlConnection(cs);
        await c.ExecuteAsync("""
            INSERT INTO telemetry.AcumuladoDiario (DispositivoId, SesionSimulacionId, DiaLocal, EnergiaKWh, SegundosIntegrados, ActualizadoUtc)
            VALUES (@dispositivoId, @sesion, @dia, @kwh, 3600, SYSUTCDATETIME());
            """, new { dispositivoId, sesion, dia, kwh });
    }

    /// <summary>Muestras cada 5 s entre las 00:00 y las 05:00 locales de hoy: potenciaW de desde a hasta (horas locales), 0 W fuera.</summary>
    private static async Task MadrugadaAsync(string cs, int dispositivoId, decimal potenciaW, double desde, double hasta)
    {
        var inicioUtc = Hoy.AddHours(6);
        await using var c = new SqlConnection(cs);
        await c.ExecuteAsync("""
            WITH n AS (SELECT TOP (3600) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) - 1 AS i FROM sys.all_objects a CROSS JOIN sys.all_objects b)
            INSERT INTO telemetry.Medicion (DispositivoId, MensajeId, PotenciaW, InstanteUtc, RecibidoUtc, SesionSimulacionId, Revision, EnergiaKWh, Integrada)
            SELECT @dispositivoId, NEWID(),
                   CASE WHEN x.Inst >= DATEADD(second, @desdeS, @inicioUtc) AND x.Inst < DATEADD(second, @hastaS, @inicioUtc) THEN @potenciaW ELSE 0 END,
                   x.Inst, x.Inst, NULL, 1, 0, 1
            FROM n CROSS APPLY (SELECT DATEADD(second, 5 * n.i, @inicioUtc) AS Inst) x;
            """, new { dispositivoId, potenciaW, inicioUtc, desdeS = (int)(desde * 3600), hastaS = (int)(hasta * 3600) });
    }

    [Fact]
    public async Task R1_0_66_kWh_con_limite_0_82_activa()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await AlertasSqlTests.CrearEquipoAsync(cs, 0.82m);
        await DiaAsync(cs, tv, Hoy, 0.66m);

        var r = Assert.Single(await RecomendacionesAsync(cs));
        Assert.Equal(("R1", tv, 0.66m, 0.82m), (r.Regla, r.DispositivoId, r.Valor, r.Referencia));
    }

    [Theory]
    [InlineData(0.60)]
    [InlineData(0.83)] // ya lo superó: rige la alerta, no la recomendación
    public async Task R1_0_60_kWh_no_activa(double kwh)
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await AlertasSqlTests.CrearEquipoAsync(cs, 0.82m);
        await DiaAsync(cs, tv, Hoy, (decimal)kwh);

        Assert.DoesNotContain(await RecomendacionesAsync(cs), r => r.Regla == "R1");
    }

    [Fact]
    public async Task R2_televisor_48_W_de_01_00_a_03_30_activa()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await AlertasSqlTests.CrearEquipoAsync(cs, null);
        await MadrugadaAsync(cs, tv, 48m, 1, 3.5);

        var r = Assert.Single(await RecomendacionesAsync(cs));
        Assert.Equal(("R2", tv, true, 2.5m), (r.Regla, r.DispositivoId, r.Controlable, r.Valor));
    }

    [Fact]
    public async Task R2_de_01_00_a_02_30_no_activa()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await AlertasSqlTests.CrearEquipoAsync(cs, null);
        await MadrugadaAsync(cs, tv, 48m, 1, 2.5);

        Assert.Empty(await RecomendacionesAsync(cs));
    }

    [Fact]
    public async Task R2_exige_horas_continuas()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await AlertasSqlTests.CrearEquipoAsync(cs, null);
        await MadrugadaAsync(cs, tv, 48m, 0, 1.5);
        await using (var c = new SqlConnection(cs))
            await c.ExecuteAsync("UPDATE telemetry.Medicion SET PotenciaW = 48 WHERE DispositivoId = @tv AND InstanteUtc >= @a AND InstanteUtc < @b",
                new { tv, a = Hoy.AddHours(6 + 2), b = Hoy.AddHours(6 + 3.5) });

        Assert.Empty(await RecomendacionesAsync(cs)); // 1,5 h + 1,5 h con una pausa de media hora
    }

    [Fact]
    public async Task R2_refrigeradora_no_activa()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var refri = await AlertasSqlTests.CrearEquipoAsync(cs, null, "Refrigeradora");
        await MadrugadaAsync(cs, refri, 34m, 0, 5);

        Assert.Empty(await RecomendacionesAsync(cs));
    }

    [Fact]
    public async Task R2_no_controlable_activa_con_el_tipo_marcado()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var modem = await AlertasSqlTests.CrearEquipoAsync(cs, null, "Módem/router");
        await MadrugadaAsync(cs, modem, 12m, 0, 5);

        var r = Assert.Single(await RecomendacionesAsync(cs));
        Assert.Equal(("R2", false), (r.Regla, r.Controlable));
    }

    [Theory]
    [InlineData(1.25, true)]
    [InlineData(1.15, false)]
    public async Task R3_semana_25_por_ciento_sobre_el_promedio_activa(double semana, bool activa)
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await AlertasSqlTests.CrearEquipoAsync(cs, null);
        foreach (var dias in new[] { 8, 15, 22, 35 })
            await DiaAsync(cs, tv, Hoy.AddDays(-dias), 1m);              // 4 semanas anteriores: 1 kWh cada una
        await DiaAsync(cs, tv, Hoy.AddDays(-1), (decimal)semana);        // últimos 7 días completos
        await DiaAsync(cs, tv, Hoy, 5m);                                 // hoy no cuenta: el día no terminó

        var r3 = (await RecomendacionesAsync(cs)).Where(r => r.Regla == "R3").ToList();

        Assert.Equal(activa, r3.Count == 1);
        if (activa)
            Assert.Equal(((decimal)semana, 1m), (r3[0].Valor, r3[0].Referencia));
    }

    [Fact]
    public async Task R3_con_promedio_muy_pequeno_conserva_la_precision()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await AlertasSqlTests.CrearEquipoAsync(cs, null);
        await DiaAsync(cs, tv, Hoy.AddDays(-20), 0.0001m);
        await DiaAsync(cs, tv, Hoy.AddDays(-1), 0.0001m);

        var r = Assert.Single(await RecomendacionesAsync(cs));
        Assert.Equal(("R3", 0.000025m), (r.Regla, r.Referencia)); // sin redondear a 0 (el mensaje divide entre ella)
    }

    [Fact]
    public async Task R2_cuenta_el_tramo_que_cruza_el_inicio_de_la_madrugada()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await AlertasSqlTests.CrearEquipoAsync(cs, null);
        await MadrugadaAsync(cs, tv, 48m, 0, 2);
        await using (var c = new SqlConnection(cs))
            await c.ExecuteAsync("""
                DELETE FROM telemetry.Medicion WHERE DispositivoId = @tv AND InstanteUtc = @inicio;
                INSERT INTO telemetry.Medicion (DispositivoId, MensajeId, PotenciaW, InstanteUtc, RecibidoUtc, SesionSimulacionId, Revision, EnergiaKWh, Integrada)
                VALUES (@tv, NEWID(), 48, DATEADD(second, -5, @inicio), DATEADD(second, -5, @inicio), NULL, 1, 0, 1);
                UPDATE telemetry.Medicion SET PotenciaW = 0 WHERE DispositivoId = @tv AND InstanteUtc > DATEADD(second, 7200, @inicio);
                """, new { tv, inicio = Hoy.AddHours(6) });
        // 23:59:55 (48 W) → 00:00:05 → … → 01:59:55 (48 W) → 02:00:00: el tramo 23:59:55–00:00:05 aporta 5 s a la
        // ventana y el resto 1 h 59 min 55 s: 2 h exactas.

        Assert.Equal("R2", Assert.Single(await RecomendacionesAsync(cs)).Regla);
    }

    [Fact]
    public async Task R3_15_por_ciento_no_activa_y_sin_historial_tampoco()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await AlertasSqlTests.CrearEquipoAsync(cs, null);
        await DiaAsync(cs, tv, Hoy.AddDays(-1), 3m); // sin semanas anteriores: promedio 0

        Assert.Empty(await RecomendacionesAsync(cs));
    }

    [Fact]
    public async Task Demostracion_usa_su_limite_y_sus_datos()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await AlertasSqlTests.CrearEquipoAsync(cs, 100m);
        var sesion = Guid.NewGuid();
        await using (var c = new SqlConnection(cs))
            await c.ExecuteAsync("""
                INSERT INTO simulation.SesionSimulacion (SesionSimulacionId, HogarId, Velocidad, InicioVirtualUtc, InicioRealUtc, Estado, Revision)
                VALUES (@sesion, 1, 60, '2026-12-07T06:00:00', SYSUTCDATETIME(), N'activa', 1);
                INSERT INTO simulation.DispositivoSimulacion (SesionSimulacionId, DispositivoId, PerfilJson, LimiteKWh, HorariosJson, Protegido,
                    ControlRemotoHabilitado, ApagadoAutomatico, BloqueadoPorLimite, Escenario, Revision)
                VALUES (@sesion, @tv, N'{}', 0.82, N'[]', 0, 0, 0, 0, N'normal', 1);
                """, new { sesion, tv });
        await DiaAsync(cs, tv, Hoy, 0.66m, sesion);

        Assert.Equal("R1", Assert.Single(await RecomendacionesAsync(cs, sesion)).Regla);
        Assert.Empty(await RecomendacionesAsync(cs));
    }
}
