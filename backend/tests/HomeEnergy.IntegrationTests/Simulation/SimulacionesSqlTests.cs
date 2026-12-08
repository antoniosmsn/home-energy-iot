using System.Data;
using Dapper;
using Microsoft.Data.SqlClient;

namespace HomeEnergy.IntegrationTests.Simulation;

/// <summary>
/// Sesiones de demostración (RF-35, RNF-16; XVI-G-5) contra SQL Server real: copia de configuración, energía igual en
/// las cuatro velocidades (CP-19), crédito por pasos confirmados (H-020), interrupción, cierre y descarte de datos.
/// </summary>
public sealed class SimulacionesSqlTests(SqlServerFixture sql)
{
    public sealed record Sesion(Guid Id, int HogarId, string Estado, short Velocidad, decimal? VelocidadEfectiva, DateTime InicioVirtualUtc,
        DateTime? InstanteVirtualUtc, DateTime InicioRealUtc, DateTime? FinUtc, long? UltimoTickConfirmado, long Revision);

    public sealed record Progreso(string Resultado, Guid? SesionSimulacionId, int? HogarId, string? Estado, long? UltimoTickConfirmado, DateTime? InstanteVirtualUtc, decimal? VelocidadEfectiva);

    public sealed record OpSimulacion(Guid OperacionId, Guid SesionSimulacionId, int HogarId, string Accion, short Velocidad, DateTime InicioVirtualUtc,
        long Revision, long? UltimoTickConfirmado);

    private static readonly DateTime InicioVirtual = new(2026, 12, 7, 6, 0, 0, DateTimeKind.Utc);   // 00:00 local

    private static async Task<SqlConnection> AbrirAsync(string cs)
    {
        var c = new SqlConnection(cs);
        await c.OpenAsync();
        return c;
    }

    private static Task<T> SpAsync<T>(SqlConnection c, string sp, object p) =>
        c.QuerySingleAsync<T>(sp, p, commandType: CommandType.StoredProcedure);

    private static async Task<(string Resultado, Guid Id)> CrearAsync(SqlConnection c, string dispositivos = "1", short velocidad = 60, int hogarId = 1)
    {
        var id = Guid.NewGuid();
        var r = await SpAsync<string>(c, "simulation.PRC_SIMULACION_CREAR", new
        {
            SesionSimulacionId = id, HogarId = hogarId, DispositivoIds = dispositivos, Velocidad = velocidad,
            InicioVirtualUtc = InicioVirtual, AhoraUtc = DateTime.UtcNow,
        });
        return (r, id);
    }

    private static Task<Sesion> SesionAsync(SqlConnection c, Guid id) =>
        SpAsync<Sesion>(c, "simulation.PRC_SIMULACION_GET", new { HogarId = 1, SesionSimulacionId = id });

    private static Task<string> MuestraAsync(SqlConnection c, Guid sesion, int dispositivo, DateTime instante, DateTime recibido, decimal potencia = 1000m) =>
        c.QuerySingleAsync<string>("""
            DECLARE @r TABLE (Resultado varchar(20), Motivo nvarchar(200), MedicionId bigint, Integrada bit, ConsumoHoyKWh decimal(18,9), CambioAActivo bit, Revision bigint, AlertaId int, ComandoId uniqueidentifier);
            DECLARE @rev bigint = (SELECT Revision FROM simulation.DispositivoSimulacion WHERE SesionSimulacionId = @sesion AND DispositivoId = @dispositivo);
            INSERT INTO @r EXEC telemetry.PRC_MEDICION_REGISTRAR @MensajeId = @mensaje, @HogarId = 1, @DispositivoId = @dispositivo,
                @SesionSimulacionId = @sesion, @Revision = @rev, @PotenciaW = @potencia, @InstanteUtc = @instante, @RecibidoUtc = @recibido;
            SELECT Resultado FROM @r;
            """, new { mensaje = Guid.NewGuid(), sesion, dispositivo, instante, recibido, potencia });

