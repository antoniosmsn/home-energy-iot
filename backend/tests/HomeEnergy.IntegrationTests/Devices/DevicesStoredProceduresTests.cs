using System.Data;
using Dapper;
using Microsoft.Data.SqlClient;

namespace HomeEnergy.IntegrationTests.Devices;

/// <summary>SPs de dispositivos y catálogo contra SQL Server real (RF-05, RF-06, RF-33; XVI-F-3; CP-10, CP-17).</summary>
public sealed class DevicesStoredProceduresTests(SqlServerFixture sql)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record Alta(string Resultado, int? DispositivoId, long? Revision);

    private sealed record Cambio(string Resultado, long? Revision);

    private sealed class TipoFila
    {
        public string Nombre { get; init; } = "";
        public decimal PotenciaBaseW { get; init; }
        public bool Protegido { get; init; }
        public bool ProteccionFija { get; init; }
    }

    private static async Task<SqlConnection> AbrirAsync(string cs)
    {
        var conn = new SqlConnection(cs);
        await conn.OpenAsync(Ct);
        return conn;
    }

    private static Task<T> Sp<T>(SqlConnection c, string sp, object? p = null) =>
        c.QuerySingleAsync<T>(new CommandDefinition(sp, p, commandType: CommandType.StoredProcedure, cancellationToken: Ct));

    private static async Task<int> HogarAsync(SqlConnection c, string correo) =>
        (await c.QuerySingleAsync<(string, int?, int? HogarId)>(new CommandDefinition("[identity].PRC_CUENTA_REGISTRAR",
            new { Nombre = "Ana", Correo = correo, HashContrasena = "$argon2id$x", AvisoAceptadoUtc = DateTime.UtcNow },
            commandType: CommandType.StoredProcedure, cancellationToken: Ct))).HogarId!.Value;

    private static Task<int> TipoAsync(SqlConnection c, string nombre) =>
        c.ExecuteScalarAsync<int>("SELECT TipoId FROM devices.TipoDispositivo WHERE Nombre = @nombre", new { nombre });

    private static Task<Alta> AltaAsync(SqlConnection c, int hogarId, int tipoId, object? perfil = null) =>
        Sp<Alta>(c, "devices.PRC_DISPOSITIVO_INSERT", Parametros(new { HogarId = hogarId, Nombre = "TV sala", TipoId = tipoId, Habitacion = "Sala" }, perfil));

    private static DynamicParameters Parametros(object a, object? b)
    {
        var p = new DynamicParameters(a);
        if (b is not null)
            p.AddDynamicParams(b);
        return p;
    }

    [Fact]
    public async Task Catalogo_inicial_tiene_los_11_tipos_y_los_4_protegidos_de_RF25()
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql));

        var tipos = (await c.QueryAsync<TipoFila>(
            "devices.PRC_TIPO_DISPOSITIVO_LIST", new { SoloActivos = true }, commandType: CommandType.StoredProcedure)).ToList();

        Assert.Equal(11, tipos.Count);
        Assert.Equal(["Alarma/cámaras", "Equipo médico", "Módem/router", "Refrigeradora"],
            tipos.Where(t => t.Protegido && t.ProteccionFija).Select(t => t.Nombre).Order(StringComparer.Ordinal));
        Assert.Equal(1480m, tipos.Single(t => t.Nombre == "Microondas").PotenciaBaseW);
    }

    [Fact]
    public async Task Alta_copia_el_perfil_del_tipo_y_respeta_los_valores_indicados()
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql));
        var hogar = await HogarAsync(c, "ana@example.com");

        var tv = await AltaAsync(c, hogar, await TipoAsync(c, "Televisor"));
        var propio = await AltaAsync(c, hogar, await TipoAsync(c, "Personalizado"), new { PotenciaBaseW = 120m, PeriodoUso = "06:00-07:00" });

        Assert.Equal(("OK", 1L), (tv.Resultado, tv.Revision!.Value));
        var perfiles = (await c.QueryAsync<(int DispositivoId, decimal PotenciaBaseW, decimal VariacionPct, string PeriodoUso, string Escenario)>(
            "SELECT DispositivoId, PotenciaBaseW, VariacionPct, PeriodoUso, Escenario FROM devices.PerfilSimulacion ORDER BY DispositivoId")).ToList();
        Assert.Equal([(tv.DispositivoId!.Value, 47m, 10m, "19:00-23:00", "normal"), (propio.DispositivoId!.Value, 120m, 10m, "06:00-07:00", "normal")], perfiles);
    }

    [Fact]
    public async Task Alta_con_tipo_inactivo_o_inexistente_devuelve_TIPO_INVALIDO()
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql));
        var hogar = await HogarAsync(c, "ana@example.com");
        var tipo = await TipoAsync(c, "Lavadora");
        await c.ExecuteAsync("UPDATE devices.TipoDispositivo SET Activo = 0 WHERE TipoId = @tipo", new { tipo });

        Assert.Equal("TIPO_INVALIDO", (await AltaAsync(c, hogar, tipo)).Resultado);
        Assert.Equal("TIPO_INVALIDO", (await AltaAsync(c, hogar, 9999)).Resultado);
        Assert.Equal(0, await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM devices.Dispositivo"));
    }

    [Fact]
    public async Task CP10_lectura_edicion_y_baja_de_un_dispositivo_de_otro_hogar_no_lo_encuentran()
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql));
        var a = await HogarAsync(c, "a@example.com");
        var b = await HogarAsync(c, "b@example.com");
        var tipo = await TipoAsync(c, "Televisor");
        var deA = await AltaAsync(c, a, tipo);

        var lista = await c.QueryAsync<int>("devices.PRC_DISPOSITIVO_LIST", new { HogarId = b }, commandType: CommandType.StoredProcedure);
        var get = await c.QueryAsync<int>("devices.PRC_DISPOSITIVO_GET", new { HogarId = b, DispositivoId = deA.DispositivoId }, commandType: CommandType.StoredProcedure);
        var put = await Sp<Cambio>(c, "devices.PRC_DISPOSITIVO_UPDATE",
            new { HogarId = b, DispositivoId = deA.DispositivoId, Revision = 1L, Nombre = "X", TipoId = tipo, Habitacion = "X" });
        var del = await Sp<Cambio>(c, "devices.PRC_DISPOSITIVO_DELETE", new { HogarId = b, DispositivoId = deA.DispositivoId });

        Assert.Empty(lista);
        Assert.Empty(get);
        Assert.Equal(new Cambio("NO_ENCONTRADO", null), put);
        Assert.Equal(new Cambio("NO_ENCONTRADO", null), del);
        Assert.Equal(("TV sala", (DateTime?)null), await c.QuerySingleAsync<(string, DateTime?)>("SELECT Nombre, EliminadoUtc FROM devices.Dispositivo"));
    }

    [Fact]
    public async Task Edicion_con_revision_vieja_devuelve_CONFLICTO_sin_sobrescribir()
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql));
        var hogar = await HogarAsync(c, "ana@example.com");
        var tipo = await TipoAsync(c, "Televisor");
        var d = await AltaAsync(c, hogar, tipo);

        var primera = await Sp<Cambio>(c, "devices.PRC_DISPOSITIVO_UPDATE",
            new { HogarId = hogar, d.DispositivoId, Revision = 1L, Nombre = "TV cuarto", TipoId = tipo, Habitacion = "Cuarto", PotenciaBaseW = 60m });
        var vieja = await Sp<Cambio>(c, "devices.PRC_DISPOSITIVO_UPDATE",
            new { HogarId = hogar, d.DispositivoId, Revision = 1L, Nombre = "Pisada", TipoId = tipo, Habitacion = "Sala" });

        Assert.Equal(new Cambio("OK", 2), primera);
        Assert.Equal(new Cambio("CONFLICTO", 2), vieja);
        Assert.Equal(("TV cuarto", "Cuarto", 60m, "19:00-23:00"), await c.QuerySingleAsync<(string, string, decimal, string)>(
            "SELECT d.Nombre, d.Habitacion, p.PotenciaBaseW, p.PeriodoUso FROM devices.Dispositivo d JOIN devices.PerfilSimulacion p ON p.DispositivoId = d.DispositivoId"));
    }

    [Fact]
    public async Task Baja_logica_oculta_el_dispositivo_conserva_mediciones_y_el_contexto_lo_marca_inactivo()
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql));
        var hogar = await HogarAsync(c, "ana@example.com");
        var d = await AltaAsync(c, hogar, await TipoAsync(c, "Televisor"));
        await c.ExecuteAsync("INSERT INTO telemetry.Medicion (DispositivoId, MensajeId, PotenciaW, InstanteUtc, RecibidoUtc) VALUES (@id, NEWID(), 10, SYSUTCDATETIME(), SYSUTCDATETIME())",
            new { id = d.DispositivoId });

        var baja = await Sp<Cambio>(c, "devices.PRC_DISPOSITIVO_DELETE", new { HogarId = hogar, d.DispositivoId });
        var segunda = await Sp<Cambio>(c, "devices.PRC_DISPOSITIVO_DELETE", new { HogarId = hogar, d.DispositivoId });

        Assert.Equal(new Cambio("OK", 2), baja);
        Assert.Equal("NO_ENCONTRADO", segunda.Resultado);
        Assert.Empty(await c.QueryAsync<int>("devices.PRC_DISPOSITIVO_LIST", new { HogarId = hogar }, commandType: CommandType.StoredProcedure));
        Assert.Equal(1, await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM telemetry.Medicion"));
        Assert.False((await c.QuerySingleAsync<(int, int, bool Activo)>("devices.PRC_DISPOSITIVO_GET_CONTEXTO", new { d.DispositivoId }, commandType: CommandType.StoredProcedure)).Activo);
    }

    [Fact]
    public async Task CP17_editar_un_tipo_no_cambia_perfiles_existentes_y_desactivarlo_lo_oculta()
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql));
        var hogar = await HogarAsync(c, "ana@example.com");
        var nuevo = await Sp<(string Resultado, int? TipoId)>(c, "devices.PRC_TIPO_DISPOSITIVO_INSERT",
            new { Nombre = "Freidora de aire", PotenciaBaseW = 1500m, VariacionPct = 10m, PeriodosUso = "18:00-18:30", Protegido = false, Controlable = true, AdminId = (int?)null });
        var d = await AltaAsync(c, hogar, nuevo.TipoId!.Value);

        var edicion = await Sp<string>(c, "devices.PRC_TIPO_DISPOSITIVO_UPDATE",
            new { TipoId = nuevo.TipoId, Nombre = "Freidora de aire", PotenciaBaseW = 1700m, VariacionPct = 10m, PeriodosUso = "18:00-18:30", Protegido = false, Controlable = true, AdminId = (int?)null });
        var estado = await Sp<string>(c, "devices.PRC_TIPO_DISPOSITIVO_SET_ESTADO", new { TipoId = nuevo.TipoId, Activo = false, AdminId = (int?)null });

        Assert.Equal(("OK", "OK", "OK"), (nuevo.Resultado, edicion, estado));
        Assert.Equal(1500m, await c.ExecuteScalarAsync<decimal>("SELECT PotenciaBaseW FROM devices.PerfilSimulacion WHERE DispositivoId = @id", new { id = d.DispositivoId }));
        var activos = await c.QueryAsync<(int TipoId, string)>("devices.PRC_TIPO_DISPOSITIVO_LIST", new { SoloActivos = true }, commandType: CommandType.StoredProcedure);
        Assert.DoesNotContain(activos, t => t.TipoId == nuevo.TipoId);
        Assert.Equal(3, await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM audit.Bitacora WHERE Evento LIKE 'TIPO_%' AND Origen = 'admin'"));
    }

    [Fact]
    public async Task CP17_desproteger_un_tipo_con_proteccion_fija_se_rechaza_y_nombre_repetido_es_duplicado()
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql));
        var refri = await TipoAsync(c, "Refrigeradora");

        var desproteger = await Sp<string>(c, "devices.PRC_TIPO_DISPOSITIVO_UPDATE",
            new { TipoId = refri, Nombre = "Refrigeradora", PotenciaBaseW = 34m, VariacionPct = 10m, PeriodosUso = "00:00-24:00", Protegido = false, Controlable = false, AdminId = (int?)null });
        var duplicado = await Sp<(string Resultado, int? TipoId)>(c, "devices.PRC_TIPO_DISPOSITIVO_INSERT",
            new { Nombre = "televisor", PotenciaBaseW = 1m, VariacionPct = 10m, PeriodosUso = "", Protegido = false, Controlable = true, AdminId = (int?)null });

        Assert.Equal("PROTECCION_FIJA", desproteger);
        Assert.Equal("NOMBRE_DUPLICADO", duplicado.Resultado);
        Assert.True(await c.ExecuteScalarAsync<bool>("SELECT Protegido FROM devices.TipoDispositivo WHERE TipoId = @refri", new { refri }));
    }

    [Fact]
    public async Task Semilla_demo_conserva_el_dispositivo_1_con_tipo_y_perfil()
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql, withDevSeed: true));

        var d = await c.QuerySingleAsync<(int DispositivoId, string Tipo, decimal PotenciaBaseW)>(
            "SELECT DispositivoId, Tipo, PotenciaBaseW FROM devices.VW_DISPOSITIVO_DETALLE");

        Assert.Equal((1, "Refrigeradora", 34m), d);
    }
}
