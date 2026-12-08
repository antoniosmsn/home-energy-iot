using System.Data;
using Dapper;
using Microsoft.Data.SqlClient;

namespace HomeEnergy.IntegrationTests.Telemetry;

/// <summary>
/// Integración energética de RF-10 en <c>telemetry.PRC_MEDICION_REGISTRAR</c> contra SQL Server real: intervalos válidos
/// (&lt; 15 s), muestras atrasadas, reparto en medianoche local y fronteras de hora, concurrencia y contextos (CP-02 a CP-04).
/// </summary>
public sealed class IntegracionEnergiaTests(SqlServerFixture sql)
{
    // Hora local de Costa Rica = UTC−6: 18:00Z son las 12:00 locales del 7 de diciembre.
    private static readonly DateTime T0 = new(2026, 12, 7, 18, 0, 0, DateTimeKind.Utc);
    private const decimal Tolerancia = 0.000000001m;

    public sealed record Registro(string Resultado, string? Motivo, long? MedicionId, bool Integrada, decimal ConsumoHoyKWh, bool CambioAActivo, long Revision,
        int? AlertaId = null, Guid? ComandoId = null);

    private static async Task<Registro> RegistrarAsync(string cs, DateTime instante, decimal potenciaW, int dispositivoId = 1, int hogarId = 1,
        Guid? mensajeId = null, Guid? sesion = null, long revision = 1, DateTime? recibido = null)
    {
        await using var c = new SqlConnection(cs);
        return await c.QuerySingleAsync<Registro>("telemetry.PRC_MEDICION_REGISTRAR", new
        {
            MensajeId = mensajeId ?? Guid.NewGuid(),
            HogarId = hogarId,
            DispositivoId = dispositivoId,
            SesionSimulacionId = sesion,
            Revision = revision,
            PotenciaW = potenciaW,
            InstanteUtc = instante,
            RecibidoUtc = recibido ?? instante.AddMilliseconds(300),
        }, commandType: CommandType.StoredProcedure);
    }

    private static async Task<decimal> DiarioAsync(string cs, DateOnly dia, int dispositivoId = 1, Guid? sesion = null)
    {
        await using var c = new SqlConnection(cs);
        return await c.ExecuteScalarAsync<decimal?>(
            "SELECT EnergiaKWh FROM telemetry.AcumuladoDiario WHERE DispositivoId = @dispositivoId AND DiaLocal = @d " +
            "AND ((@sesion IS NULL AND SesionSimulacionId IS NULL) OR SesionSimulacionId = @sesion)",
            new { dispositivoId, d = dia.ToDateTime(TimeOnly.MinValue), sesion }) ?? 0m;
    }

    private static async Task<IReadOnlyList<(DateTime Hora, decimal Energia)>> HorariosAsync(string cs, int dispositivoId = 1)
    {
        await using var c = new SqlConnection(cs);
        return [.. await c.QueryAsync<(DateTime, decimal)>(
            "SELECT HoraLocal, EnergiaKWh FROM telemetry.AcumuladoHorario WHERE DispositivoId = @dispositivoId AND SesionSimulacionId IS NULL ORDER BY HoraLocal",
            new { dispositivoId })];
    }

    private static async Task<Guid> CrearSesionAsync(string cs, int hogarId = 1, int dispositivoId = 1, string estado = "activa")
    {
        var id = Guid.NewGuid();
        await using var c = new SqlConnection(cs);
        await c.ExecuteAsync("""
            INSERT INTO simulation.SesionSimulacion (SesionSimulacionId, HogarId, Velocidad, InicioVirtualUtc, InicioRealUtc, Estado, Revision)
            VALUES (@id, @hogarId, 60, '2026-01-01T00:00:00', SYSUTCDATETIME(), @estado, 1);
            INSERT INTO simulation.DispositivoSimulacion (SesionSimulacionId, DispositivoId, PerfilJson, HorariosJson, Protegido,
                ControlRemotoHabilitado, ApagadoAutomatico, BloqueadoPorLimite, Escenario, Revision)
            VALUES (@id, @dispositivoId, N'{}', N'[]', 0, 0, 0, 0, N'normal', 1);
            """, new { id, hogarId, dispositivoId, estado });
        return id;
    }

