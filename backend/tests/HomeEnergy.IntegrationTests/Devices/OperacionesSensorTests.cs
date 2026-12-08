using System.Data;
using Dapper;
using Microsoft.Data.SqlClient;

namespace HomeEnergy.IntegrationTests.Devices;

/// <summary>
/// Operaciones de aprovisionamiento del sensor virtual (RF-32, RNF-15; XVI-G-3) contra SQL Server real: se encolan en la
/// misma transacción que el cambio, se reenvían cada 5 s, solo un acuse de la misma operación y revisión las confirma y
/// a los 30 s sin acuse pasan a error.
/// </summary>
public sealed class OperacionesSensorTests(SqlServerFixture sql)
{
    public sealed record Operacion(Guid OperacionId, int HogarId, int DispositivoId, long Revision, string Accion,
        decimal? PotenciaBaseW, decimal? VariacionPct, string? PeriodoUso, string? Escenario, bool? EstadoConfirmado,
        bool? BloqueadoPorLimite, bool? Protegido, int Intentos, long? SecuenciaAplicada);

    public sealed record Acuse(string Resultado, int? HogarId, int? DispositivoId, long? Revision, string? EstadoSensor, DateTime? DesdeUtc);

    public sealed record Cambio(int HogarId, int DispositivoId, long Revision, string EstadoSensor, DateTime DesdeUtc);

    private static async Task<SqlConnection> AbrirAsync(string cs)
    {
        var c = new SqlConnection(cs);
        await c.OpenAsync();
        return c;
    }

    private static async Task<int> AltaAsync(SqlConnection c, string tipo = "Televisor")
    {
        var tipoId = await c.ExecuteScalarAsync<int>("SELECT TipoId FROM devices.TipoDispositivo WHERE Nombre = @tipo", new { tipo });
        return (await c.QuerySingleAsync<(string, int?, long?)>("devices.PRC_DISPOSITIVO_INSERT",
            new { HogarId = 1, Nombre = "Tele", TipoId = tipoId, Habitacion = "Sala" }, commandType: CommandType.StoredProcedure)).Item2!.Value;
    }

    private static async Task<IReadOnlyList<Operacion>> PorEnviarAsync(SqlConnection c, DateTime ahora) =>
        [.. await c.QueryAsync<Operacion>("devices.PRC_OPERACION_SENSOR_POR_ENVIAR",
            new { AhoraUtc = ahora, ReintentoSegundos = 5 }, commandType: CommandType.StoredProcedure)];

    private static Task<Acuse> AcuseAsync(SqlConnection c, Guid operacionId, int dispositivoId, long revision, string resultado, DateTime ahora, string? error = null) =>
        c.QuerySingleAsync<Acuse>("devices.PRC_OPERACION_SENSOR_ACUSE",
            new { OperacionId = operacionId, DispositivoId = dispositivoId, Revision = revision, Resultado = resultado, Error = error, AhoraUtc = ahora },
            commandType: CommandType.StoredProcedure);

    private static async Task<IReadOnlyList<Cambio>> VencerAsync(SqlConnection c, DateTime ahora) =>
        [.. await c.QueryAsync<Cambio>("devices.PRC_OPERACION_SENSOR_VENCER",
            new { AhoraUtc = ahora, PlazoSegundos = 30 }, commandType: CommandType.StoredProcedure)];

    private static Task<(string Estado, long Revision)> DispositivoAsync(SqlConnection c, int id) =>
        c.QuerySingleAsync<(string, long)>("SELECT EstadoSensor, Revision FROM devices.Dispositivo WHERE DispositivoId = @id", new { id });

