using System.Data;
using Dapper;
using HomeEnergy.IntegrationTests.Alerts;
using Microsoft.Data.SqlClient;

namespace HomeEnergy.IntegrationTests.Automation;

/// <summary>
/// Comandos de encendido y apagado (RF-24, RF-31, RNF-08; XVI-F-5, XVI-G-4) en SQL Server real: un único pendiente por
/// dispositivo y contexto, idempotencia por requestId, vencimiento a los 10 s y acuses (CP-08).
/// </summary>
public sealed class ComandosSqlTests(SqlServerFixture sql)
{
    private static readonly DateTime T0 = new(2026, 12, 7, 18, 0, 0, DateTimeKind.Utc);

    public sealed record Solicitud(string Resultado, Guid? ComandoId, int? DispositivoId, string? Accion, string? Origen, string? Estado, long? Secuencia,
        DateTime? CreadoUtc);

    public sealed record Acuse(string Resultado, Guid? ComandoId, int? HogarId, int? DispositivoId, Guid? SesionSimulacionId, string? Accion, string? Origen,
        string? Estado, bool? EstadoConfirmado, bool? BloqueadoPorLimite);

    public sealed record Vencido(Guid ComandoId, int HogarId, int DispositivoId, Guid? SesionSimulacionId, string Accion, string Origen, string Estado,
        bool? EstadoConfirmado, bool BloqueadoPorLimite);

    public sealed record PorEnviar(Guid ComandoId, int HogarId, int DispositivoId, Guid? SesionSimulacionId, long Revision, long Secuencia, string Accion,
        string Origen, DateTime ExpiraUtc, bool Desbloqueo);

    internal static async Task<int> EquipoControlableAsync(string cs, bool control = true)
    {
        var id = await AlertasSqlTests.CrearEquipoAsync(cs, null);
        await using var c = new SqlConnection(cs);
        await c.ExecuteAsync("UPDATE devices.Dispositivo SET ControlRemotoHabilitado = @control WHERE DispositivoId = @id", new { id, control });
        return id;
    }

    internal static async Task<Solicitud> SolicitarAsync(string cs, int dispositivoId, string accion, DateTime ahora, bool desbloqueo = false,
        Guid? requestId = null, Guid? sesion = null, int hogarId = 1, string origen = "manual")
    {
        await using var c = new SqlConnection(cs);
        return await c.QuerySingleAsync<Solicitud>("automation.PRC_COMANDO_SOLICITAR", new
        {
            ComandoId = Guid.NewGuid(), HogarId = hogarId, DispositivoId = dispositivoId, SesionSimulacionId = sesion, Accion = accion, Origen = origen,
            Desbloqueo = desbloqueo, RequestId = requestId, AhoraUtc = ahora,
        }, commandType: CommandType.StoredProcedure);
    }

    internal static async Task<Acuse> AcusarAsync(string cs, Guid comandoId, int dispositivoId, long secuencia, string resultado, bool? estado,
        DateTime ahora, string? error = null, int hogarId = 1, Guid? sesion = null)
    {
        await using var c = new SqlConnection(cs);
        return await c.QuerySingleAsync<Acuse>("automation.PRC_COMANDO_ACUSE", new
        {
            ComandoId = comandoId, HogarId = hogarId, DispositivoId = dispositivoId, SesionSimulacionId = sesion, Secuencia = secuencia,
            Resultado = resultado, EstadoConfirmado = estado, Error = error, AhoraUtc = ahora,
        }, commandType: CommandType.StoredProcedure);
    }

    private static async Task<IReadOnlyList<Vencido>> VencerAsync(string cs, DateTime ahora)
    {
        await using var c = new SqlConnection(cs);
        return [.. await c.QueryAsync<Vencido>("automation.PRC_COMANDO_VENCER", new { AhoraUtc = ahora }, commandType: CommandType.StoredProcedure)];
    }

    private static async Task<IReadOnlyList<PorEnviar>> PorEnviarAsync(string cs, DateTime ahora)
    {
        await using var c = new SqlConnection(cs);
        return [.. await c.QueryAsync<PorEnviar>("automation.PRC_COMANDO_POR_ENVIAR", new { AhoraUtc = ahora, ReintentoSegundos = 2 },
            commandType: CommandType.StoredProcedure)];
    }

