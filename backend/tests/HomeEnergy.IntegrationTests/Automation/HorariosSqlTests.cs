using System.Data;
using Dapper;
using HomeEnergy.IntegrationTests.Alerts;
using Microsoft.Data.SqlClient;

namespace HomeEnergy.IntegrationTests.Automation;

/// <summary>
/// Horarios de encendido y apagado en modo normal (RF-23; CP-07 y CP-21 con horarios) en SQL Server real: cada ocurrencia
/// se ejecuta u omite una sola vez, dentro de una ventana de 60 s, sin depender de DATEFIRST.
/// </summary>
public sealed class HorariosSqlTests(SqlServerFixture sql)
{
    // 18:00Z = 12:00 locales del lunes 7 de diciembre de 2026.
    private static readonly DateTime T0 = new(2026, 12, 7, 18, 0, 0, DateTimeKind.Utc);
    private const byte Todos = 127;
    private const byte Lunes = 1;
    private const byte Martes = 2;

    public sealed record Guardado(string Resultado, int? HorarioId);

    public sealed record Creado(Guid ComandoId, int HogarId, int DispositivoId, string Accion);

    internal static async Task<Guardado> GuardarAsync(string cs, int dispositivoId, string accion, byte dias, TimeSpan hora, bool activo = true,
        int? horarioId = null, int hogarId = 1, DateTime? ahora = null)
    {
        await using var c = new SqlConnection(cs);
        return await c.QuerySingleAsync<Guardado>("automation.PRC_HORARIO_GUARDAR", new
        {
            HogarId = hogarId, UsuarioId = (int?)null, DispositivoId = dispositivoId, HorarioId = horarioId, Accion = accion, DiasSemana = dias,
            Hora = hora, Activo = activo, AhoraUtc = ahora ?? T0.AddDays(-1),
        }, commandType: CommandType.StoredProcedure);
    }

    private static async Task<List<Creado>> EjecutarAsync(string cs, DateTime ahora, int? datefirst = null)
    {
        await using var c = new SqlConnection(cs);
        await c.OpenAsync();
        if (datefirst is { } df)
            await c.ExecuteAsync($"SET DATEFIRST {df};");
        return [.. await c.QueryAsync<Creado>("automation.PRC_HORARIO_EJECUTAR_PENDIENTES", new { AhoraUtc = ahora },
            commandType: CommandType.StoredProcedure)];
    }

    private static async Task<List<(string Resultado, string? Motivo)>> EjecucionesAsync(string cs, int horarioId)
    {
        await using var c = new SqlConnection(cs);
        return [.. await c.QueryAsync<(string, string?)>("SELECT Resultado, Motivo FROM automation.EjecucionHorario WHERE HorarioId = @horarioId", new { horarioId })];
    }

    private static async Task<int> BitacoraAsync(string cs, string evento)
    {
        await using var c = new SqlConnection(cs);
        return await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM audit.Bitacora WHERE Evento = @evento", new { evento });
    }

    [Fact]
    public async Task Pausar_un_horario_con_el_control_remoto_deshabilitado_se_permite_y_reactivarlo_no()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await ComandosSqlTests.EquipoControlableAsync(cs);
        var h = await GuardarAsync(cs, tv, "encender", Todos, new TimeSpan(7, 0, 0));
        await using var c = new SqlConnection(cs);
        await c.ExecuteAsync("UPDATE devices.Dispositivo SET ControlRemotoHabilitado = 0 WHERE DispositivoId = @tv", new { tv });

        var pausa = await GuardarAsync(cs, tv, "apagar", Lunes, new TimeSpan(9, 0, 0), activo: false, horarioId: h.HorarioId);

