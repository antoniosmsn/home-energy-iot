using System.Data;
using Dapper;
using HomeEnergy.IntegrationTests.Alerts;
using HomeEnergy.IntegrationTests.Automation;
using Microsoft.Data.SqlClient;

namespace HomeEnergy.IntegrationTests.Simulation;

/// <summary>
/// Alertas, comandos y horarios dentro de una demostración (RF-35, RNF-16; CP-20): usan la copia de la sesión y su reloj
/// virtual, no tocan el modo normal y el reloj no avanza más allá de un comando pendiente.
/// </summary>
public sealed class AutomatizacionDemostracionSqlTests(SqlServerFixture sql)
{
    // 17:59Z = 11:59 locales del lunes 7 de diciembre.
    private static readonly DateTime InicioVirtual = new(2026, 12, 7, 17, 59, 0, DateTimeKind.Utc);
    private static readonly DateTime Ahora = new(2026, 12, 8, 15, 0, 0, DateTimeKind.Utc);

    private static async Task<Guid> SesionAsync(string cs, int dispositivoId, int hogarId = 1)
    {
        var sesion = Guid.NewGuid();
        await using var c = new SqlConnection(cs);
        Assert.Equal("OK", await c.QuerySingleAsync<string>("simulation.PRC_SIMULACION_CREAR", new
        {
            SesionSimulacionId = sesion, HogarId = hogarId, DispositivoIds = dispositivoId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Velocidad = (short)60, InicioVirtualUtc = InicioVirtual, AhoraUtc = Ahora,
        }, commandType: CommandType.StoredProcedure));
        return sesion;
    }

    private static async Task<T> EscalarAsync<T>(string cs, string texto, object p)
    {
        await using var c = new SqlConnection(cs);
        return await c.ExecuteScalarAsync<T>(texto, p) ?? throw new InvalidOperationException(texto);
    }

    private static async Task<string> TickAsync(string cs, Guid sesion, long tick)
    {
        await using var c = new SqlConnection(cs);
        await c.QuerySingleAsync("simulation.PRC_SIMULACION_TICK_ACK", new
        {
            SesionSimulacionId = sesion, Tick = tick, InstanteVirtualUtc = InicioVirtual.AddSeconds(5 * tick), Muestras = 0, AhoraUtc = Ahora,
        }, commandType: CommandType.StoredProcedure);
        return "ok";
    }

    private static Task<long?> UltimoTickAsync(string cs, Guid sesion) =>
        EscalarAsync<long?>(cs, "SELECT COALESCE(UltimoTickConfirmado, -1) FROM simulation.SesionSimulacion WHERE SesionSimulacionId = @sesion", new { sesion });

    private static async Task ComandoPendienteAsync(string cs, int dispositivoId, Guid sesion, DateTime instanteVirtual, DateTime expira)
    {
        await using var c = new SqlConnection(cs);
        await c.ExecuteAsync("""
            INSERT INTO automation.Comando (ComandoId, HogarId, DispositivoId, SesionSimulacionId, Accion, Origen, Estado, Revision, Secuencia,
                InstanteVirtualUtc, CreadoUtc, ExpiraUtc)
            VALUES (NEWID(), 1, @dispositivoId, @sesion, N'apagar', N'limite', N'pendiente', 1, 1, @instanteVirtual, @ahora, @expira);
            """, new { dispositivoId, sesion, instanteVirtual, expira, ahora = Ahora });
    }

    [Fact]
    public async Task Copia_de_un_equipo_bloqueado_por_limite_empieza_encendida_y_sin_bloqueo()
    {
        // El bloqueo es del día real; la demostración es otro día y la PWA no tiene control dentro de ella, así que la
        // copia de un equipo apagado por límite no puede quedar apagada toda la demostración.
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await ComandosSqlTests.EquipoControlableAsync(cs);
        var apagado = await ComandosSqlTests.EquipoControlableAsync(cs);
        await using (var c = new SqlConnection(cs))
            await c.ExecuteAsync("""
                UPDATE devices.Dispositivo SET EstadoConfirmado = 0, BloqueadoPorLimite = 1 WHERE DispositivoId = @tv;
                UPDATE devices.Dispositivo SET EstadoConfirmado = 0 WHERE DispositivoId = @apagado;
                """, new { tv, apagado });

        var sesion = await SesionAsync(cs, tv);

        Assert.Equal((true, false), (await EscalarAsync<bool>(cs, "SELECT EstadoConfirmado FROM simulation.DispositivoSimulacion WHERE SesionSimulacionId = @sesion", new { sesion }),
            await EscalarAsync<bool>(cs, "SELECT BloqueadoPorLimite FROM simulation.DispositivoSimulacion WHERE SesionSimulacionId = @sesion", new { sesion })));
        var normal = await ComandosSqlTests.EquipoAsync(cs, tv);
        Assert.Equal(((bool?)false, true), (normal.Estado, normal.Bloqueado));
        // Un equipo apagado sin bloqueo conserva su estado en la copia.
        await using (var c = new SqlConnection(cs))
            await c.ExecuteAsync("UPDATE simulation.SesionSimulacion SET Estado = N'cerrada' WHERE SesionSimulacionId = @sesion", new { sesion });
        var sesion2 = await SesionAsync(cs, apagado);
        Assert.False(await EscalarAsync<bool>(cs, "SELECT EstadoConfirmado FROM simulation.DispositivoSimulacion WHERE SesionSimulacionId = @sesion2", new { sesion2 }));
    }