    private static Task<Progreso> TickAsync(SqlConnection c, Guid sesion, long tick, int muestras, DateTime ahora) =>
        SpAsync<Progreso>(c, "simulation.PRC_SIMULACION_TICK_ACK", new
        {
            SesionSimulacionId = sesion, Tick = tick, InstanteVirtualUtc = InicioVirtual.AddSeconds(5 * tick), Muestras = muestras, AhoraUtc = ahora,
        });

    [Fact]
    public async Task CP19_un_kW_3600_s_virtuales_da_1_kWh_en_las_cuatro_velocidades()
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql, withDevSeed: true));
        var real0 = DateTime.UtcNow;
        var energias = new Dictionary<short, decimal>();

        foreach (short velocidad in new short[] { 1, 60, 360, 1440 })
        {
            var (r, sesion) = await CrearAsync(c, velocidad: velocidad);
            Assert.Equal("OK", r);
            for (var i = 0; i <= 720; i++)
                Assert.Equal("INSERTADA", await MuestraAsync(c, sesion, 1, InicioVirtual.AddSeconds(5 * i), real0.AddSeconds(5.0 * i / velocidad)));
            energias[velocidad] = await c.ExecuteScalarAsync<decimal>(
                "SELECT SUM(EnergiaKWh) FROM telemetry.AcumuladoDiario WHERE SesionSimulacionId = @sesion", new { sesion });
            await SpAsync<string>(c, "simulation.PRC_SIMULACION_DETENER", new { HogarId = 1, SesionSimulacionId = sesion, AhoraUtc = DateTime.UtcNow });
        }

        Assert.All(energias.Values, e => Assert.True(Math.Abs(e - 1m) <= 0.000001m, $"energía {e}"));
        Assert.Equal(0, await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM telemetry.Medicion WHERE SesionSimulacionId IS NULL AND InstanteUtc >= @InicioVirtual", new { InicioVirtual }));
    }

    [Fact]
    public async Task Crear_copia_la_configuracion_encola_start_y_no_toca_el_dispositivo_base()
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql, withDevSeed: true));
        var antes = await c.QuerySingleAsync<(long, string)>("SELECT Revision, EstadoSensor FROM devices.Dispositivo WHERE DispositivoId = 1");

        var (r, sesion) = await CrearAsync(c);

        Assert.Equal("OK", r);
        var s = await SesionAsync(c, sesion);
        Assert.Equal(("iniciando", (short)60, (long?)null), (s.Estado, s.Velocidad, s.UltimoTickConfirmado));
        var d = await c.QuerySingleAsync("simulation.PRC_SIMULACION_DISPOSITIVOS", new { SesionSimulacionId = sesion }, commandType: CommandType.StoredProcedure);
        Assert.Equal((34m, "00:00-24:00", "normal", true, "pendiente"),
            ((decimal)d.PotenciaBaseW, (string)d.PeriodoUso, (string)d.Escenario, (bool)d.Protegido, (string)d.EstadoSensor));
        Assert.Equal(antes, await c.QuerySingleAsync<(long, string)>("SELECT Revision, EstadoSensor FROM devices.Dispositivo WHERE DispositivoId = 1"));
        var op = Assert.Single(await c.QueryAsync<OpSimulacion>("simulation.PRC_OPERACION_SIMULACION_POR_ENVIAR",
            new { AhoraUtc = DateTime.UtcNow, ReintentoSegundos = 5 }, commandType: CommandType.StoredProcedure));
        Assert.Equal((sesion, "start", (short)60, InicioVirtual), (op.SesionSimulacionId, op.Accion, op.Velocidad, op.InicioVirtualUtc));
    }

    [Theory]
    [InlineData("1,1", "DISPOSITIVO_INVALIDO")]
    [InlineData("99999", "DISPOSITIVO_INVALIDO")]
    [InlineData("", "CANTIDAD_INVALIDA")]
    public async Task Crear_con_dispositivos_invalidos_se_rechaza(string dispositivos, string esperado)
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql, withDevSeed: true));

        Assert.Equal(esperado, (await CrearAsync(c, dispositivos)).Resultado);
        Assert.Equal(0, await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM simulation.SesionSimulacion"));
    }

    [Fact]
    public async Task Segunda_sesion_activa_del_mismo_hogar_se_rechaza()
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql, withDevSeed: true));
        await CrearAsync(c);

        Assert.Equal("ACTIVA_EXISTENTE", (await CrearAsync(c)).Resultado);
    }

    [Fact]
    public async Task Avance_confirma_el_paso_cuando_se_integraron_sus_muestras()
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql, withDevSeed: true));
        var (_, sesion) = await CrearAsync(c);
        var ahora = DateTime.UtcNow;

        // El tick-ack del paso 0 llega antes que su muestra: no se confirma.
        var sinMuestra = await TickAsync(c, sesion, 0, muestras: 1, ahora);
        Assert.Null(sinMuestra.UltimoTickConfirmado);

        await MuestraAsync(c, sesion, 1, InicioVirtual, ahora);
        var avance = await c.QuerySingleAsync<Progreso>("simulation.PRC_SIMULACION_AVANZAR",
            new { AhoraUtc = ahora.AddSeconds(1), PlazoSegundos = 30 }, commandType: CommandType.StoredProcedure);
        Assert.Equal((0L, InicioVirtual), (avance.UltimoTickConfirmado, avance.InstanteVirtualUtc));

        await MuestraAsync(c, sesion, 1, InicioVirtual.AddSeconds(5), ahora.AddSeconds(2));
        var uno = await TickAsync(c, sesion, 1, muestras: 1, ahora.AddSeconds(2));
        Assert.Equal(("OK", 1L, "activa"), (uno.Resultado, uno.UltimoTickConfirmado, uno.Estado));
    }

    [Fact]
    public async Task Muestra_fuera_de_orden_no_integrada_no_confirma_su_paso()
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql, withDevSeed: true));
        var (_, sesion) = await CrearAsync(c);
        var ahora = DateTime.UtcNow;
        await MuestraAsync(c, sesion, 1, InicioVirtual.AddSeconds(5), ahora);
        await MuestraAsync(c, sesion, 1, InicioVirtual, ahora);

        var r = await TickAsync(c, sesion, 0, muestras: 1, ahora);

        Assert.Equal(("OK", (long?)null), (r.Resultado, r.UltimoTickConfirmado));
    }

    [Fact]
    public async Task Tick_ack_con_instante_que_no_corresponde_al_paso_se_ignora()
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql, withDevSeed: true));
        var (_, sesion) = await CrearAsync(c);

        var r = await SpAsync<Progreso>(c, "simulation.PRC_SIMULACION_TICK_ACK", new
        {
            SesionSimulacionId = sesion, Tick = 3L, InstanteVirtualUtc = InicioVirtual, Muestras = 0, AhoraUtc = DateTime.UtcNow,
        });

        Assert.Equal("IGNORADO", r.Resultado);
    }

    [Fact]
    public async Task Sin_actividad_del_simulador_en_30_s_la_sesion_queda_interrumpida_y_encola_stop()
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql, withDevSeed: true));
        var (_, sesion) = await CrearAsync(c);
        await c.ExecuteAsync("UPDATE simulation.OperacionSimulacion SET Estado = N'confirmada'");

        var cambios = (await c.QueryAsync<Progreso>("simulation.PRC_SIMULACION_AVANZAR",
            new { AhoraUtc = DateTime.UtcNow.AddSeconds(31), PlazoSegundos = 30 }, commandType: CommandType.StoredProcedure)).ToList();

        Assert.Equal("interrumpida", Assert.Single(cambios).Estado);
        Assert.Equal("interrumpida", (await SesionAsync(c, sesion)).Estado);
        Assert.Equal("stop", Assert.Single(await c.QueryAsync<OpSimulacion>("simulation.PRC_OPERACION_SIMULACION_POR_ENVIAR",
            new { AhoraUtc = DateTime.UtcNow.AddSeconds(31), ReintentoSegundos = 5 }, commandType: CommandType.StoredProcedure)).Accion);
        Assert.Equal("RECHAZADA", await MuestraAsync(c, sesion, 1, InicioVirtual, DateTime.UtcNow));
    }

    [Fact]
    public async Task Acuse_start_activa_la_sesion_y_acuse_error_la_interrumpe()
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql, withDevSeed: true));
        var (_, sesion) = await CrearAsync(c);
        var op = await c.QuerySingleAsync<Guid>("SELECT OperacionId FROM simulation.OperacionSimulacion WHERE SesionSimulacionId = @sesion", new { sesion });

        var otra = await SpAsync<string>(c, "simulation.PRC_SIMULACION_ACUSE", new { OperacionId = Guid.NewGuid(), SesionSimulacionId = sesion, Resultado = "applied", AhoraUtc = DateTime.UtcNow });
        var ok = await SpAsync<string>(c, "simulation.PRC_SIMULACION_ACUSE", new { OperacionId = op, SesionSimulacionId = sesion, Resultado = "applied", AhoraUtc = DateTime.UtcNow });

        Assert.Equal(("IGNORADO", "CONFIRMADA"), (otra, ok));
        Assert.Equal("activa", (await SesionAsync(c, sesion)).Estado);

        await SpAsync<string>(c, "simulation.PRC_SIMULACION_DETENER", new { HogarId = 1, SesionSimulacionId = sesion, AhoraUtc = DateTime.UtcNow });
        var (_, segunda) = await CrearAsync(c);
        var op2 = await c.QuerySingleAsync<Guid>("SELECT OperacionId FROM simulation.OperacionSimulacion WHERE SesionSimulacionId = @segunda", new { segunda });
        Assert.Equal("RECHAZADA", await SpAsync<string>(c, "simulation.PRC_SIMULACION_ACUSE", new { OperacionId = op2, SesionSimulacionId = segunda, Resultado = "error", AhoraUtc = DateTime.UtcNow }));
        Assert.Equal("interrumpida", (await SesionAsync(c, segunda)).Estado);
    }

    [Fact]
    public async Task Detener_cierra_rechaza_lecturas_y_eliminar_borra_solo_los_datos_de_la_sesion()
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql, withDevSeed: true));
        var (_, sesion) = await CrearAsync(c);
        await MuestraAsync(c, sesion, 1, InicioVirtual, DateTime.UtcNow);
        await MuestraAsync(c, sesion, 1, InicioVirtual.AddSeconds(5), DateTime.UtcNow);
        var normales = await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM telemetry.Medicion WHERE SesionSimulacionId IS NULL");

        Assert.Equal("VIGENTE", await SpAsync<string>(c, "simulation.PRC_SIMULACION_ELIMINAR", new { HogarId = 1, SesionSimulacionId = sesion }));
        Assert.Equal("OK", await SpAsync<string>(c, "simulation.PRC_SIMULACION_DETENER", new { HogarId = 1, SesionSimulacionId = sesion, AhoraUtc = DateTime.UtcNow }));
        Assert.Equal("cerrada", (await SesionAsync(c, sesion)).Estado);
        Assert.Equal("RECHAZADA", await MuestraAsync(c, sesion, 1, InicioVirtual.AddSeconds(10), DateTime.UtcNow));
        Assert.Equal("NO_ENCONTRADA", await SpAsync<string>(c, "simulation.PRC_SIMULACION_ELIMINAR", new { HogarId = 2, SesionSimulacionId = sesion }));
        Assert.Equal("OK", await SpAsync<string>(c, "simulation.PRC_SIMULACION_ELIMINAR", new { HogarId = 1, SesionSimulacionId = sesion }));

        foreach (var tabla in new[] { "telemetry.Medicion", "telemetry.AcumuladoHorario", "telemetry.AcumuladoDiario", "telemetry.ReferenciaIntegracion", "simulation.DispositivoSimulacion", "simulation.SesionSimulacion" })
            Assert.Equal(0, await c.ExecuteScalarAsync<int>($"SELECT COUNT(*) FROM {tabla} WHERE SesionSimulacionId = @sesion", new { sesion }));
        Assert.Equal(normales, await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM telemetry.Medicion WHERE SesionSimulacionId IS NULL"));
    }

    [Fact]
    public async Task Baja_del_equipo_base_no_rechaza_las_muestras_de_una_demostracion_en_curso()
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql, withDevSeed: true));
        var (_, sesion) = await CrearAsync(c);
        Assert.Equal("INSERTADA", await MuestraAsync(c, sesion, 1, InicioVirtual, DateTime.UtcNow));

        await c.ExecuteAsync("devices.PRC_DISPOSITIVO_DELETE", new { HogarId = 1, DispositivoId = 1 }, commandType: CommandType.StoredProcedure);

        // Los pasos ya generados con su copia siguen integrándose: si no, el paso no se confirma y la sesión se interrumpe.
        Assert.Equal("INSERTADA", await MuestraAsync(c, sesion, 1, InicioVirtual.AddSeconds(5), DateTime.UtcNow));
    }

    [Fact]
    public async Task Eliminar_la_cuenta_con_una_demostracion_vigente_encola_su_stop()
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql, withDevSeed: true));
        var (_, sesion) = await CrearAsync(c);
        var usuario = await c.ExecuteScalarAsync<int>("SELECT UsuarioId FROM households.Hogar WHERE HogarId = 1");

        await c.ExecuteAsync("[identity].PRC_CUENTA_ELIMINAR", new { UsuarioId = usuario }, commandType: CommandType.StoredProcedure);

        // Sin el stop, Python sigue generando pasos de una sesión borrada hasta reiniciarse.
        var ops = (await c.QueryAsync<OpSimulacion>("simulation.PRC_OPERACION_SIMULACION_POR_ENVIAR",
            new { AhoraUtc = DateTime.UtcNow, ReintentoSegundos = 5 }, commandType: CommandType.StoredProcedure)).ToList();
        var stop = Assert.Single(ops, o => o.SesionSimulacionId == sesion);
        Assert.Equal("stop", stop.Accion);
    }

    [Fact]
    public async Task Eliminar_la_cuenta_conserva_el_stop_pendiente_de_una_demostracion_ya_detenida()
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql, withDevSeed: true));
        var (_, sesion) = await CrearAsync(c);
        await c.ExecuteAsync("UPDATE simulation.OperacionSimulacion SET Estado = N'confirmada' WHERE Accion = N'start'");
        Assert.Equal("OK", await SpAsync<string>(c, "simulation.PRC_SIMULACION_DETENER", new { HogarId = 1, SesionSimulacionId = sesion, AhoraUtc = DateTime.UtcNow }));
        var usuario = await c.ExecuteScalarAsync<int>("SELECT UsuarioId FROM households.Hogar WHERE HogarId = 1");

        await c.ExecuteAsync("[identity].PRC_CUENTA_ELIMINAR", new { UsuarioId = usuario }, commandType: CommandType.StoredProcedure);

        var ops = (await c.QueryAsync<OpSimulacion>("simulation.PRC_OPERACION_SIMULACION_POR_ENVIAR",
            new { AhoraUtc = DateTime.UtcNow, ReintentoSegundos = 5 }, commandType: CommandType.StoredProcedure)).ToList();
        Assert.Equal("stop", Assert.Single(ops, o => o.SesionSimulacionId == sesion).Accion);
    }
}
