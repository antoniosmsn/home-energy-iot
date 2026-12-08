using Dapper;
using HomeEnergy.IntegrationTests.Alerts;
using Microsoft.Data.SqlClient;

namespace HomeEnergy.IntegrationTests.Automation;

/// <summary>
/// Apagado automático por límite (RF-25; CP-07, CP-21, RNF-13) decidido dentro de <c>telemetry.PRC_MEDICION_REGISTRAR</c>:
/// un disparo por dispositivo, contexto y día; nunca sobre un equipo protegido; el bloqueo solo lo levanta un encendido
/// manual confirmado y acusado.
/// </summary>
public sealed class ApagadoPorLimiteSqlTests(SqlServerFixture sql)
{
    // 18:00Z = 12:00 locales. 36 000 W durante 5 s = 0,05 kWh por intervalo; con límite 0,01 lo supera la segunda muestra.
    private static readonly DateTime T0 = new(2026, 12, 7, 18, 0, 0, DateTimeKind.Utc);

    private static async Task<int> EquipoConApagadoAsync(string cs, string tipo = "Televisor", bool apagado = true)
    {
        var id = await AlertasSqlTests.CrearEquipoAsync(cs, 0.01m, tipo);
        await using var c = new SqlConnection(cs);
        await c.ExecuteAsync("UPDATE devices.Dispositivo SET ControlRemotoHabilitado = 1, ApagadoAutomatico = @apagado, EstadoConfirmado = 1 WHERE DispositivoId = @id",
            new { id, apagado });
        return id;
    }

    private static async Task<AlertasSqlTests.Registro> SuperarAsync(string cs, int id, DateTime t)
    {
        await AlertasSqlTests.RegistrarAsync(cs, id, t);
        return await AlertasSqlTests.RegistrarAsync(cs, id, t.AddSeconds(5));
    }

    private sealed record Cmd(Guid ComandoId, string Accion, string Origen, string Estado, long Secuencia, DateTime? InstanteVirtualUtc);

    private static async Task<List<Cmd>> ComandosAsync(string cs, int id)
    {
        await using var c = new SqlConnection(cs);
        return (await c.QueryAsync<Cmd>(
            "SELECT ComandoId, Accion, Origen, Estado, Secuencia, InstanteVirtualUtc FROM automation.Comando WHERE DispositivoId = @id ORDER BY Secuencia",
            new { id })).ToList();
    }

    private static async Task<int> CuentaAsync(string cs, string sqlText, object p)
    {
        await using var c = new SqlConnection(cs);
        return await c.ExecuteScalarAsync<int>(sqlText, p);
    }

    [Fact]
    public async Task CP07_superar_el_limite_con_apagado_habilitado_crea_un_apagado_por_limite()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await EquipoConApagadoAsync(cs);

        var r = await SuperarAsync(cs, tv, T0);