    [Fact]
    public async Task CP20_alerta_y_apagado_de_la_demostracion_no_tocan_el_normal()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await ComandosSqlTests.EquipoControlableAsync(cs);
        var sesion = await SesionAsync(cs, tv);
        await using (var c = new SqlConnection(cs))
            await c.ExecuteAsync("""
                UPDATE simulation.DispositivoSimulacion SET LimiteKWh = 0.01, ApagadoAutomatico = 1 WHERE SesionSimulacionId = @sesion;
                UPDATE simulation.SesionSimulacion SET Estado = N'activa' WHERE SesionSimulacionId = @sesion;
                """, new { sesion });

        await AlertasSqlTests.RegistrarAsync(cs, tv, InicioVirtual, sesion: sesion);
        var r = await AlertasSqlTests.RegistrarAsync(cs, tv, InicioVirtual.AddSeconds(5), sesion: sesion);
        Assert.NotNull(r.AlertaId);
        var secuencia = await EscalarAsync<long>(cs, "SELECT Secuencia FROM automation.Comando WHERE ComandoId = @id", new { id = r.ComandoId });
        Assert.Equal(1, secuencia); // la copia tiene su propia secuencia
        await ComandosSqlTests.AcusarAsync(cs, r.ComandoId!.Value, tv, secuencia, "applied", false, Ahora.AddSeconds(1), sesion: sesion);