    internal static async Task<(bool? Estado, bool Bloqueado, long Aplicada)> EquipoAsync(string cs, int id)
    {
        await using var c = new SqlConnection(cs);
        return await c.QuerySingleAsync<(bool?, bool, long)>(
            "SELECT EstadoConfirmado, BloqueadoPorLimite, SecuenciaAplicada FROM devices.Dispositivo WHERE DispositivoId = @id", new { id });
    }

    private static async Task<int> BitacoraAsync(string cs, string evento)
    {
        await using var c = new SqlConnection(cs);
        return await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM audit.Bitacora WHERE Evento = @evento", new { evento });
    }

    [Fact]
    public async Task Comando_manual_queda_pendiente_y_se_confirma_con_acuse_applied()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await EquipoControlableAsync(cs);

        var s = await SolicitarAsync(cs, tv, "apagar", T0);

        Assert.Equal(("CREADO", "pendiente", "manual", 1L), (s.Resultado, s.Estado, s.Origen, s.Secuencia!.Value));
        Assert.Equal((null, false, 0L), await EquipoAsync(cs, tv)); // el estado no cambia hasta el acuse (RNF-08)

        var a = await AcusarAsync(cs, s.ComandoId!.Value, tv, 1, "applied", false, T0.AddSeconds(1));

