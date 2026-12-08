using System.Data;
using Dapper;
using Microsoft.Data.SqlClient;

namespace HomeEnergy.IntegrationTests.Alerts;

/// <summary>
/// Alertas por exceso del límite diario (RF-17 a RF-19) decididas dentro de <c>telemetry.PRC_MEDICION_REGISTRAR</c>:
/// una por dispositivo, contexto y día local (CP-06, RNF-08, RNF-13), con SQL Server real.
/// </summary>
public sealed class AlertasSqlTests(SqlServerFixture sql)
{
    // 18:00Z = 12:00 locales del 7 de diciembre. 36 000 W durante 5 s = 0,05 kWh por intervalo.
    private static readonly DateTime T0 = new(2026, 12, 7, 18, 0, 0, DateTimeKind.Utc);
    private const decimal Potencia = 36_000m;

    public sealed record Registro(string Resultado, string? Motivo, long? MedicionId, bool Integrada, decimal ConsumoHoyKWh, bool CambioAActivo,
        long Revision, int? AlertaId, Guid? ComandoId);

    internal static async Task<Registro> RegistrarAsync(string cs, int dispositivoId, DateTime instante, decimal potenciaW = Potencia,
        Guid? mensajeId = null, Guid? sesion = null, int hogarId = 1)
    {
        await using var c = new SqlConnection(cs);
        var revision = sesion is null
            ? await c.ExecuteScalarAsync<long>("SELECT Revision FROM devices.Dispositivo WHERE DispositivoId = @dispositivoId", new { dispositivoId })
            : await c.ExecuteScalarAsync<long>("SELECT Revision FROM simulation.DispositivoSimulacion WHERE DispositivoId = @dispositivoId AND SesionSimulacionId = @sesion",
                new { dispositivoId, sesion });
        return await c.QuerySingleAsync<Registro>("telemetry.PRC_MEDICION_REGISTRAR", new
        {
            MensajeId = mensajeId ?? Guid.NewGuid(),
            HogarId = hogarId,
            DispositivoId = dispositivoId,
            SesionSimulacionId = sesion,
            Revision = revision,
            PotenciaW = potenciaW,
            InstanteUtc = instante,
            RecibidoUtc = instante.AddMilliseconds(300),
        }, commandType: CommandType.StoredProcedure);
    }

    /// <summary>Equipo del hogar 1 del tipo indicado con un límite diario.</summary>
    internal static async Task<int> CrearEquipoAsync(string cs, decimal? limiteKWh, string tipo = "Televisor", int hogarId = 1)
    {
        await using var c = new SqlConnection(cs);
        var id = await c.QuerySingleAsync<int>("""
            INSERT INTO devices.Dispositivo (HogarId, Nombre, TipoId, Habitacion)
            SELECT @hogarId, @tipo, TipoId, N'Sala' FROM devices.TipoDispositivo WHERE Nombre = @tipo;
            DECLARE @id int = SCOPE_IDENTITY();
            INSERT INTO devices.PerfilSimulacion (DispositivoId, PotenciaBaseW, VariacionPct, PeriodoUso) VALUES (@id, 47, 10, N'00:00-24:00');
            SELECT @id;
            """, new { tipo, hogarId });
        if (limiteKWh is { } l)
            await c.ExecuteAsync("INSERT INTO alerts.LimiteDiario (DispositivoId, KWhDiarios, Fuente) VALUES (@id, @l, N'prueba')", new { id, l });
        return id;
    }