        Assert.Equal(0, await EscalarAsync<int>(cs, "SELECT COUNT(*) FROM alerts.Alerta WHERE SesionSimulacionId IS NULL", new { }));
        Assert.Equal(0, await EscalarAsync<int>(cs, "SELECT COUNT(*) FROM automation.Comando WHERE SesionSimulacionId IS NULL", new { }));
        Assert.Equal((false, true), (await EscalarAsync<bool>(cs, "SELECT EstadoConfirmado FROM simulation.DispositivoSimulacion WHERE SesionSimulacionId = @sesion", new { sesion }),
            await EscalarAsync<bool>(cs, "SELECT BloqueadoPorLimite FROM simulation.DispositivoSimulacion WHERE SesionSimulacionId = @sesion", new { sesion })));
        var normal = await ComandosSqlTests.EquipoAsync(cs, tv);
        Assert.Equal(((bool?)null, false, 0L), (normal.Estado, normal.Bloqueado, normal.Aplicada));
    }

    [Fact]
    public async Task Crear_la_sesion_copia_los_horarios_activos()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await ComandosSqlTests.EquipoControlableAsync(cs);
        var activo = await HorariosSqlTests.GuardarAsync(cs, tv, "apagar", 127, new TimeSpan(12, 0, 0));
        await HorariosSqlTests.GuardarAsync(cs, tv, "encender", 127, new TimeSpan(7, 0, 0), activo: false);

        var sesion = await SesionAsync(cs, tv);

        var json = await EscalarAsync<string>(cs, "SELECT HorariosJson FROM simulation.DispositivoSimulacion WHERE SesionSimulacionId = @sesion", new { sesion });
        Assert.Equal($$"""[{"horarioId":{{activo.HorarioId}},"accion":"apagar","diasSemana":127,"hora":"12:00:00"}]""", json);
    }

    [Fact]
    public async Task Horario_de_la_demostracion_se_ejecuta_con_el_reloj_virtual()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await ComandosSqlTests.EquipoControlableAsync(cs);
        await HorariosSqlTests.GuardarAsync(cs, tv, "apagar", 127, new TimeSpan(12, 0, 0));
        var sesion = await SesionAsync(cs, tv);
        await using var c = new SqlConnection(cs);

        // El reloj virtual aún no llega a las 12:00 locales: no se ejecuta.
        await c.ExecuteAsync("UPDATE simulation.SesionSimulacion SET Estado = N'activa', InstanteVirtualUtc = @t WHERE SesionSimulacionId = @sesion",
            new { sesion, t = InicioVirtual.AddSeconds(55) });
        Assert.Empty(await c.QueryAsync("automation.PRC_HORARIO_EJECUTAR_DEMOSTRACIONES", new { AhoraUtc = Ahora }, commandType: CommandType.StoredProcedure));

        await c.ExecuteAsync("UPDATE simulation.SesionSimulacion SET InstanteVirtualUtc = @t WHERE SesionSimulacionId = @sesion",
            new { sesion, t = InicioVirtual.AddMinutes(3) });
        var creados = (await c.QueryAsync("automation.PRC_HORARIO_EJECUTAR_DEMOSTRACIONES", new { AhoraUtc = Ahora }, commandType: CommandType.StoredProcedure)).ToList();
        var segunda = await c.QueryAsync("automation.PRC_HORARIO_EJECUTAR_DEMOSTRACIONES", new { AhoraUtc = Ahora.AddSeconds(10) }, commandType: CommandType.StoredProcedure);

        var cmd = Assert.Single(creados);
        Assert.Equal((sesion, tv), ((Guid)cmd.SesionSimulacionId, (int)cmd.DispositivoId));
        Assert.Equal(("horario", InicioVirtual.AddMinutes(1)), await c.QuerySingleAsync<(string, DateTime)>(
            "SELECT Origen, InstanteVirtualUtc FROM automation.Comando WHERE ComandoId = @id", new { id = (Guid)cmd.ComandoId }));
        Assert.Empty(segunda);
        Assert.Equal(1, await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM automation.EjecucionHorario WHERE SesionSimulacionId = @sesion", new { sesion }));
        Assert.Equal(0, await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM automation.EjecucionHorario WHERE SesionSimulacionId IS NULL"));
    }

    [Fact]
    public async Task Horarios_de_varias_demostraciones_se_ejecutan_en_el_mismo_ciclo()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv1 = await ComandosSqlTests.EquipoControlableAsync(cs);
        await using var c = new SqlConnection(cs);
        var hogar2 = await c.QuerySingleAsync<int>("""
            INSERT INTO [identity].Usuario (Correo, Nombre, HashContrasena, AvisoAceptadoUtc, Rol, Activo)
            VALUES (N'otro@local.test', N'Otro', N'!', SYSUTCDATETIME(), N'UsuarioHogar', 1);
            INSERT INTO households.Hogar (UsuarioId) VALUES (SCOPE_IDENTITY());
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """);
        var tv2 = await AlertasSqlTests.CrearEquipoAsync(cs, null, hogarId: hogar2);
        await c.ExecuteAsync("UPDATE devices.Dispositivo SET ControlRemotoHabilitado = 1 WHERE DispositivoId = @tv2", new { tv2 });
        await HorariosSqlTests.GuardarAsync(cs, tv1, "apagar", 127, new TimeSpan(12, 0, 0));
        await HorariosSqlTests.GuardarAsync(cs, tv2, "apagar", 127, new TimeSpan(12, 0, 0), hogarId: hogar2);
        var s1 = await SesionAsync(cs, tv1);
        var s2 = await SesionAsync(cs, tv2, hogarId: hogar2);
        await c.ExecuteAsync("UPDATE simulation.SesionSimulacion SET Estado = N'activa', InstanteVirtualUtc = @t WHERE SesionSimulacionId IN (@s1, @s2)",
            new { s1, s2, t = InicioVirtual.AddMinutes(3) });

        var creados = (await c.QueryAsync("automation.PRC_HORARIO_EJECUTAR_DEMOSTRACIONES", new { AhoraUtc = Ahora }, commandType: CommandType.StoredProcedure)).ToList();

        Assert.Equal(2, creados.Count);
        Assert.Equal(2, await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM automation.EjecucionHorario WHERE SesionSimulacionId IN (@s1, @s2)", new { s1, s2 }));
    }

    [Fact]
    public async Task Paso_posterior_a_un_comando_pendiente_no_se_confirma()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await ComandosSqlTests.EquipoControlableAsync(cs);
        var sesion = await SesionAsync(cs, tv);
        await ComandoPendienteAsync(cs, tv, sesion, InicioVirtual.AddSeconds(5), Ahora.AddSeconds(10));

        foreach (var t in new long[] { 0, 1, 2, 3 })
            await TickAsync(cs, sesion, t);
        Assert.Equal(1, await UltimoTickAsync(cs, sesion)); // el paso 2 (instante + 10 s) espera al comando

        await using (var c = new SqlConnection(cs))
            await c.ExecuteAsync("UPDATE automation.Comando SET Estado = N'confirmado' WHERE SesionSimulacionId = @sesion", new { sesion });
        await TickAsync(cs, sesion, 4);
        Assert.Equal(4, await UltimoTickAsync(cs, sesion));
    }

    [Fact]
    public async Task Reloj_espera_la_ocurrencia_de_un_horario_sin_evaluar()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await ComandosSqlTests.EquipoControlableAsync(cs);
        await HorariosSqlTests.GuardarAsync(cs, tv, "apagar", 127, new TimeSpan(12, 0, 0));
        var sesion = await SesionAsync(cs, tv);

        for (long t = 0; t <= 14; t++)
            await TickAsync(cs, sesion, t);
        Assert.Equal(12, await UltimoTickAsync(cs, sesion)); // tick 12 = 12:00:00 locales: no pasa de ahí sin evaluar el horario

        await using (var c = new SqlConnection(cs))
        {
            Assert.Single(await c.QueryAsync("automation.PRC_HORARIO_EJECUTAR_DEMOSTRACIONES", new { AhoraUtc = Ahora }, commandType: CommandType.StoredProcedure));
            await c.ExecuteAsync("UPDATE automation.Comando SET Estado = N'confirmado' WHERE SesionSimulacionId = @sesion", new { sesion });
        }
        await TickAsync(cs, sesion, 15);
        Assert.Equal(15, await UltimoTickAsync(cs, sesion));
    }

    [Fact]
    public async Task Comando_vencido_no_detiene_el_reloj()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await ComandosSqlTests.EquipoControlableAsync(cs);
        var sesion = await SesionAsync(cs, tv);
        await ComandoPendienteAsync(cs, tv, sesion, InicioVirtual.AddSeconds(5), Ahora);

        foreach (var t in new long[] { 0, 1, 2 })
            await TickAsync(cs, sesion, t);
        Assert.Equal(2, await UltimoTickAsync(cs, sesion));
    }

    [Fact]
    public async Task Comando_manual_de_la_demostracion_lleva_el_instante_virtual_actual()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await ComandosSqlTests.EquipoControlableAsync(cs);
        var sesion = await SesionAsync(cs, tv);
        await using (var c = new SqlConnection(cs))
            await c.ExecuteAsync("UPDATE simulation.SesionSimulacion SET Estado = N'activa', InstanteVirtualUtc = @t WHERE SesionSimulacionId = @sesion",
                new { sesion, t = InicioVirtual.AddMinutes(2) });

        var s = await ComandosSqlTests.SolicitarAsync(cs, tv, "apagar", Ahora, sesion: sesion);

        Assert.Equal(InicioVirtual.AddMinutes(2), await EscalarAsync<DateTime>(cs,
            "SELECT InstanteVirtualUtc FROM automation.Comando WHERE ComandoId = @id", new { id = s.ComandoId }));
    }

    [Fact]
    public async Task Detener_la_sesion_vence_sus_comandos_pendientes()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await ComandosSqlTests.EquipoControlableAsync(cs);
        var sesion = await SesionAsync(cs, tv);
        await ComandoPendienteAsync(cs, tv, sesion, InicioVirtual.AddSeconds(5), Ahora.AddSeconds(10));
        await ComandosSqlTests.SolicitarAsync(cs, tv, "apagar", Ahora); // el normal no se toca
        await using var c = new SqlConnection(cs);

        Assert.Equal("OK", await c.QuerySingleAsync<string>("simulation.PRC_SIMULACION_DETENER",
            new { HogarId = 1, SesionSimulacionId = sesion, AhoraUtc = Ahora.AddSeconds(1) }, commandType: CommandType.StoredProcedure));

        Assert.Equal("sin_respuesta", await c.ExecuteScalarAsync<string>("SELECT Estado FROM automation.Comando WHERE SesionSimulacionId = @sesion", new { sesion }));
        Assert.Equal("pendiente", await c.ExecuteScalarAsync<string>("SELECT Estado FROM automation.Comando WHERE SesionSimulacionId IS NULL"));
    }
}