    /// <summary>Segundo hogar con un dispositivo propio (aislamiento, CP-04).</summary>
    private static async Task<(int HogarId, int DispositivoId)> CrearOtroHogarAsync(string cs)
    {
        await using var c = new SqlConnection(cs);
        return await c.QuerySingleAsync<(int, int)>("""
            INSERT INTO [identity].Usuario (Correo, Nombre, HashContrasena, AvisoAceptadoUtc, Rol, Activo)
            VALUES (N'otro@local.test', N'Otro', N'!', SYSUTCDATETIME(), N'UsuarioHogar', 1);
            INSERT INTO households.Hogar (UsuarioId) VALUES (SCOPE_IDENTITY());
            DECLARE @h int = SCOPE_IDENTITY();
            INSERT INTO devices.Dispositivo (HogarId, Nombre, TipoId, Habitacion)
            SELECT @h, N'Televisor', TipoId, N'Sala' FROM devices.TipoDispositivo WHERE Nombre = N'Televisor';
            SELECT @h, CAST(SCOPE_IDENTITY() AS int);
            """);
    }

    [Fact]
    public async Task CP02_dos_muestras_1000W_separadas_5s_suman_0_001388889_kWh()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);

        var primera = await RegistrarAsync(cs, T0, 1000m);
        var segunda = await RegistrarAsync(cs, T0.AddSeconds(5), 1000m);

        Assert.Equal("INSERTADA", primera.Resultado);
        Assert.Equal(0m, primera.ConsumoHoyKWh);
        Assert.Equal("INSERTADA", segunda.Resultado);
        Assert.Equal(0.001388889m, segunda.ConsumoHoyKWh);
        Assert.Equal(0.001388889m, await DiarioAsync(cs, new DateOnly(2026, 12, 7)));
        await using var c = new SqlConnection(cs);
        Assert.Equal(0.001388889m, await c.ExecuteScalarAsync<decimal>("SELECT EnergiaKWh FROM telemetry.Medicion WHERE MedicionId = @id", new { id = segunda.MedicionId }));
    }

    [Fact]
    public async Task La_energia_usa_la_potencia_de_la_muestra_inicial()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);

        await RegistrarAsync(cs, T0, 1000m);
        var r = await RegistrarAsync(cs, T0.AddSeconds(5), 0m);

        Assert.Equal(0.001388889m, r.ConsumoHoyKWh);
    }

    [Fact]
    public async Task CP03_reenvio_del_mismo_mensajeId_deja_una_fila_y_no_cambia_el_acumulado()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var segundaId = Guid.NewGuid();
        await RegistrarAsync(cs, T0, 1000m);
        await RegistrarAsync(cs, T0.AddSeconds(5), 1000m, mensajeId: segundaId);

        var reenvio = await RegistrarAsync(cs, T0.AddSeconds(5), 1000m, mensajeId: segundaId);

        Assert.Equal("DUPLICADA", reenvio.Resultado);
        await using var c = new SqlConnection(cs);
        Assert.Equal(1, await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM telemetry.Medicion WHERE MensajeId = @segundaId", new { segundaId }));
        Assert.Equal(0.001388889m, await DiarioAsync(cs, new DateOnly(2026, 12, 7)));
    }

    [Fact]
    public async Task CP04_dispositivo_de_otro_hogar_se_rechaza_sin_guardar()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var (_, ajeno) = await CrearOtroHogarAsync(cs);

        var r = await RegistrarAsync(cs, T0, 100m, dispositivoId: ajeno, hogarId: 1);

        Assert.Equal("RECHAZADA", r.Resultado);
        Assert.Contains("hogar", r.Motivo);
        await using var c = new SqlConnection(cs);
        Assert.Equal(0, await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM telemetry.Medicion"));
    }

    [Fact]
    public async Task Dispositivo_eliminado_o_inexistente_se_rechaza()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        await using (var c = new SqlConnection(cs))
            await c.ExecuteAsync("UPDATE devices.Dispositivo SET EliminadoUtc = SYSUTCDATETIME() WHERE DispositivoId = 1");

        Assert.Equal("RECHAZADA", (await RegistrarAsync(cs, T0, 100m)).Resultado);
        Assert.Equal("RECHAZADA", (await RegistrarAsync(cs, T0, 100m, dispositivoId: 999)).Resultado);
    }

    [Fact]
    public async Task Revision_futura_se_rechaza_y_una_anterior_se_acepta()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        await using (var c = new SqlConnection(cs))
            await c.ExecuteAsync("UPDATE devices.Dispositivo SET Revision = 3 WHERE DispositivoId = 1");

        Assert.Equal("RECHAZADA", (await RegistrarAsync(cs, T0, 100m, revision: 4)).Resultado);
        var aceptada = await RegistrarAsync(cs, T0, 100m, revision: 2);
        Assert.Equal("INSERTADA", aceptada.Resultado);
        Assert.Equal(3, aceptada.Revision);
    }

    [Fact]
    public async Task Hueco_de_15_s_no_suma_energia()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);

        await RegistrarAsync(cs, T0, 1000m);
        var r = await RegistrarAsync(cs, T0.AddSeconds(15), 1000m);
        var siguiente = await RegistrarAsync(cs, T0.AddSeconds(20), 1000m);

        Assert.Equal(0m, r.ConsumoHoyKWh);
        Assert.Equal(0.001388889m, siguiente.ConsumoHoyKWh);
    }

    [Fact]
    public async Task Muestra_atrasada_se_guarda_sin_integrar_y_no_mueve_la_referencia()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        await RegistrarAsync(cs, T0, 1000m);
        await RegistrarAsync(cs, T0.AddSeconds(5), 1000m);

        var atrasada = await RegistrarAsync(cs, T0.AddSeconds(2), 5000m);
        var siguiente = await RegistrarAsync(cs, T0.AddSeconds(10), 1000m);

        Assert.Equal("INSERTADA", atrasada.Resultado);
        Assert.False(atrasada.Integrada);
        // La referencia sigue en T0+5 s con 1000 W: el siguiente intervalo vale otros 0,001388889 kWh.
        Assert.Equal(0.002777778m, siguiente.ConsumoHoyKWh);
        await using var c = new SqlConnection(cs);
        Assert.Equal(1, await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM audit.Bitacora WHERE Evento = N'MEDICION_FUERA_DE_ORDEN'"));
    }

    [Fact]
    public async Task Intervalo_que_cruza_medianoche_local_se_reparte_entre_ambos_dias()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        // 05:59:58Z = 23:59:58 del 7 de diciembre en Costa Rica; 06:00:03Z = 00:00:03 del 8.
        var antes = new DateTime(2026, 12, 8, 5, 59, 58, DateTimeKind.Utc);

        await RegistrarAsync(cs, antes, 1000m);
        var r = await RegistrarAsync(cs, antes.AddSeconds(5), 1000m);

        var dia7 = await DiarioAsync(cs, new DateOnly(2026, 12, 7));
        var dia8 = await DiarioAsync(cs, new DateOnly(2026, 12, 8));
        Assert.Equal(0.000555556m, dia7);   // 2 s
        Assert.Equal(0.000833333m, dia8);   // 3 s
        Assert.Equal(dia8, r.ConsumoHoyKWh);
        Assert.InRange(dia7 + dia8 - 0.001388889m, -Tolerancia, Tolerancia);
    }

    [Fact]
    public async Task La_energia_de_la_medicion_es_la_suma_exacta_de_sus_tramos()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        // 2 ms a 1 W, 1 ms a cada lado de la medianoche local: cada tramo redondea a 0 kWh.
        var antes = new DateTime(2026, 12, 8, 5, 59, 59, 999, DateTimeKind.Utc);

        await RegistrarAsync(cs, antes, 1m);
        var r = await RegistrarAsync(cs, antes.AddMilliseconds(2), 1m);

        await using var c = new SqlConnection(cs);
        var medicion = await c.ExecuteScalarAsync<decimal>("SELECT EnergiaKWh FROM telemetry.Medicion WHERE MedicionId = @id", new { id = r.MedicionId });
        Assert.Equal(await DiarioAsync(cs, new DateOnly(2026, 12, 7)) + await DiarioAsync(cs, new DateOnly(2026, 12, 8)), medicion);
    }

    [Fact]
    public async Task Intervalo_que_cruza_la_hora_se_reparte_en_dos_tramos()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var antes = new DateTime(2026, 12, 7, 18, 59, 57, DateTimeKind.Utc);   // 12:59:57 local

        await RegistrarAsync(cs, antes, 3600m);
        await RegistrarAsync(cs, antes.AddSeconds(5), 3600m);

        var horas = await HorariosAsync(cs);
        Assert.Equal(2, horas.Count);
        Assert.Equal(new DateTime(2026, 12, 7, 12, 0, 0), horas[0].Hora);
        Assert.Equal(0.003m, horas[0].Energia);   // 3 s × 3600 W
        Assert.Equal(new DateTime(2026, 12, 7, 13, 0, 0), horas[1].Hora);
        Assert.Equal(0.002m, horas[1].Energia);   // 2 s
    }

    [Fact]
    public async Task Cien_muestras_en_paralelo_suman_lo_mismo_que_en_orden()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var muestras = Enumerable.Range(0, 100).Select(i => (Instante: T0.AddSeconds(5 * i), Id: Guid.NewGuid())).ToList();

        // Cada muestra llega dos veces (reentrega QoS 1) y todas a la vez: el orden de llegada no está garantizado.
        await Task.WhenAll(muestras.Concat(muestras).Select(m => Task.Run(() => RegistrarAsync(cs, m.Instante, 1000m, mensajeId: m.Id))));

        await using var c = new SqlConnection(cs);
        Assert.Equal(100, await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM telemetry.Medicion"));
        var integrada = await c.ExecuteScalarAsync<decimal>("SELECT COALESCE(SUM(EnergiaKWh), 0) FROM telemetry.Medicion");
        var diario = await DiarioAsync(cs, new DateOnly(2026, 12, 7));
        var horario = (await HorariosAsync(cs)).Sum(h => h.Energia);
        // Con llegadas desordenadas se pierden los intervalos de las muestras atrasadas, pero nunca se cuenta dos veces.
        Assert.InRange(diario, 0m, 99 * 0.001388889m + Tolerancia);
        Assert.InRange(diario - integrada, -100 * Tolerancia, 100 * Tolerancia);
        Assert.InRange(horario - diario, -100 * Tolerancia, 100 * Tolerancia);
    }

    [Fact]
    public async Task En_orden_secuencial_cien_muestras_suman_99_intervalos()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);

        foreach (var i in Enumerable.Range(0, 100))
            await RegistrarAsync(cs, T0.AddSeconds(5 * i), 1000m);

        Assert.InRange(await DiarioAsync(cs, new DateOnly(2026, 12, 7)) - 99 * 0.001388889m, -100 * Tolerancia, 100 * Tolerancia);
    }

    [Fact]
    public async Task Muestra_de_demostracion_no_toca_el_contexto_normal()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var sesion = await CrearSesionAsync(cs);
        await RegistrarAsync(cs, T0, 1000m);

        var virtual0 = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        await RegistrarAsync(cs, virtual0, 1000m, sesion: sesion);
        var demo = await RegistrarAsync(cs, virtual0.AddSeconds(5), 1000m, sesion: sesion);

        Assert.Equal("INSERTADA", demo.Resultado);
        Assert.Equal(0.001388889m, demo.ConsumoHoyKWh);
        Assert.Equal(0m, await DiarioAsync(cs, new DateOnly(2026, 12, 7)));
        Assert.Equal(0.001388889m, await DiarioAsync(cs, new DateOnly(2026, 1, 1), sesion: sesion));
        await using var c = new SqlConnection(cs);
        Assert.Equal(T0, await c.ExecuteScalarAsync<DateTime>("SELECT UltimaLecturaUtc FROM devices.Dispositivo WHERE DispositivoId = 1"));
    }

    [Fact]
    public async Task Sesion_detenida_o_dispositivo_fuera_de_la_sesion_rechaza_muestras()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var cerrada = await CrearSesionAsync(cs, estado: "cerrada");
        var (otroHogar, otroDispositivo) = await CrearOtroHogarAsync(cs);
        var activa = await CrearSesionAsync(cs);

        Assert.Equal("RECHAZADA", (await RegistrarAsync(cs, T0, 100m, sesion: cerrada)).Resultado);
        Assert.Equal("RECHAZADA", (await RegistrarAsync(cs, T0, 100m, dispositivoId: otroDispositivo, hogarId: otroHogar, sesion: activa)).Resultado);
        Assert.Equal("RECHAZADA", (await RegistrarAsync(cs, T0, 100m, sesion: Guid.NewGuid())).Resultado);
    }

    [Fact]
    public async Task Primera_muestra_pasa_el_sensor_a_activo_y_actualiza_la_recepcion()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var recibido = T0.AddSeconds(1);

        var primera = await RegistrarAsync(cs, T0, 100m, recibido: recibido);
        var segunda = await RegistrarAsync(cs, T0.AddSeconds(5), 100m);

        Assert.True(primera.CambioAActivo);
        Assert.False(segunda.CambioAActivo);
        await using var c = new SqlConnection(cs);
        var (estado, recepcion) = await c.QuerySingleAsync<(string, DateTime)>(
            "SELECT EstadoSensor, UltimaRecepcionUtc FROM devices.Dispositivo WHERE DispositivoId = 1");
        Assert.Equal("activo", estado);
        Assert.True(recepcion >= recibido);
    }
}