    [Fact]
    public async Task Alta_encola_un_upsert_con_la_configuracion_y_queda_pendiente()
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql, withDevSeed: true));

        var id = await AltaAsync(c);
        var op = Assert.Single(await PorEnviarAsync(c, DateTime.UtcNow));

        Assert.Equal((1, id, 1L, "upsert"), (op.HogarId, op.DispositivoId, op.Revision, op.Accion));
        Assert.Equal((47m, 10m, "19:00-23:00", "normal", false, false), (op.PotenciaBaseW, op.VariacionPct, op.PeriodoUso, op.Escenario, op.BloqueadoPorLimite, op.Protegido));
        Assert.Equal(1, op.Intentos);
        Assert.Equal(("pendiente", 1L), await DispositivoAsync(c, id));
    }

    [Fact]
    public async Task Se_reenvia_solo_cuando_pasaron_5_s_desde_el_ultimo_envio()
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql, withDevSeed: true));
        await AltaAsync(c);
        var t = DateTime.UtcNow;

        Assert.Single(await PorEnviarAsync(c, t));
        Assert.Empty(await PorEnviarAsync(c, t.AddSeconds(4)));
        Assert.Equal(2, Assert.Single(await PorEnviarAsync(c, t.AddSeconds(5))).Intentos);
    }

    [Fact]
    public async Task Un_cambio_reemplaza_la_operacion_pendiente_anterior()
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql, withDevSeed: true));
        var id = await AltaAsync(c);
        var tipoId = await c.ExecuteScalarAsync<int>("SELECT TipoId FROM devices.Dispositivo WHERE DispositivoId = @id", new { id });

        await c.ExecuteAsync("devices.PRC_DISPOSITIVO_UPDATE", new { HogarId = 1, DispositivoId = id, Revision = 1, Nombre = "Tele 2", TipoId = tipoId, Habitacion = "Sala" },
            commandType: CommandType.StoredProcedure);

        var op = Assert.Single(await PorEnviarAsync(c, DateTime.UtcNow));
        Assert.Equal(2, op.Revision);
        Assert.Equal(1, await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM devices.OperacionSensor WHERE Estado = N'reemplazada'"));
    }

    [Fact]
    public async Task Acuse_applied_de_la_misma_operacion_y_revision_confirma_y_activa_el_sensor()
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql, withDevSeed: true));
        var id = await AltaAsync(c);
        var op = Assert.Single(await PorEnviarAsync(c, DateTime.UtcNow));
        var ahora = DateTime.UtcNow.AddSeconds(1);

        var acuse = await AcuseAsync(c, op.OperacionId, id, 1, "applied", ahora);

        Assert.Equal(("CONFIRMADA", 1, id, 1L, "activo"), (acuse.Resultado, acuse.HogarId, acuse.DispositivoId, acuse.Revision, acuse.EstadoSensor));
        Assert.InRange(acuse.DesdeUtc!.Value, ahora.AddMilliseconds(-1), ahora.AddMilliseconds(1));
        Assert.Equal(("activo", 1L), await DispositivoAsync(c, id));
        Assert.Empty(await PorEnviarAsync(c, DateTime.UtcNow.AddMinutes(1)));
    }

    [Fact]
    public async Task Acuse_ignored_tambien_confirma()
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql, withDevSeed: true));
        var id = await AltaAsync(c);
        var op = Assert.Single(await PorEnviarAsync(c, DateTime.UtcNow));

        Assert.Equal("CONFIRMADA", (await AcuseAsync(c, op.OperacionId, id, 1, "ignored", DateTime.UtcNow)).Resultado);
    }

    [Fact]
    public async Task Acuse_con_otra_revision_u_otro_dispositivo_no_confirma()
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql, withDevSeed: true));
        var id = await AltaAsync(c);
        var op = Assert.Single(await PorEnviarAsync(c, DateTime.UtcNow));

        Assert.Equal("IGNORADO", (await AcuseAsync(c, op.OperacionId, id, 2, "applied", DateTime.UtcNow)).Resultado);
        Assert.Equal("IGNORADO", (await AcuseAsync(c, op.OperacionId, 1, 1, "applied", DateTime.UtcNow)).Resultado);
        Assert.Equal("IGNORADO", (await AcuseAsync(c, Guid.NewGuid(), id, 1, "applied", DateTime.UtcNow)).Resultado);
        Assert.Equal("pendiente", (await DispositivoAsync(c, id)).Estado);
    }

    [Fact]
    public async Task Acuse_de_una_operacion_reemplazada_no_activa_el_sensor()
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql, withDevSeed: true));
        var id = await AltaAsync(c);
        var vieja = Assert.Single(await PorEnviarAsync(c, DateTime.UtcNow));
        await c.ExecuteAsync("devices.PRC_PERFIL_UPDATE", new { HogarId = 1, DispositivoId = id, Revision = 1, PotenciaBaseW = 50m, VariacionPct = 10m, PeriodoUso = "19:00-23:00", Escenario = "elevado" },
            commandType: CommandType.StoredProcedure);

        Assert.Equal("IGNORADO", (await AcuseAsync(c, vieja.OperacionId, id, 1, "applied", DateTime.UtcNow)).Resultado);
        Assert.Equal("pendiente", (await DispositivoAsync(c, id)).Estado);
    }

    [Fact]
    public async Task Acuse_error_marca_error_y_deja_de_reenviar()
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql, withDevSeed: true));
        var id = await AltaAsync(c);
        var op = Assert.Single(await PorEnviarAsync(c, DateTime.UtcNow));

        var acuse = await AcuseAsync(c, op.OperacionId, id, 1, "error", DateTime.UtcNow, "perfil inválido");

        Assert.Equal(("RECHAZADA", "error"), (acuse.Resultado, acuse.EstadoSensor));
        Assert.Equal("error", (await DispositivoAsync(c, id)).Estado);
        Assert.Empty(await PorEnviarAsync(c, DateTime.UtcNow.AddMinutes(1)));
    }

    [Fact]
    public async Task Sin_acuse_30_s_marca_error_sigue_reenviando_y_un_acuse_tardio_lo_resuelve()
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql, withDevSeed: true));
        var id = await AltaAsync(c);
        var op = Assert.Single(await PorEnviarAsync(c, DateTime.UtcNow));

        Assert.Empty(await VencerAsync(c, DateTime.UtcNow.AddSeconds(20)));
        var cambio = Assert.Single(await VencerAsync(c, DateTime.UtcNow.AddSeconds(31)));
        Assert.Equal((id, "error"), (cambio.DispositivoId, cambio.EstadoSensor));
        Assert.Single(await PorEnviarAsync(c, DateTime.UtcNow.AddSeconds(40)));

        Assert.Equal("CONFIRMADA", (await AcuseAsync(c, op.OperacionId, id, 1, "applied", DateTime.UtcNow.AddSeconds(41))).Resultado);
        Assert.Equal("activo", (await DispositivoAsync(c, id)).Estado);
    }

    [Fact]
    public async Task Una_operacion_cuya_revision_ya_no_es_la_vigente_no_se_publica_con_la_configuracion_nueva()
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql, withDevSeed: true));
        var id = await AltaAsync(c);
        // Un cambio que confirma entre la marca de envío y la lectura de la configuración.
        await c.ExecuteAsync("UPDATE devices.Dispositivo SET Revision = 2 WHERE DispositivoId = @id", new { id });

        Assert.Empty(await PorEnviarAsync(c, DateTime.UtcNow));
    }

    [Fact]
    public async Task Baja_encola_un_delete_sin_configuracion()
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql, withDevSeed: true));
        var id = await AltaAsync(c);
        await c.ExecuteAsync("devices.PRC_DISPOSITIVO_DELETE", new { HogarId = 1, DispositivoId = id }, commandType: CommandType.StoredProcedure);

        var op = Assert.Single(await PorEnviarAsync(c, DateTime.UtcNow));

        Assert.Equal(("delete", 2L), (op.Accion, op.Revision));
        Assert.Null(op.PotenciaBaseW);
    }

    [Fact]
    public async Task PRC_PERFIL_UPDATE_con_revision_vieja_es_conflicto_y_con_la_vigente_encola_el_cambio()
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql, withDevSeed: true));
        var id = await AltaAsync(c);
        var p = new { HogarId = 1, DispositivoId = id, PotenciaBaseW = 60m, VariacionPct = 5m, PeriodoUso = "18:00-23:00", Escenario = "desconectado" };

        var ok = await c.QuerySingleAsync<(string Resultado, long Revision)>("devices.PRC_PERFIL_UPDATE", new { p.HogarId, p.DispositivoId, Revision = 1, p.PotenciaBaseW, p.VariacionPct, p.PeriodoUso, p.Escenario }, commandType: CommandType.StoredProcedure);
        var conflicto = await c.QuerySingleAsync<(string Resultado, long Revision)>("devices.PRC_PERFIL_UPDATE", new { p.HogarId, p.DispositivoId, Revision = 1, p.PotenciaBaseW, p.VariacionPct, p.PeriodoUso, p.Escenario }, commandType: CommandType.StoredProcedure);
        var ajeno = await c.QuerySingleAsync<(string Resultado, long? Revision)>("devices.PRC_PERFIL_UPDATE", new { HogarId = 99, p.DispositivoId, Revision = 2, p.PotenciaBaseW, p.VariacionPct, p.PeriodoUso, p.Escenario }, commandType: CommandType.StoredProcedure);

        Assert.Equal(("OK", 2L), ok);
        Assert.Equal(("CONFLICTO", 2L), conflicto);
        Assert.Equal("NO_ENCONTRADO", ajeno.Resultado);
        var op = Assert.Single(await PorEnviarAsync(c, DateTime.UtcNow));
        Assert.Equal((2L, 60m, 5m, "18:00-23:00", "desconectado"), (op.Revision, op.PotenciaBaseW, op.VariacionPct, op.PeriodoUso, op.Escenario));
    }

    [Fact]
    public async Task Inventario_lista_los_dispositivos_vigentes_con_su_revision_y_configuracion()
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql, withDevSeed: true));
        var id = await AltaAsync(c);
        var eliminado = await AltaAsync(c, "Lámpara");
        await c.ExecuteAsync("devices.PRC_DISPOSITIVO_DELETE", new { HogarId = 1, DispositivoId = eliminado }, commandType: CommandType.StoredProcedure);

        var inventario = (await c.QueryAsync<Operacion>("devices.PRC_INVENTARIO_SENSORES", commandType: CommandType.StoredProcedure)).ToList();

        Assert.Equal([1, id], inventario.Select(d => d.DispositivoId).Order());
        var refri = inventario.Single(d => d.DispositivoId == 1);
        Assert.Equal((34m, "00:00-24:00", true), (refri.PotenciaBaseW, refri.PeriodoUso, refri.Protegido));
    }

    [Fact]
    public async Task Eliminar_la_cuenta_encola_la_baja_de_sus_sensores()
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql, withDevSeed: true));
        var id = await AltaAsync(c);
        await c.ExecuteAsync("UPDATE devices.OperacionSensor SET Estado = N'confirmada'");

        await c.ExecuteAsync("[identity].PRC_CUENTA_ELIMINAR", new { UsuarioId = 1 }, commandType: CommandType.StoredProcedure);

        var ops = await PorEnviarAsync(c, DateTime.UtcNow);
        Assert.Equal([1, id], ops.Select(o => o.DispositivoId).Order());
        Assert.All(ops, o => Assert.Equal(("delete", 1), (o.Accion, o.HogarId)));
    }

    [Fact]
    public async Task Muestra_con_revision_anterior_no_activa_un_sensor_pendiente_y_con_la_vigente_si()
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql, withDevSeed: true));
        await c.ExecuteAsync("UPDATE devices.Dispositivo SET Revision = 2, EstadoSensor = N'pendiente' WHERE DispositivoId = 1");
        var t = new DateTime(2026, 12, 7, 18, 0, 0, DateTimeKind.Utc);

        async Task<bool> Registrar(long revision, int segundo) =>
            (await c.QuerySingleAsync<(string, string?, long?, bool, decimal, bool CambioAActivo, long, int?, Guid?)>("telemetry.PRC_MEDICION_REGISTRAR",
                new { MensajeId = Guid.NewGuid(), HogarId = 1, DispositivoId = 1, SesionSimulacionId = (Guid?)null, Revision = revision, PotenciaW = 10m,
                      InstanteUtc = t.AddSeconds(segundo), RecibidoUtc = t.AddSeconds(segundo) }, commandType: CommandType.StoredProcedure)).CambioAActivo;

        Assert.False(await Registrar(1, 0));
        Assert.Equal("pendiente", (await DispositivoAsync(c, 1)).Estado);
        Assert.True(await Registrar(2, 5));
        Assert.Equal("activo", (await DispositivoAsync(c, 1)).Estado);
    }
}
