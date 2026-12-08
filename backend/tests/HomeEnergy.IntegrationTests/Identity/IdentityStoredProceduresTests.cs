using System.Data;
using System.Security.Cryptography;
using Dapper;
using Microsoft.Data.SqlClient;

namespace HomeEnergy.IntegrationTests.Identity;

/// <summary>SPs de identidad contra SQL Server real (RF-01, RF-02, RF-03, RF-04, RF-29, RF-30; RNF-06, RNF-10; CP-01).</summary>
public sealed class IdentityStoredProceduresTests(SqlServerFixture sql)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record Registro(string Resultado, int? UsuarioId, int? HogarId);

    private sealed record Fallo(byte IntentosFallidos, DateTime? BloqueoHastaUtc);

    private sealed record SesionValidada(bool Valida, string? Motivo, int? UsuarioId, string? Rol, int? HogarId);

    private sealed record SesionRefrescada(Guid SesionId, int UsuarioId, string Rol, int? HogarId);

    private static async Task<SqlConnection> AbrirAsync(string cs)
    {
        var conn = new SqlConnection(cs);
        await conn.OpenAsync(Ct);
        return conn;
    }

    private static Task<T> Sp<T>(SqlConnection c, string sp, object? p = null) =>
        c.QuerySingleAsync<T>(new CommandDefinition(sp, p, commandType: CommandType.StoredProcedure, cancellationToken: Ct));

    private static async Task<Registro> RegistrarAsync(SqlConnection c, string correo, string nombre = "Ana") =>
        await Sp<Registro>(c, "identity.PRC_CUENTA_REGISTRAR",
            new { Nombre = nombre, Correo = correo, HashContrasena = "$argon2id$x", AvisoAceptadoUtc = new DateTime(2026, 12, 8, 1, 0, 0, DateTimeKind.Utc) });

    private static byte[] Hash() => RandomNumberGenerator.GetBytes(32);

    [Fact]
    public async Task CP01_registro_crea_cuenta_hogar_y_aceptacion_del_aviso_en_una_transaccion()
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql));

        var r = await RegistrarAsync(c, "ana@example.com");

        Assert.Equal("OK", r.Resultado);
        var fila = await c.QuerySingleAsync<(string Rol, bool Activo, DateTime Aviso, int HogarId)>(
            "SELECT u.Rol, u.Activo, u.AvisoAceptadoUtc, h.HogarId FROM [identity].Usuario u JOIN households.Hogar h ON h.UsuarioId = u.UsuarioId WHERE u.UsuarioId = @id",
            new { id = r.UsuarioId });
        Assert.Equal(("UsuarioHogar", true, new DateTime(2026, 12, 8, 1, 0, 0), r.HogarId!.Value), fila);
        Assert.Equal(1, await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM audit.Bitacora WHERE Evento = 'CUENTA_REGISTRADA' AND UsuarioId = @id", new { id = r.UsuarioId }));
    }

    [Fact]
    public async Task CP01_fallo_al_crear_el_hogar_no_deja_una_cuenta_sin_hogar()
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql));
        await c.ExecuteAsync("""
            CREATE TRIGGER households.TR_Hogar_FallaForzada ON households.Hogar INSTEAD OF INSERT AS
            THROW 50000, 'Fallo forzado al crear el hogar', 1;
            """);

        await Assert.ThrowsAsync<SqlException>(() => RegistrarAsync(c, "ana@example.com"));

        Assert.Equal(0, await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM [identity].Usuario"));
    }

    [Fact]
    public async Task Registro_con_correo_repetido_en_otra_capitalizacion_devuelve_CORREO_DUPLICADO()
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql));
        await RegistrarAsync(c, "ana@example.com");

        var r = await RegistrarAsync(c, " ANA@Example.com ");

        Assert.Equal(new Registro("CORREO_DUPLICADO", null, null), r);
        Assert.Equal(1, await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM [identity].Usuario"));
    }

    [Fact]
    public async Task Registro_concurrente_del_mismo_correo_crea_una_sola_cuenta()
    {
        var cs = await MigratedDatabase.CreateAsync(sql);

        var resultados = await Task.WhenAll(Enumerable.Range(0, 8).Select(async i =>
        {
            await using var c = await AbrirAsync(cs);
            return await RegistrarAsync(c, i % 2 == 0 ? "ana@example.com" : "ANA@example.com");
        }));

        Assert.Single(resultados, r => r.Resultado == "OK");
        await using var v = await AbrirAsync(cs);
        Assert.Equal(1, await v.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM [identity].Usuario"));
        Assert.Equal(1, await v.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM households.Hogar"));
    }

    [Fact]
    public async Task Usuario_por_correo_ignora_mayusculas_y_devuelve_hogar()
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql));
        var r = await RegistrarAsync(c, "ana@example.com");

        var u = await Sp<(int UsuarioId, string Correo, string Rol, bool Activo, int? HogarId)>(c,
            "identity.PRC_USUARIO_GET_BY_CORREO", new { Correo = "ANA@EXAMPLE.COM" });

        Assert.Equal((r.UsuarioId!.Value, "ana@example.com", "UsuarioHogar", true, r.HogarId), u);
    }

    [Fact]
    public async Task Quinto_fallo_consecutivo_bloquea_15_minutos_y_el_exito_reinicia_el_contador()
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql));
        var id = (await RegistrarAsync(c, "ana@example.com")).UsuarioId;

        Fallo f = default!;
        for (var i = 0; i < 4; i++)
            f = await Sp<Fallo>(c, "identity.PRC_USUARIO_REGISTRAR_FALLO", new { UsuarioId = id });
        Assert.Equal(new Fallo(4, null), f);
        await c.ExecuteAsync("identity.PRC_USUARIO_REGISTRAR_EXITO", new { UsuarioId = id }, commandType: CommandType.StoredProcedure);
        for (var i = 0; i < 5; i++)
            f = await Sp<Fallo>(c, "identity.PRC_USUARIO_REGISTRAR_FALLO", new { UsuarioId = id });

        Assert.Equal(0, f.IntentosFallidos);
        var ahora = await c.ExecuteScalarAsync<DateTime>("SELECT SYSUTCDATETIME()");
        Assert.InRange((f.BloqueoHastaUtc!.Value - ahora).TotalMinutes, 14.9, 15.01);
    }

    [Fact]
    public async Task Fallos_concurrentes_bloquean_exactamente_al_quinto()
    {
        var cs = await MigratedDatabase.CreateAsync(sql);
        int? id;
        await using (var c = await AbrirAsync(cs))
            id = (await RegistrarAsync(c, "ana@example.com")).UsuarioId;

        var fallos = await Task.WhenAll(Enumerable.Range(0, 5).Select(async _ =>
        {
            await using var c = await AbrirAsync(cs);
            return await Sp<Fallo>(c, "identity.PRC_USUARIO_REGISTRAR_FALLO", new { UsuarioId = id });
        }));

        Assert.Single(fallos, f => f.BloqueoHastaUtc is not null);
    }

    [Fact]
    public async Task Exito_durante_un_bloqueo_vigente_no_lo_levanta_e_informa_bloqueado()
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql));
        var id = (await RegistrarAsync(c, "ana@example.com")).UsuarioId;
        for (var i = 0; i < 5; i++)
            await Sp<Fallo>(c, "[identity].PRC_USUARIO_REGISTRAR_FALLO", new { UsuarioId = id });

        var bloqueado = await Sp<bool>(c, "[identity].PRC_USUARIO_REGISTRAR_EXITO", new { UsuarioId = id });

        Assert.True(bloqueado);
        Assert.NotNull(await c.ExecuteScalarAsync<DateTime?>("SELECT BloqueoHastaUtc FROM [identity].Usuario"));
    }

    [Fact]
    public async Task Fallos_durante_un_bloqueo_vigente_no_lo_prolongan()
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql));
        var id = (await RegistrarAsync(c, "ana@example.com")).UsuarioId;
        Fallo f = default!;
        for (var i = 0; i < 5; i++)
            f = await Sp<Fallo>(c, "[identity].PRC_USUARIO_REGISTRAR_FALLO", new { UsuarioId = id });
        var original = f.BloqueoHastaUtc;

        for (var i = 0; i < 6; i++)
            f = await Sp<Fallo>(c, "[identity].PRC_USUARIO_REGISTRAR_FALLO", new { UsuarioId = id });

        Assert.Equal(new Fallo(0, original), f);
    }

    [Fact]
    public async Task Sesion_valida_toca_actividad_solo_si_se_pide_e_inactividad_de_30_min_la_invalida()
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql));
        var r = await RegistrarAsync(c, "ana@example.com");
        var sesion = Guid.NewGuid();
        await c.ExecuteAsync("identity.PRC_SESION_CREAR", new { SesionId = sesion, UsuarioId = r.UsuarioId, HashRefresh = Hash() }, commandType: CommandType.StoredProcedure);
        await c.ExecuteAsync("UPDATE [identity].Sesion SET UltimaActividadUtc = DATEADD(minute, -20, SYSUTCDATETIME())");

        var sinTocar = await Sp<SesionValidada>(c, "identity.PRC_SESION_VALIDAR", new { SesionId = sesion, TocarActividad = false });
        var antes = await c.ExecuteScalarAsync<DateTime>("SELECT UltimaActividadUtc FROM [identity].Sesion");
        var tocando = await Sp<SesionValidada>(c, "identity.PRC_SESION_VALIDAR", new { SesionId = sesion, TocarActividad = true });
        var despues = await c.ExecuteScalarAsync<DateTime>("SELECT UltimaActividadUtc FROM [identity].Sesion");
        await c.ExecuteAsync("UPDATE [identity].Sesion SET UltimaActividadUtc = DATEADD(minute, -31, SYSUTCDATETIME())");
        var inactiva = await Sp<SesionValidada>(c, "identity.PRC_SESION_VALIDAR", new { SesionId = sesion, TocarActividad = true });

        Assert.Equal(new SesionValidada(true, null, r.UsuarioId, "UsuarioHogar", r.HogarId), sinTocar);
        Assert.True(tocando.Valida);
        Assert.True(despues > antes.AddMinutes(19));
        Assert.Equal(new SesionValidada(false, "INACTIVA", null, null, null), inactiva);
    }

    [Theory]
    [InlineData("REVOCADA")]
    [InlineData("CUENTA_INACTIVA")]
    [InlineData("VENCIDA")]
    public async Task Sesion_revocada_de_cuenta_inactiva_o_vencida_no_es_valida(string motivo)
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql));
        var r = await RegistrarAsync(c, "ana@example.com");
        var sesion = Guid.NewGuid();
        await c.ExecuteAsync("identity.PRC_SESION_CREAR", new { SesionId = sesion, UsuarioId = r.UsuarioId, HashRefresh = Hash() }, commandType: CommandType.StoredProcedure);
        await c.ExecuteAsync(motivo switch
        {
            "REVOCADA" => "EXEC [identity].PRC_SESION_REVOCAR @SesionId = @s",
            "CUENTA_INACTIVA" => "UPDATE [identity].Usuario SET Activo = 0",
            _ => "UPDATE [identity].Sesion SET ExpiraUtc = DATEADD(second, -1, SYSUTCDATETIME())",
        }, new { s = sesion });

        var v = await Sp<SesionValidada>(c, "identity.PRC_SESION_VALIDAR", new { SesionId = sesion, TocarActividad = true });

        Assert.Equal(new SesionValidada(false, motivo, null, null, null), v);
    }

    [Fact]
    public async Task Refresh_simultaneos_con_el_mismo_secreto_rotan_una_vez_al_mismo_nuevo_y_no_tocan_la_actividad()
    {
        var cs = await MigratedDatabase.CreateAsync(sql);
        await using var c = await AbrirAsync(cs);
        var r = await RegistrarAsync(c, "ana@example.com");
        var sesion = Guid.NewGuid();
        var actual = Hash();
        var nuevo = Hash();
        await c.ExecuteAsync("identity.PRC_SESION_CREAR", new { SesionId = sesion, UsuarioId = r.UsuarioId, HashRefresh = actual }, commandType: CommandType.StoredProcedure);
        await c.ExecuteAsync("UPDATE [identity].Sesion SET UltimaActividadUtc = DATEADD(minute, -10, SYSUTCDATETIME())");
        var antes = await c.ExecuteScalarAsync<DateTime>("SELECT UltimaActividadUtc FROM [identity].Sesion");

        // El servicio deriva el secreto nuevo del actual, así que los reintentos piden siempre el mismo nuevo.
        var intentos = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => RefrescarAsync(cs, actual, nuevo)));

        var esperado = new SesionRefrescada(sesion, r.UsuarioId!.Value, "UsuarioHogar", r.HogarId);
        Assert.All(intentos, i => Assert.Equal(esperado, i));
        Assert.Equal(nuevo, await c.ExecuteScalarAsync<byte[]>("SELECT HashRefresh FROM [identity].Sesion"));
        Assert.Equal(actual, await c.ExecuteScalarAsync<byte[]>("SELECT HashRefreshAnterior FROM [identity].Sesion"));
        Assert.Equal(antes, await c.ExecuteScalarAsync<DateTime>("SELECT UltimaActividadUtc FROM [identity].Sesion"));
    }

    [Fact]
    public async Task Refresh_con_el_secreto_anterior_solo_vale_30_s_y_para_el_mismo_nuevo()
    {
        var cs = await MigratedDatabase.CreateAsync(sql);
        await using var c = await AbrirAsync(cs);
        var r = await RegistrarAsync(c, "ana@example.com");
        var (s0, s1) = (Hash(), Hash());
        await c.ExecuteAsync("identity.PRC_SESION_CREAR", new { SesionId = Guid.NewGuid(), UsuarioId = r.UsuarioId, HashRefresh = s0 }, commandType: CommandType.StoredProcedure);
        Assert.NotNull(await RefrescarAsync(cs, s0, s1));

        Assert.Null(await RefrescarAsync(cs, s0, Hash()));
        await c.ExecuteAsync("UPDATE [identity].Sesion SET RotadaUtc = DATEADD(second, -31, RotadaUtc)");
        Assert.Null(await RefrescarAsync(cs, s0, s1));
        Assert.Equal(s1, await c.ExecuteScalarAsync<byte[]>("SELECT HashRefresh FROM [identity].Sesion"));
    }

    private async Task<SesionRefrescada?> RefrescarAsync(string cs, byte[] actual, byte[] nuevo)
    {
        await using var cc = await AbrirAsync(cs);
        return (await cc.QueryAsync<SesionRefrescada>(new CommandDefinition("identity.PRC_SESION_REFRESCAR",
            new { HashRefreshActual = actual, HashRefreshNuevo = nuevo }, commandType: CommandType.StoredProcedure, cancellationToken: Ct))).SingleOrDefault();
    }

    [Fact]
    public async Task Revocar_sesiones_del_usuario_devuelve_las_que_estaban_vigentes()
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql));
        var r = await RegistrarAsync(c, "ana@example.com");
        var s1 = Guid.NewGuid();
        var s2 = Guid.NewGuid();
        foreach (var s in new[] { s1, s2 })
            await c.ExecuteAsync("identity.PRC_SESION_CREAR", new { SesionId = s, UsuarioId = r.UsuarioId, HashRefresh = Hash() }, commandType: CommandType.StoredProcedure);
        await c.ExecuteAsync("identity.PRC_SESION_REVOCAR", new { SesionId = s1 }, commandType: CommandType.StoredProcedure);

        var revocadas = await c.QueryAsync<Guid>("identity.PRC_SESION_REVOCAR_USUARIO", new { UsuarioId = r.UsuarioId }, commandType: CommandType.StoredProcedure);

        Assert.Equal([s2], revocadas);
    }

    [Theory]
    [InlineData("OK")]
    [InlineData("VENCIDO")]
    [InlineData("USADO")]
    [InlineData("INVALIDO")]
    public async Task Token_de_recuperacion_valido_vencido_reutilizado_o_inexistente(string caso)
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql));
        var r = await RegistrarAsync(c, "ana@example.com");
        var sesion = Guid.NewGuid();
        await c.ExecuteAsync("identity.PRC_SESION_CREAR", new { SesionId = sesion, UsuarioId = r.UsuarioId, HashRefresh = Hash() }, commandType: CommandType.StoredProcedure);
        await c.ExecuteAsync("UPDATE [identity].Usuario SET IntentosFallidos = 3");
        var token = Hash();
        await c.ExecuteAsync("identity.PRC_TOKEN_RECUPERACION_CREAR", new { UsuarioId = r.UsuarioId, HashToken = token }, commandType: CommandType.StoredProcedure);
        if (caso == "VENCIDO")
            await c.ExecuteAsync("UPDATE [identity].TokenRecuperacion SET ExpiraUtc = DATEADD(second, -1, SYSUTCDATETIME())");
        if (caso == "USADO")
            await Sp<string>(c, "identity.PRC_TOKEN_RECUPERACION_CONSUMIR", new { HashToken = token, NuevoHash = "$argon2id$primero" });

        var resultado = await Sp<string>(c, "identity.PRC_TOKEN_RECUPERACION_CONSUMIR",
            new { HashToken = caso == "INVALIDO" ? Hash() : token, NuevoHash = "$argon2id$nuevo" });

        Assert.Equal(caso, resultado);
        var u = await c.QuerySingleAsync<(string Hash, byte Intentos)>("SELECT HashContrasena, IntentosFallidos FROM [identity].Usuario");
        var revocada = await c.ExecuteScalarAsync<DateTime?>("SELECT RevocadaUtc FROM [identity].Sesion");
        if (caso == "OK")
        {
            Assert.Equal(("$argon2id$nuevo", (byte)0), u);
            Assert.NotNull(revocada);
        }
        else
        {
            Assert.NotEqual("$argon2id$nuevo", u.Hash);
        }
    }

    [Fact]
    public async Task Eliminar_cuenta_borra_hogar_dispositivos_y_mediciones_y_conserva_la_bitacora_sin_usuario()
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql));
        var r = await RegistrarAsync(c, "ana@example.com");
        var otra = await RegistrarAsync(c, "otra@example.com");
        var tipo = await c.ExecuteScalarAsync<int>("SELECT TipoId FROM devices.TipoDispositivo WHERE Nombre = N'Televisor'");
        var disp = await Sp<(string Resultado, int? DispositivoId, long? Revision)>(c, "devices.PRC_DISPOSITIVO_INSERT",
            new { HogarId = r.HogarId, Nombre = "TV", TipoId = tipo, Habitacion = "Sala" });
        await Sp<(string Resultado, int? DispositivoId, long? Revision)>(c, "devices.PRC_DISPOSITIVO_INSERT",
            new { HogarId = otra.HogarId, Nombre = "TV", TipoId = tipo, Habitacion = "Sala" });
        await c.ExecuteAsync("""
            INSERT INTO telemetry.Medicion (DispositivoId, MensajeId, PotenciaW, InstanteUtc, RecibidoUtc) VALUES (@d, NEWID(), 10, SYSUTCDATETIME(), SYSUTCDATETIME());
            INSERT INTO alerts.LimiteDiario (DispositivoId, KWhDiarios) VALUES (@d, 1);
            """, new { d = disp.DispositivoId });
        await c.ExecuteAsync("identity.PRC_SESION_CREAR", new { SesionId = Guid.NewGuid(), UsuarioId = r.UsuarioId, HashRefresh = Hash() }, commandType: CommandType.StoredProcedure);
        await c.ExecuteAsync("identity.PRC_TOKEN_RECUPERACION_CREAR", new { UsuarioId = r.UsuarioId, HashToken = Hash() }, commandType: CommandType.StoredProcedure);

        await c.ExecuteAsync("UPDATE [identity].Usuario SET Rol = N'Administrador' WHERE UsuarioId = @id", new { id = otra.UsuarioId });
        using (await c.QueryMultipleAsync("[identity].PRC_USUARIO_SET_ESTADO", new { UsuarioId = r.UsuarioId, Activo = false, AdminId = otra.UsuarioId }, commandType: CommandType.StoredProcedure)) { }

        var dispositivos = await c.QueryAsync<int>("identity.PRC_CUENTA_ELIMINAR", new { UsuarioId = r.UsuarioId }, commandType: CommandType.StoredProcedure);

        Assert.Equal([disp.DispositivoId!.Value], dispositivos);
        Assert.Equal(1, await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM [identity].Usuario"));
        Assert.Equal(1, await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM households.Hogar"));
        Assert.Equal(1, await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM devices.Dispositivo"));
        Assert.Equal(0, await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM telemetry.Medicion"));
        Assert.Equal(0, await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM alerts.LimiteDiario"));
        Assert.Equal(1, await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM audit.Bitacora WHERE Evento = 'CUENTA_ELIMINADA' AND UsuarioId IS NULL"));
        Assert.Equal(0, await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM audit.Bitacora WHERE UsuarioId = @id", new { id = r.UsuarioId }));
        Assert.Equal(0, await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM audit.Bitacora WHERE Detalle LIKE CONCAT('%UsuarioId=', @id, '%')", new { id = r.UsuarioId }));
    }

    [Fact]
    public async Task Actualizar_usuario_cambia_nombre_y_hash_sin_tocar_sesiones()
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql));
        var r = await RegistrarAsync(c, "ana@example.com");
        await c.ExecuteAsync("[identity].PRC_SESION_CREAR", new { SesionId = Guid.NewGuid(), UsuarioId = r.UsuarioId, HashRefresh = Hash() }, commandType: CommandType.StoredProcedure);

        await c.ExecuteAsync("[identity].PRC_USUARIO_ACTUALIZAR", new { UsuarioId = r.UsuarioId, Nombre = "Ana María", HashContrasena = "$argon2id$rehash" }, commandType: CommandType.StoredProcedure);

        Assert.Equal(("Ana María", "$argon2id$rehash"), await c.QuerySingleAsync<(string, string)>("SELECT Nombre, HashContrasena FROM [identity].Usuario"));
        Assert.Null(await c.ExecuteScalarAsync<DateTime?>("SELECT RevocadaUtc FROM [identity].Sesion"));
    }

    [Fact]
    public async Task Crear_sesion_con_un_hash_que_ya_no_es_el_vigente_o_cuenta_inactiva_no_crea_la_sesion()
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql));
        var r = await RegistrarAsync(c, "ana@example.com");

        var vigente = await Sp<bool>(c, "[identity].PRC_SESION_CREAR_VERIFICADA", new { SesionId = Guid.NewGuid(), UsuarioId = r.UsuarioId, HashRefresh = Hash(), HashContrasena = "$argon2id$x" });
        var viejo = await Sp<bool>(c, "[identity].PRC_SESION_CREAR_VERIFICADA", new { SesionId = Guid.NewGuid(), UsuarioId = r.UsuarioId, HashRefresh = Hash(), HashContrasena = "$argon2id$viejo" });
        await c.ExecuteAsync("UPDATE [identity].Usuario SET Activo = 0");
        var inactiva = await Sp<bool>(c, "[identity].PRC_SESION_CREAR_VERIFICADA", new { SesionId = Guid.NewGuid(), UsuarioId = r.UsuarioId, HashRefresh = Hash(), HashContrasena = "$argon2id$x" });

        Assert.Equal((true, false, false), (vigente, viejo, inactiva));
        Assert.Equal(1, await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM [identity].Sesion"));
    }

    [Fact]
    public async Task Rehash_con_un_hash_anterior_que_ya_cambio_no_sobrescribe_la_contrasena_nueva()
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql));
        var r = await RegistrarAsync(c, "ana@example.com");
        await c.ExecuteAsync("UPDATE [identity].Usuario SET HashContrasena = '$argon2id$restablecida'");

        await c.ExecuteAsync("[identity].PRC_USUARIO_ACTUALIZAR", new { UsuarioId = r.UsuarioId, Nombre = "Ana", HashContrasena = "$argon2id$rehash", HashAnterior = "$argon2id$x" }, commandType: CommandType.StoredProcedure);

        Assert.Equal("$argon2id$restablecida", await c.ExecuteScalarAsync<string>("SELECT HashContrasena FROM [identity].Usuario"));
    }

    [Fact]
    public async Task Crear_administrador_sin_hogar_es_idempotente()
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql));

        var a = await Sp<int>(c, "identity.PRC_ADMIN_ASEGURAR", new { Nombre = "Admin", Correo = "admin@local.test", HashContrasena = "$argon2id$a" });
        var b = await Sp<int>(c, "identity.PRC_ADMIN_ASEGURAR", new { Nombre = "Admin", Correo = "ADMIN@local.test", HashContrasena = "$argon2id$b" });

        Assert.Equal(a, b);
        Assert.Equal(("Administrador", 0), await c.QuerySingleAsync<(string, int)>(
            "SELECT u.Rol, (SELECT COUNT(*) FROM households.Hogar) FROM [identity].Usuario u"));
    }
}