    private static async Task<int> AlertasAsync(string cs, int dispositivoId, Guid? sesion = null)
    {
        await using var c = new SqlConnection(cs);
        return await c.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM alerts.Alerta WHERE DispositivoId = @dispositivoId AND ((@sesion IS NULL AND SesionSimulacionId IS NULL) OR SesionSimulacionId = @sesion)",
            new { dispositivoId, sesion });
    }

    [Fact]
    public async Task CP06_superar_dos_veces_el_limite_en_un_dia_genera_una_sola_alerta()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await CrearEquipoAsync(cs, 0.08m);

        await RegistrarAsync(cs, tv, T0);
        var bajo = await RegistrarAsync(cs, tv, T0.AddSeconds(5));          // 0,05 kWh: no supera
        var supera = await RegistrarAsync(cs, tv, T0.AddSeconds(10));       // 0,10 kWh: supera
        var otraVez = await RegistrarAsync(cs, tv, T0.AddSeconds(15));      // 0,15 kWh: sigue superando

        Assert.Null(bajo.AlertaId);
        Assert.NotNull(supera.AlertaId);
        Assert.Null(otraVez.AlertaId);
        Assert.Equal(1, await AlertasAsync(cs, tv));
        await using var c = new SqlConnection(cs);
        var a = await c.QuerySingleAsync<(int HogarId, DateTime DiaLocal, decimal LimiteKWh, decimal ConsumoKWh)>(
            "SELECT HogarId, DiaLocal, LimiteKWh, ConsumoKWh FROM alerts.Alerta WHERE AlertaId = @id", new { id = supera.AlertaId });
        Assert.Equal((1, new DateTime(2026, 12, 7), 0.08m, 0.1m), a);
    }

    [Fact]
    public async Task RNF13_alerta_unica_con_muestras_en_paralelo()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await CrearEquipoAsync(cs, 0.01m);
        await RegistrarAsync(cs, tv, T0);

        var resultados = await Task.WhenAll(Enumerable.Range(1, 20).Select(i => RegistrarAsync(cs, tv, T0.AddSeconds(i * 0.5))));

        Assert.Single(resultados, r => r.AlertaId is not null);
        Assert.Equal(1, await AlertasAsync(cs, tv));
    }

    [Fact]
    public async Task Consumo_igual_al_limite_no_genera_alerta()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await CrearEquipoAsync(cs, 0.05m);

        await RegistrarAsync(cs, tv, T0);
        var r = await RegistrarAsync(cs, tv, T0.AddSeconds(5)); // exactamente 0,05 kWh

        Assert.Equal(0.05m, r.ConsumoHoyKWh);
        Assert.Null(r.AlertaId);
        Assert.Equal(0, await AlertasAsync(cs, tv));
    }

    [Fact]
    public async Task Nuevo_dia_local_permite_otra_alerta()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await CrearEquipoAsync(cs, 0.01m);
        await RegistrarAsync(cs, tv, T0);
        await RegistrarAsync(cs, tv, T0.AddSeconds(5));

        var manana = T0.AddDays(1);
        await RegistrarAsync(cs, tv, manana);
        var r = await RegistrarAsync(cs, tv, manana.AddSeconds(5));

        Assert.NotNull(r.AlertaId);
        Assert.Equal(2, await AlertasAsync(cs, tv));
    }

    [Fact]
    public async Task Cambio_de_limite_aplica_en_la_siguiente_muestra()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await CrearEquipoAsync(cs, 1m);
        await RegistrarAsync(cs, tv, T0);
        Assert.Null((await RegistrarAsync(cs, tv, T0.AddSeconds(5))).AlertaId);

        await using (var c = new SqlConnection(cs))
            Assert.Equal("OK", await c.QuerySingleAsync<string>("alerts.PRC_LIMITE_GUARDAR",
                new { HogarId = 1, DispositivoId = tv, KWhDiarios = 0.06m, Fuente = "Ajuste manual" }, commandType: CommandType.StoredProcedure));

        Assert.NotNull((await RegistrarAsync(cs, tv, T0.AddSeconds(10))).AlertaId);
    }

    [Fact]
    public async Task Sin_limite_no_hay_alerta()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await CrearEquipoAsync(cs, null);
        await RegistrarAsync(cs, tv, T0);

        Assert.Null((await RegistrarAsync(cs, tv, T0.AddSeconds(5))).AlertaId);
    }

    [Fact]
    public async Task Muestra_duplicada_no_devuelve_eventos()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await CrearEquipoAsync(cs, 0.01m);
        var id = Guid.NewGuid();
        await RegistrarAsync(cs, tv, T0);
        Assert.NotNull((await RegistrarAsync(cs, tv, T0.AddSeconds(5), mensajeId: id)).AlertaId);

        var reenvio = await RegistrarAsync(cs, tv, T0.AddSeconds(5), mensajeId: id);

        Assert.Equal("DUPLICADA", reenvio.Resultado);
        Assert.Null(reenvio.AlertaId);
        Assert.Equal(1, await AlertasAsync(cs, tv));
    }

    [Fact]
    public async Task Alerta_de_demostracion_usa_la_copia_y_no_toca_el_normal()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await CrearEquipoAsync(cs, 100m); // el límite normal no se alcanza
        var sesion = Guid.NewGuid();
        await using (var c = new SqlConnection(cs))
            await c.ExecuteAsync("""
                INSERT INTO simulation.SesionSimulacion (SesionSimulacionId, HogarId, Velocidad, InicioVirtualUtc, InicioRealUtc, Estado, Revision)
                VALUES (@sesion, 1, 60, '2026-01-01T00:00:00', SYSUTCDATETIME(), N'activa', 1);
                INSERT INTO simulation.DispositivoSimulacion (SesionSimulacionId, DispositivoId, PerfilJson, LimiteKWh, HorariosJson, Protegido,
                    ControlRemotoHabilitado, ApagadoAutomatico, BloqueadoPorLimite, Escenario, Revision)
                VALUES (@sesion, @tv, N'{}', 0.01, N'[]', 0, 0, 0, 0, N'normal', 1);
                """, new { sesion, tv });

        await RegistrarAsync(cs, tv, T0, sesion: sesion);
        var r = await RegistrarAsync(cs, tv, T0.AddSeconds(5), sesion: sesion);

        Assert.NotNull(r.AlertaId);
        Assert.Equal(1, await AlertasAsync(cs, tv, sesion));
        Assert.Equal(0, await AlertasAsync(cs, tv));
    }

    [Fact]
    public async Task Marcar_leida_conserva_la_alerta_y_otro_hogar_no_la_ve()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await CrearEquipoAsync(cs, 0.01m);
        await RegistrarAsync(cs, tv, T0);
        var alerta = (await RegistrarAsync(cs, tv, T0.AddSeconds(5))).AlertaId!.Value;
        await using var c = new SqlConnection(cs);

        Assert.Equal("NO_ENCONTRADA", await c.QuerySingleAsync<string>("alerts.PRC_ALERTA_MARCAR_LEIDA",
            new { HogarId = 2, AlertaId = alerta, AhoraUtc = T0 }, commandType: CommandType.StoredProcedure));
        Assert.Equal("OK", await c.QuerySingleAsync<string>("alerts.PRC_ALERTA_MARCAR_LEIDA",
            new { HogarId = 1, AlertaId = alerta, AhoraUtc = T0.AddMinutes(1) }, commandType: CommandType.StoredProcedure));

        var lista = (await c.QueryAsync("alerts.PRC_ALERTA_LISTAR",
            new { HogarId = 1, SesionSimulacionId = (Guid?)null }, commandType: CommandType.StoredProcedure)).ToList();
        Assert.Equal(alerta, (int)Assert.Single(lista).AlertaId);
        Assert.Equal(T0.AddMinutes(1), (DateTime)lista[0].LeidaUtc);
    }
}