        Assert.NotNull(r.AlertaId);
        var cmd = Assert.Single(await ComandosAsync(cs, tv));
        Assert.Equal(r.ComandoId, cmd.ComandoId);
        Assert.Equal(("apagar", "limite", "pendiente"), (cmd.Accion, cmd.Origen, cmd.Estado));
        Assert.Null(cmd.InstanteVirtualUtc);
        Assert.Equal(1, await CuentaAsync(cs, "SELECT COUNT(*) FROM automation.DisparoLimite WHERE DispositivoId = @tv AND DiaLocal = '2026-12-07'", new { tv }));
        Assert.Equal(1, await CuentaAsync(cs, "SELECT COUNT(*) FROM audit.Bitacora WHERE Evento = N'APAGADO_POR_LIMITE'", new { }));
    }

    [Theory]
    [InlineData("Refrigeradora")]
    [InlineData("Equipo médico")]
    [InlineData("Módem/router")]
    [InlineData("Alarma/cámaras")]
    public async Task RNF13_tipo_protegido_no_genera_orden_automatica(string tipo)
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var id = await EquipoConApagadoAsync(cs, tipo); // ApagadoAutomatico = 1 forzado por SQL

        var r = await SuperarAsync(cs, id, T0);

        Assert.NotNull(r.AlertaId);
        Assert.Null(r.ComandoId);
        Assert.Empty(await ComandosAsync(cs, id));
        Assert.Equal(0, await CuentaAsync(cs, "SELECT COUNT(*) FROM automation.DisparoLimite WHERE DispositivoId = @id", new { id }));
    }

    [Fact]
    public async Task Apagado_por_limite_sustituye_un_encendido_pendiente()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await EquipoConApagadoAsync(cs);
        await AlertasSqlTests.RegistrarAsync(cs, tv, T0);
        var encender = await ComandosSqlTests.SolicitarAsync(cs, tv, "encender", T0.AddSeconds(1));

        var r = await AlertasSqlTests.RegistrarAsync(cs, tv, T0.AddSeconds(5));

        var cmds = await ComandosAsync(cs, tv);
        Assert.Equal(2, cmds.Count);
        Assert.Equal((encender.ComandoId!.Value, "sustituido"), (cmds[0].ComandoId, cmds[0].Estado));
        Assert.Equal((r.ComandoId!.Value, "apagar", "pendiente"), (cmds[1].ComandoId, cmds[1].Accion, cmds[1].Estado));
    }

    [Fact]
    public async Task Disparo_unico_por_dia_aunque_el_usuario_reencienda()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await EquipoConApagadoAsync(cs);
        var r = await SuperarAsync(cs, tv, T0);
        var apagar = Assert.Single(await ComandosAsync(cs, tv));
        await ComandosSqlTests.AcusarAsync(cs, apagar.ComandoId, tv, apagar.Secuencia, "applied", false, T0.AddSeconds(6));

        // El usuario reenciende con confirmación y el equipo sigue consumiendo por encima del límite el mismo día.
        var encender = await ComandosSqlTests.SolicitarAsync(cs, tv, "encender", T0.AddSeconds(7), desbloqueo: true);
        await ComandosSqlTests.AcusarAsync(cs, encender.ComandoId!.Value, tv, encender.Secuencia!.Value, "applied", true, T0.AddSeconds(8));
        var otra = await AlertasSqlTests.RegistrarAsync(cs, tv, T0.AddSeconds(10));
        var otraMas = await AlertasSqlTests.RegistrarAsync(cs, tv, T0.AddSeconds(15));

        Assert.NotNull(r.ComandoId);
        Assert.Null(otra.ComandoId);
        Assert.Null(otraMas.ComandoId);
        Assert.Equal(2, (await ComandosAsync(cs, tv)).Count);
        Assert.Equal((true, false), ((await ComandosSqlTests.EquipoAsync(cs, tv)).Estado, (await ComandosSqlTests.EquipoAsync(cs, tv)).Bloqueado));
    }

    [Fact]
    public async Task RNF13_confirmado_el_apagado_queda_bloqueado_y_el_nuevo_dia_no_lo_desbloquea()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await EquipoConApagadoAsync(cs);
        await SuperarAsync(cs, tv, T0);
        var apagar = Assert.Single(await ComandosAsync(cs, tv));

        await ComandosSqlTests.AcusarAsync(cs, apagar.ComandoId, tv, apagar.Secuencia, "applied", false, T0.AddSeconds(6));
        Assert.Equal((false, true), ((await ComandosSqlTests.EquipoAsync(cs, tv)).Estado, (await ComandosSqlTests.EquipoAsync(cs, tv)).Bloqueado));

        // Un día después llegan muestras en 0 W: el bloqueo se mantiene.
        await AlertasSqlTests.RegistrarAsync(cs, tv, T0.AddDays(1), potenciaW: 0);
        await AlertasSqlTests.RegistrarAsync(cs, tv, T0.AddDays(1).AddSeconds(5), potenciaW: 0);
        Assert.True((await ComandosSqlTests.EquipoAsync(cs, tv)).Bloqueado);
        // Un horario o una automatización no puede encenderlo.
        Assert.Equal("BLOQUEADO", (await ComandosSqlTests.SolicitarAsync(cs, tv, "encender", T0.AddDays(1).AddSeconds(6), origen: "horario")).Resultado);
    }

    [Fact]
    public async Task CP21_encendido_manual_tras_el_bloqueo_exige_confirmacion_y_acuse()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await EquipoConApagadoAsync(cs);
        await SuperarAsync(cs, tv, T0);
        var apagar = Assert.Single(await ComandosAsync(cs, tv));
        await ComandosSqlTests.AcusarAsync(cs, apagar.ComandoId, tv, apagar.Secuencia, "applied", false, T0.AddSeconds(6));

        Assert.Equal("REQUIERE_CONFIRMACION", (await ComandosSqlTests.SolicitarAsync(cs, tv, "encender", T0.AddSeconds(7))).Resultado);

        // Sin acuse el equipo sigue bloqueado aunque el comando venza.
        var sinAcuse = await ComandosSqlTests.SolicitarAsync(cs, tv, "encender", T0.AddSeconds(8), desbloqueo: true);
        Assert.Equal("CREADO", sinAcuse.Resultado);
        Assert.True((await ComandosSqlTests.EquipoAsync(cs, tv)).Bloqueado);

        // Con acuse applied se desbloquea.
        var conAcuse = await ComandosSqlTests.SolicitarAsync(cs, tv, "encender", T0.AddSeconds(30), desbloqueo: true);
        Assert.Equal("CREADO", conAcuse.Resultado);
        await ComandosSqlTests.AcusarAsync(cs, conAcuse.ComandoId!.Value, tv, conAcuse.Secuencia!.Value, "applied", true, T0.AddSeconds(31));
        Assert.Equal((true, false), ((await ComandosSqlTests.EquipoAsync(cs, tv)).Estado, (await ComandosSqlTests.EquipoAsync(cs, tv)).Bloqueado));
    }

    [Fact]
    public async Task Sin_apagado_automatico_solo_hay_alerta()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await EquipoConApagadoAsync(cs, apagado: false);

        var r = await SuperarAsync(cs, tv, T0);

        Assert.NotNull(r.AlertaId);
        Assert.Null(r.ComandoId);
        Assert.Empty(await ComandosAsync(cs, tv));
    }

    [Fact]
    public async Task Demostracion_usa_la_copia_y_marca_el_instante_virtual()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await AlertasSqlTests.CrearEquipoAsync(cs, 100m);
        var sesion = Guid.NewGuid();
        await using (var c = new SqlConnection(cs))
            await c.ExecuteAsync("""
                INSERT INTO simulation.SesionSimulacion (SesionSimulacionId, HogarId, Velocidad, InicioVirtualUtc, InicioRealUtc, Estado, Revision)
                VALUES (@sesion, 1, 60, '2026-01-01T00:00:00', SYSUTCDATETIME(), N'activa', 1);
                INSERT INTO simulation.DispositivoSimulacion (SesionSimulacionId, DispositivoId, PerfilJson, LimiteKWh, HorariosJson, Protegido,
                    ControlRemotoHabilitado, ApagadoAutomatico, BloqueadoPorLimite, Escenario, Revision)
                VALUES (@sesion, @tv, N'{}', 0.01, N'[]', 0, 1, 1, 0, N'normal', 1);
                """, new { sesion, tv });

        await AlertasSqlTests.RegistrarAsync(cs, tv, T0, sesion: sesion);
        var r = await AlertasSqlTests.RegistrarAsync(cs, tv, T0.AddSeconds(5), sesion: sesion);

        var cmd = Assert.Single(await ComandosAsync(cs, tv));
        Assert.Equal(r.ComandoId, cmd.ComandoId);
        Assert.Equal(T0.AddSeconds(5), cmd.InstanteVirtualUtc);
        Assert.Equal(1, await CuentaAsync(cs,
            "SELECT COUNT(*) FROM automation.DisparoLimite WHERE DispositivoId = @tv AND SesionSimulacionId = @sesion", new { tv, sesion }));
    }
}