        Assert.Equal(("CONFIRMADO", "confirmado", (bool?)false), (a.Resultado, a.Estado, a.EstadoConfirmado));
        Assert.Equal((false, false, 1L), await EquipoAsync(cs, tv));
        Assert.Equal(1, await BitacoraAsync(cs, "COMANDO_SOLICITADO"));
    }

    [Fact]
    public async Task CP08_sin_acuse_pasa_a_sin_respuesta_a_los_10_s_y_el_equipo_conserva_su_estado()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await EquipoControlableAsync(cs);
        var s = await SolicitarAsync(cs, tv, "apagar", T0);

        Assert.Empty(await VencerAsync(cs, T0.AddSeconds(9.9)));
        var v = Assert.Single(await VencerAsync(cs, T0.AddSeconds(10)));

        Assert.Equal((s.ComandoId!.Value, "sin_respuesta", tv), (v.ComandoId, v.Estado, v.DispositivoId));
        Assert.Equal((null, false, 0L), await EquipoAsync(cs, tv));
        Assert.Equal(1, await BitacoraAsync(cs, "COMANDO_SIN_RESPUESTA"));
        Assert.Empty(await VencerAsync(cs, T0.AddSeconds(20)));
    }

    [Fact]
    public async Task CP08_acuse_de_error_rechaza_y_conserva_el_estado()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await EquipoControlableAsync(cs);
        var s = await SolicitarAsync(cs, tv, "apagar", T0);

        var a = await AcusarAsync(cs, s.ComandoId!.Value, tv, 1, "error", null, T0.AddSeconds(1), error: "fallo simulado");

        Assert.Equal(("RECHAZADO", "rechazado"), (a.Resultado, a.Estado));
        Assert.Equal((null, false, 0L), await EquipoAsync(cs, tv));
        Assert.Equal(1, await BitacoraAsync(cs, "COMANDO_RECHAZADO"));
        // Un rechazado ya no está pendiente: admite otro comando.
        Assert.Equal("CREADO", (await SolicitarAsync(cs, tv, "apagar", T0.AddSeconds(2))).Resultado);
    }

    [Fact]
    public async Task Segundo_comando_con_uno_pendiente_se_rechaza()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await EquipoControlableAsync(cs);
        await SolicitarAsync(cs, tv, "apagar", T0);

        Assert.Equal("PENDIENTE", (await SolicitarAsync(cs, tv, "encender", T0.AddSeconds(1))).Resultado);
    }

    [Fact]
    public async Task Mismo_requestId_devuelve_el_comando_original_y_con_otra_accion_es_conflicto()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await EquipoControlableAsync(cs);
        var requestId = Guid.NewGuid();
        var original = await SolicitarAsync(cs, tv, "apagar", T0, requestId: requestId);

        var repetida = await SolicitarAsync(cs, tv, "apagar", T0.AddSeconds(1), requestId: requestId);
        var distinta = await SolicitarAsync(cs, tv, "encender", T0.AddSeconds(1), requestId: requestId);

        Assert.Equal(("EXISTENTE", original.ComandoId), (repetida.Resultado, repetida.ComandoId));
        Assert.Equal("CONFLICTO_SOLICITUD", distinta.Resultado);
        await using var c = new SqlConnection(cs);
        Assert.Equal(1, await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM automation.Comando"));
    }

    [Fact]
    public async Task Mismo_requestId_sobre_un_equipo_ajeno_o_eliminado_es_no_encontrado_y_no_conflicto()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await EquipoControlableAsync(cs);
        var otro = await EquipoControlableAsync(cs);
        var requestId = Guid.NewGuid();
        await SolicitarAsync(cs, tv, "apagar", T0, requestId: requestId);
        await using var c = new SqlConnection(cs);
        await c.ExecuteAsync("UPDATE devices.Dispositivo SET EliminadoUtc = @T0 WHERE DispositivoId = @otro", new { T0, otro });

        Assert.Equal("NO_ENCONTRADO", (await SolicitarAsync(cs, 999_999, "apagar", T0.AddSeconds(1), requestId: requestId)).Resultado);
        Assert.Equal("NO_ENCONTRADO", (await SolicitarAsync(cs, otro, "apagar", T0.AddSeconds(1), requestId: requestId)).Resultado);
        Assert.Equal("EXISTENTE", (await SolicitarAsync(cs, tv, "apagar", T0.AddSeconds(1), requestId: requestId)).Resultado);
    }

    [Fact]
    public async Task Acuse_tardio_confirma_y_registra_en_bitacora()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await EquipoControlableAsync(cs);
        var s = await SolicitarAsync(cs, tv, "apagar", T0);
        await VencerAsync(cs, T0.AddSeconds(10));

        var a = await AcusarAsync(cs, s.ComandoId!.Value, tv, 1, "applied", false, T0.AddSeconds(12));

        Assert.Equal(("TARDIO", "confirmado"), (a.Resultado, a.Estado));
        Assert.Equal((false, false, 1L), await EquipoAsync(cs, tv)); // el simulador es la fuente del estado real
        Assert.Equal(1, await BitacoraAsync(cs, "COMANDO_ACUSE_TARDIO"));
    }

    [Fact]
    public async Task Acuse_despues_del_plazo_es_tardio_aunque_el_trabajador_no_haya_vencido_el_comando()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await EquipoControlableAsync(cs);
        var s = await SolicitarAsync(cs, tv, "apagar", T0);

        var a = await AcusarAsync(cs, s.ComandoId!.Value, tv, 1, "applied", false, T0.AddSeconds(11));

        Assert.Equal(("TARDIO", "confirmado"), (a.Resultado, a.Estado));
        Assert.Equal(1, await BitacoraAsync(cs, "COMANDO_ACUSE_TARDIO"));
        await using var c = new SqlConnection(cs);
        Assert.True(await c.ExecuteScalarAsync<bool>("SELECT AcuseTardio FROM automation.Comando WHERE ComandoId = @id", new { id = s.ComandoId }));
    }

    [Fact]
    public async Task Pendiente_vencido_no_impide_un_comando_nuevo_aunque_el_trabajador_no_haya_corrido()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await EquipoControlableAsync(cs);
        var viejo = await SolicitarAsync(cs, tv, "apagar", T0);

        var nuevo = await SolicitarAsync(cs, tv, "apagar", T0.AddSeconds(10));

        Assert.Equal("CREADO", nuevo.Resultado);
        await using var c = new SqlConnection(cs);
        Assert.Equal("sin_respuesta", await c.ExecuteScalarAsync<string>("SELECT Estado FROM automation.Comando WHERE ComandoId = @id", new { id = viejo.ComandoId }));
        Assert.Equal(1, await BitacoraAsync(cs, "COMANDO_SIN_RESPUESTA"));
    }

    [Fact]
    public async Task Error_tardio_reentregado_se_registra_una_sola_vez()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await EquipoControlableAsync(cs);
        var s = await SolicitarAsync(cs, tv, "apagar", T0);
        await VencerAsync(cs, T0.AddSeconds(10));

        var primero = await AcusarAsync(cs, s.ComandoId!.Value, tv, 1, "error", null, T0.AddSeconds(11), error: "vencido");
        var reentrega = await AcusarAsync(cs, s.ComandoId!.Value, tv, 1, "error", null, T0.AddSeconds(12), error: "vencido");

        Assert.Equal(("TARDIO", "sin_respuesta"), (primero.Resultado, primero.Estado));
        Assert.Equal("IGNORADO", reentrega.Resultado);
        Assert.Equal(1, await BitacoraAsync(cs, "COMANDO_ACUSE_TARDIO"));
    }

    [Fact]
    public async Task Acuse_de_secuencia_vieja_no_retrocede_el_estado()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await EquipoControlableAsync(cs);
        var viejo = await SolicitarAsync(cs, tv, "encender", T0);
        await VencerAsync(cs, T0.AddSeconds(10));
        var nuevo = await SolicitarAsync(cs, tv, "apagar", T0.AddSeconds(11));
        await AcusarAsync(cs, nuevo.ComandoId!.Value, tv, 2, "applied", false, T0.AddSeconds(12));

        var tardio = await AcusarAsync(cs, viejo.ComandoId!.Value, tv, 1, "applied", true, T0.AddSeconds(13));

        Assert.Equal("TARDIO", tardio.Resultado);
        Assert.Equal((false, false, 2L), await EquipoAsync(cs, tv));
    }

    [Fact]
    public async Task Acuse_duplicado_o_ajeno_se_ignora()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await EquipoControlableAsync(cs);
        var s = await SolicitarAsync(cs, tv, "apagar", T0);
        await AcusarAsync(cs, s.ComandoId!.Value, tv, 1, "applied", false, T0.AddSeconds(1));

        Assert.Equal("IGNORADO", (await AcusarAsync(cs, s.ComandoId!.Value, tv, 1, "applied", false, T0.AddSeconds(2))).Resultado);
        Assert.Equal("IGNORADO", (await AcusarAsync(cs, s.ComandoId!.Value, tv, 1, "applied", true, T0.AddSeconds(2), hogarId: 2)).Resultado);
        Assert.Equal("IGNORADO", (await AcusarAsync(cs, s.ComandoId!.Value, tv, 7, "applied", true, T0.AddSeconds(2))).Resultado);
        Assert.Equal("IGNORADO", (await AcusarAsync(cs, Guid.NewGuid(), tv, 1, "applied", true, T0.AddSeconds(2))).Resultado);
        Assert.Equal((false, false, 1L), await EquipoAsync(cs, tv));
    }

    [Fact]
    public async Task Control_deshabilitado_o_tipo_no_controlable_rechaza_el_comando()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await EquipoControlableAsync(cs, control: false);

        Assert.Equal("NO_CONTROLABLE", (await SolicitarAsync(cs, tv, "apagar", T0)).Resultado);
        Assert.Equal("NO_CONTROLABLE", (await SolicitarAsync(cs, 1, "apagar", T0)).Resultado); // refrigeradora de la semilla
        Assert.Equal("NO_ENCONTRADO", (await SolicitarAsync(cs, tv, "apagar", T0, hogarId: 99)).Resultado);
    }

    [Fact]
    public async Task Encender_bloqueado_requiere_confirmacion_y_el_acuse_lo_desbloquea()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await EquipoControlableAsync(cs);
        await using (var c = new SqlConnection(cs))
            await c.ExecuteAsync("UPDATE devices.Dispositivo SET BloqueadoPorLimite = 1, EstadoConfirmado = 0 WHERE DispositivoId = @tv", new { tv });

        Assert.Equal("REQUIERE_CONFIRMACION", (await SolicitarAsync(cs, tv, "encender", T0)).Resultado);
        Assert.Equal("BLOQUEADO", (await SolicitarAsync(cs, tv, "encender", T0, origen: "horario")).Resultado);
        var s = await SolicitarAsync(cs, tv, "encender", T0, desbloqueo: true);
        Assert.Equal("CREADO", s.Resultado);
        Assert.Equal((false, true, 0L), await EquipoAsync(cs, tv)); // sin acuse sigue bloqueado
        // La orden publicada dice que es un desbloqueo confirmado: el simulador rechaza cualquier otro encendido bloqueado.
        Assert.True(Assert.Single(await PorEnviarAsync(cs, T0)).Desbloqueo);

        await AcusarAsync(cs, s.ComandoId!.Value, tv, 1, "applied", true, T0.AddSeconds(1));

        Assert.Equal((true, false, 1L), await EquipoAsync(cs, tv));
    }

    [Fact]
    public async Task Reenvio_publica_el_mismo_comando_cada_2_s_hasta_el_vencimiento()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await EquipoControlableAsync(cs);
        var s = await SolicitarAsync(cs, tv, "apagar", T0);

        var primero = Assert.Single(await PorEnviarAsync(cs, T0));
        Assert.Empty(await PorEnviarAsync(cs, T0.AddSeconds(1)));
        var segundo = Assert.Single(await PorEnviarAsync(cs, T0.AddSeconds(2)));
        Assert.Empty(await PorEnviarAsync(cs, T0.AddSeconds(10)));

        Assert.Equal(s.ComandoId, primero.ComandoId);
        Assert.Equal(primero, segundo);
        Assert.Equal((1L, "apagar", "manual", T0.AddSeconds(10)), (primero.Secuencia, primero.Accion, primero.Origen, primero.ExpiraUtc));
    }

    [Fact]
    public async Task Historial_filtra_por_dispositivo_y_fecha()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await EquipoControlableAsync(cs);
        var otro = await EquipoControlableAsync(cs);
        var a = await SolicitarAsync(cs, tv, "apagar", T0);
        await AcusarAsync(cs, a.ComandoId!.Value, tv, 1, "applied", false, T0.AddSeconds(1));
        await SolicitarAsync(cs, tv, "encender", T0.AddDays(1));
        await SolicitarAsync(cs, otro, "apagar", T0);
        await using var c = new SqlConnection(cs);

        using var grid = await c.QueryMultipleAsync("automation.PRC_COMANDO_LISTAR", new
        {
            HogarId = 1, DispositivoId = tv, DesdeUtc = T0.AddHours(-1), HastaUtc = T0.AddHours(1), SesionSimulacionId = (Guid?)null, Page = 1, PageSize = 20,
        }, commandType: CommandType.StoredProcedure);
        var total = await grid.ReadSingleAsync<int>();
        var items = (await grid.ReadAsync()).ToList();

        Assert.Equal(1, total);
        Assert.Equal(a.ComandoId, (Guid)items.Single().ComandoId);
        Assert.Equal("confirmado", (string)items.Single().Estado);
    }

    [Fact]
    public async Task Inventario_operacion_y_copia_de_demostracion_llevan_la_secuencia_aplicada()
    {
        var cs = await MigratedDatabase.CreateAsync(sql, withDevSeed: true);
        var tv = await EquipoControlableAsync(cs);
        var s = await SolicitarAsync(cs, tv, "apagar", T0);
        await AcusarAsync(cs, s.ComandoId!.Value, tv, s.Secuencia!.Value, "applied", false, T0.AddSeconds(1));
        await using var c = new SqlConnection(cs);

        var inventario = (await c.QueryAsync("devices.PRC_INVENTARIO_SENSORES", commandType: CommandType.StoredProcedure))
            .Single(r => (int)r.DispositivoId == tv);
        Assert.Equal((1L, false), ((long)inventario.SecuenciaAplicada, (bool)inventario.EstadoConfirmado));

        await c.ExecuteAsync("EXEC devices.PRC_OPERACION_SENSOR_ENCOLAR 1, @tv, 1, N'upsert'", new { tv });
        var op = (await c.QueryAsync("devices.PRC_OPERACION_SENSOR_POR_ENVIAR", new { AhoraUtc = T0.AddSeconds(2), ReintentoSegundos = 5 },
            commandType: CommandType.StoredProcedure)).Single(r => (int)r.DispositivoId == tv);
        Assert.Equal(1L, (long)op.SecuenciaAplicada);

        var sesion = Guid.NewGuid();
        await c.ExecuteAsync("""
            INSERT INTO simulation.SesionSimulacion (SesionSimulacionId, HogarId, Velocidad, InicioVirtualUtc, InicioRealUtc, Estado, Revision)
            VALUES (@sesion, 1, 60, '2026-01-01T00:00:00', SYSUTCDATETIME(), N'activa', 1);
            INSERT INTO simulation.DispositivoSimulacion (SesionSimulacionId, DispositivoId, PerfilJson, LimiteKWh, HorariosJson, Protegido,
                ControlRemotoHabilitado, ApagadoAutomatico, BloqueadoPorLimite, Escenario, Revision, SecuenciaAplicada)
            VALUES (@sesion, @tv, N'{}', NULL, N'[]', 0, 1, 0, 0, N'normal', 1, 3);
            """, new { sesion, tv });
        var copia = (await c.QueryAsync("simulation.PRC_SIMULACION_DISPOSITIVOS", new { SesionSimulacionId = sesion },
            commandType: CommandType.StoredProcedure)).Single();
        Assert.Equal(3L, (long)copia.SecuenciaAplicada);
    }
}