        Assert.Equal("OK", pausa.Resultado);
        Assert.Equal(("apagar", Lunes, new TimeSpan(9, 0, 0), false), await c.QuerySingleAsync<(string, byte, TimeSpan, bool)>(
            "SELECT Accion, DiasSemana, Hora, Activo FROM automation.Horario WHERE HorarioId = @id", new { id = h.HorarioId }));
        // Reactivarlo sí exige el control remoto.
        Assert.Equal("NO_CONTROLABLE", (await GuardarAsync(cs, tv, "encender", Todos, new TimeSpan(7, 0, 0), horarioId: h.HorarioId)).Resultado);
    }

    [Fact]
    public async Task Eliminar_un_horario_conserva_las_ejecuciones_de_las_demostraciones_y_eliminar_la_cuenta_las_borra()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await ComandosSqlTests.EquipoControlableAsync(cs);
        var h = (await GuardarAsync(cs, tv, "apagar", Todos, new TimeSpan(12, 0, 0))).HorarioId!.Value;
        var demo = Guid.NewGuid();
        await using var c = new SqlConnection(cs);
        await c.ExecuteAsync("""
            INSERT INTO simulation.SesionSimulacion (SesionSimulacionId, HogarId, Velocidad, InicioVirtualUtc, InicioRealUtc, Estado, Revision)
            VALUES (@demo, 1, 1440, @T0, @T0, N'cerrada', 1);
            INSERT INTO automation.EjecucionHorario (HorarioId, SesionSimulacionId, OcurrenciaLocal, Resultado, CreadoUtc)
            VALUES (@h, NULL, '2026-12-07T12:00:00', N'omitido', @T0), (@h, @demo, '2026-12-07T12:00:00', N'omitido', @T0);
            """, new { demo, T0, h });

        await c.ExecuteAsync("automation.PRC_HORARIO_ELIMINAR", new { HogarId = 1, DispositivoId = tv, HorarioId = h }, commandType: CommandType.StoredProcedure);

        // La demostración ya copió el horario: su registro de ejecuciones evita repetir ocurrencias y se queda.
        Assert.Equal([demo], (await c.QueryAsync<Guid?>("SELECT SesionSimulacionId FROM automation.EjecucionHorario")).ToList());

        var usuario = await c.ExecuteScalarAsync<int>("SELECT UsuarioId FROM households.Hogar WHERE HogarId = 1");
        await c.ExecuteAsync("[identity].PRC_CUENTA_ELIMINAR", new { UsuarioId = usuario }, commandType: CommandType.StoredProcedure);

        Assert.Equal(0, await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM automation.EjecucionHorario"));
    }

    [Fact]
    public async Task Horario_vencido_crea_un_comando_de_origen_horario()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await ComandosSqlTests.EquipoControlableAsync(cs);
        var h = await GuardarAsync(cs, tv, "apagar", Todos, new TimeSpan(12, 0, 0));
        Assert.Equal("OK", h.Resultado);

        var creados = await EjecutarAsync(cs, T0.AddSeconds(10));

        var cmd = Assert.Single(creados);
        Assert.Equal((1, tv, "apagar"), (cmd.HogarId, cmd.DispositivoId, cmd.Accion));
        await using var c = new SqlConnection(cs);
        Assert.Equal(("horario", "pendiente"), await c.QuerySingleAsync<(string, string)>(
            "SELECT Origen, Estado FROM automation.Comando WHERE ComandoId = @id", new { id = cmd.ComandoId }));
        Assert.Equal([("enviado", (string?)null)], await EjecucionesAsync(cs, h.HorarioId!.Value));
        Assert.Equal(1, await BitacoraAsync(cs, "HORARIO_EJECUTADO"));
    }

    [Fact]
    public async Task Horario_no_se_ejecuta_dos_veces_en_la_misma_ocurrencia()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await ComandosSqlTests.EquipoControlableAsync(cs);
        var h = await GuardarAsync(cs, tv, "apagar", Todos, new TimeSpan(12, 0, 0));

        var primera = await EjecutarAsync(cs, T0.AddSeconds(10));
        var segunda = await EjecutarAsync(cs, T0.AddSeconds(20));
        var paralelas = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => EjecutarAsync(cs, T0.AddSeconds(30))));

        Assert.Single(primera);
        Assert.Empty(segunda);
        Assert.All(paralelas, Assert.Empty);
        Assert.Single(await EjecucionesAsync(cs, h.HorarioId!.Value));
    }

    [Fact]
    public async Task Ocurrencia_de_hace_mas_de_60_s_no_se_ejecuta()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await ComandosSqlTests.EquipoControlableAsync(cs);
        var h = await GuardarAsync(cs, tv, "apagar", Todos, new TimeSpan(12, 0, 0));

        Assert.Empty(await EjecutarAsync(cs, T0.AddSeconds(61)));
        Assert.Empty(await EjecutarAsync(cs, T0.AddSeconds(-1))); // todavía no llega
        Assert.Empty(await EjecucionesAsync(cs, h.HorarioId!.Value));
    }

    [Fact]
    public async Task Horario_creado_o_editado_despues_de_su_hora_no_se_ejecuta_retroactivamente()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await ComandosSqlTests.EquipoControlableAsync(cs);
        var otro = await ComandosSqlTests.EquipoControlableAsync(cs);
        await GuardarAsync(cs, tv, "apagar", Todos, new TimeSpan(12, 0, 0), ahora: T0.AddSeconds(30));
        var h = await GuardarAsync(cs, otro, "apagar", Todos, new TimeSpan(11, 0, 0));
        await GuardarAsync(cs, otro, "apagar", Todos, new TimeSpan(12, 0, 0), horarioId: h.HorarioId, ahora: T0.AddSeconds(30));

        Assert.Empty(await EjecutarAsync(cs, T0.AddSeconds(40)));
    }

    [Fact]
    public async Task Ocurrencia_de_medianoche_se_toma_del_dia_anterior()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await ComandosSqlTests.EquipoControlableAsync(cs);
        await GuardarAsync(cs, tv, "apagar", Lunes, new TimeSpan(23, 59, 30));

        // 00:00:10 locales del martes 8 = 06:00:10Z: la ocurrencia del lunes a las 23:59:30 cae en la ventana.
        Assert.Single(await EjecutarAsync(cs, new DateTime(2026, 12, 8, 6, 0, 10, DateTimeKind.Utc)));
    }

    [Fact]
    public async Task CP07_horario_de_encendido_no_enciende_un_equipo_bloqueado()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await ComandosSqlTests.EquipoControlableAsync(cs);
        await using (var c = new SqlConnection(cs))
            await c.ExecuteAsync("UPDATE devices.Dispositivo SET BloqueadoPorLimite = 1, EstadoConfirmado = 0 WHERE DispositivoId = @tv", new { tv });
        var h = await GuardarAsync(cs, tv, "encender", Todos, new TimeSpan(12, 0, 0));

        Assert.Empty(await EjecutarAsync(cs, T0.AddSeconds(5)));

        Assert.Equal([("omitido", (string?)"BLOQUEADO")], await EjecucionesAsync(cs, h.HorarioId!.Value));
        Assert.Equal(1, await BitacoraAsync(cs, "HORARIO_OMITIDO"));
        Assert.True((await ComandosSqlTests.EquipoAsync(cs, tv)).Bloqueado);
    }

    [Fact]
    public async Task Horario_con_un_comando_pendiente_se_omite()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await ComandosSqlTests.EquipoControlableAsync(cs);
        var h = await GuardarAsync(cs, tv, "apagar", Todos, new TimeSpan(12, 0, 0));
        await ComandosSqlTests.SolicitarAsync(cs, tv, "encender", T0);

        Assert.Empty(await EjecutarAsync(cs, T0.AddSeconds(5)));
        Assert.Equal([("omitido", (string?)"PENDIENTE")], await EjecucionesAsync(cs, h.HorarioId!.Value));
    }

    [Fact]
    public async Task CP21_horario_de_apagado_en_protegido_se_rechaza()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var refri = await AlertasSqlTests.CrearEquipoAsync(cs, null, "Refrigeradora");

        Assert.Equal("PROTEGIDO", (await GuardarAsync(cs, refri, "apagar", Todos, new TimeSpan(12, 0, 0))).Resultado);
        Assert.Equal("NO_CONTROLABLE", (await GuardarAsync(cs, refri, "encender", Todos, new TimeSpan(12, 0, 0))).Resultado);
        var tvSinControl = await ComandosSqlTests.EquipoControlableAsync(cs, control: false);
        Assert.Equal("NO_CONTROLABLE", (await GuardarAsync(cs, tvSinControl, "apagar", Todos, new TimeSpan(12, 0, 0))).Resultado);
    }

    [Fact]
    public async Task Horario_contradictorio_devuelve_409()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await ComandosSqlTests.EquipoControlableAsync(cs);
        var h = await GuardarAsync(cs, tv, "apagar", (byte)(Lunes | Martes), new TimeSpan(22, 0, 0));

        Assert.Equal("CONFLICTO", (await GuardarAsync(cs, tv, "encender", Martes, new TimeSpan(22, 0, 0))).Resultado);
        Assert.Equal("CONFLICTO", (await GuardarAsync(cs, tv, "apagar", Lunes, new TimeSpan(22, 0, 0))).Resultado); // duplicado
        Assert.Equal("OK", (await GuardarAsync(cs, tv, "encender", 4, new TimeSpan(22, 0, 0))).Resultado);    // miércoles
        Assert.Equal("OK", (await GuardarAsync(cs, tv, "encender", Martes, new TimeSpan(22, 0, 0), activo: false)).Resultado);
        // Editarse a sí mismo no es un conflicto.
        Assert.Equal("OK", (await GuardarAsync(cs, tv, "apagar", (byte)(Todos & ~4), new TimeSpan(22, 0, 0), horarioId: h.HorarioId)).Resultado);
    }

    [Fact]
    public async Task Dia_de_la_semana_no_depende_de_DATEFIRST()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await ComandosSqlTests.EquipoControlableAsync(cs);
        var otro = await ComandosSqlTests.EquipoControlableAsync(cs);
        await GuardarAsync(cs, tv, "apagar", Lunes, new TimeSpan(12, 0, 0));
        await GuardarAsync(cs, otro, "apagar", Martes, new TimeSpan(12, 0, 0));

        var creados = await EjecutarAsync(cs, T0.AddSeconds(5), datefirst: 7);

        Assert.Equal(tv, Assert.Single(creados).DispositivoId);
    }

    [Fact]
    public async Task Horario_de_otro_hogar_devuelve_404()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await ComandosSqlTests.EquipoControlableAsync(cs);
        var h = await GuardarAsync(cs, tv, "apagar", Todos, new TimeSpan(12, 0, 0));

        Assert.Equal("NO_ENCONTRADO", (await GuardarAsync(cs, tv, "apagar", Todos, new TimeSpan(13, 0, 0), hogarId: 2)).Resultado);
        Assert.Equal("NO_ENCONTRADO", (await GuardarAsync(cs, tv, "apagar", Todos, new TimeSpan(13, 0, 0), horarioId: h.HorarioId! + 100)).Resultado);
        await using var c = new SqlConnection(cs);
        Assert.Equal("NO_ENCONTRADO", await c.QuerySingleAsync<string>("automation.PRC_HORARIO_ELIMINAR",
            new { HogarId = 2, UsuarioId = (int?)null, DispositivoId = tv, HorarioId = h.HorarioId }, commandType: CommandType.StoredProcedure));
        Assert.Equal("OK", await c.QuerySingleAsync<string>("automation.PRC_HORARIO_ELIMINAR",
            new { HogarId = 1, UsuarioId = (int?)null, DispositivoId = tv, HorarioId = h.HorarioId }, commandType: CommandType.StoredProcedure));
    }
}
