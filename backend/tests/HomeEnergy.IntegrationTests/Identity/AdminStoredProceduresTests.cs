using System.Data;
using System.Security.Cryptography;
using Dapper;
using Microsoft.Data.SqlClient;

namespace HomeEnergy.IntegrationTests.Identity;

/// <summary>SPs administrativos y de bitácora (RF-34, RNF-13; CP-18 a nivel de datos).</summary>
public sealed class AdminStoredProceduresTests(SqlServerFixture sql)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record UsuarioAdmin(int UsuarioId, string Nombre, string Correo, string Rol, bool Activo);

    private sealed record EventoBitacora(long BitacoraId, DateTime InstanteUtc, string Evento, string Origen, int? UsuarioId, string? Detalle);

    private static async Task<SqlConnection> AbrirAsync(string cs)
    {
        var conn = new SqlConnection(cs);
        await conn.OpenAsync(Ct);
        return conn;
    }

    private static async Task<int> RegistrarAsync(SqlConnection c, string correo, string nombre) =>
        (await c.QuerySingleAsync<(string, int? UsuarioId, int?)>(new CommandDefinition("[identity].PRC_CUENTA_REGISTRAR",
            new { Nombre = nombre, Correo = correo, HashContrasena = "$argon2id$x", AvisoAceptadoUtc = DateTime.UtcNow },
            commandType: CommandType.StoredProcedure, cancellationToken: Ct))).UsuarioId!.Value;

    private static async Task<(int Total, List<T> Items)> PaginaAsync<T>(SqlConnection c, string sp, int page, int pageSize)
    {
        using var grid = await c.QueryMultipleAsync(new CommandDefinition(sp, new { Page = page, PageSize = pageSize },
            commandType: CommandType.StoredProcedure, cancellationToken: Ct));
        var total = await grid.ReadSingleAsync<int>();
        return (total, (await grid.ReadAsync<T>()).ToList());
    }

    [Fact]
    public async Task Lista_de_usuarios_paginada_sin_datos_de_consumo()
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql));
        await c.QueryAsync<int>("[identity].PRC_ADMIN_ASEGURAR", new { Nombre = "Admin", Correo = "admin@local.test", HashContrasena = "$a" }, commandType: CommandType.StoredProcedure);
        foreach (var i in Enumerable.Range(1, 4))
            await RegistrarAsync(c, $"u{i}@example.com", $"Usuario {i}");

        var (total, pagina2) = await PaginaAsync<UsuarioAdmin>(c, "[identity].PRC_USUARIO_LIST", page: 2, pageSize: 2);

        Assert.Equal(5, total);
        Assert.Equal(["u2@example.com", "u3@example.com"], pagina2.Select(u => u.Correo));
        Assert.All(pagina2, u => Assert.Equal(("UsuarioHogar", true), (u.Rol, u.Activo)));
    }

    [Fact]
    public async Task CP18_deshabilitar_usuario_revoca_sus_sesiones_y_queda_auditado()
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql));
        var admin = await c.QuerySingleAsync<int>("[identity].PRC_ADMIN_ASEGURAR", new { Nombre = "Admin", Correo = "admin@local.test", HashContrasena = "$a" }, commandType: CommandType.StoredProcedure);
        var ana = await RegistrarAsync(c, "ana@example.com", "Ana");
        var sesion = Guid.NewGuid();
        await c.ExecuteAsync("[identity].PRC_SESION_CREAR", new { SesionId = sesion, UsuarioId = ana, HashRefresh = RandomNumberGenerator.GetBytes(32) }, commandType: CommandType.StoredProcedure);

        string resultado;
        List<Guid> revocadas;
        using (var grid = await c.QueryMultipleAsync("[identity].PRC_USUARIO_SET_ESTADO", new { UsuarioId = ana, Activo = false, AdminId = admin }, commandType: CommandType.StoredProcedure))
        {
            resultado = await grid.ReadSingleAsync<string>();
            revocadas = (await grid.ReadAsync<Guid>()).ToList();
        }

        Assert.Equal("OK", resultado);
        Assert.Equal([sesion], revocadas);
        Assert.False(await c.ExecuteScalarAsync<bool>("SELECT Activo FROM [identity].Usuario WHERE UsuarioId = @ana", new { ana }));
        Assert.Equal(1, await c.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.Bitacora WHERE Evento = 'USUARIO_DESHABILITADO' AND UsuarioId = @admin AND Origen = 'admin' AND Detalle = CONCAT('UsuarioId=', @ana)",
            new { admin, ana }));
    }

    [Theory]
    [InlineData("ADMIN")]
    [InlineData("INEXISTENTE")]
    public async Task No_se_puede_deshabilitar_a_un_administrador_ni_a_una_cuenta_inexistente(string caso)
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql));
        var admin = await c.QuerySingleAsync<int>("[identity].PRC_ADMIN_ASEGURAR", new { Nombre = "Admin", Correo = "admin@local.test", HashContrasena = "$a" }, commandType: CommandType.StoredProcedure);

        string resultado;
        using (var grid = await c.QueryMultipleAsync("[identity].PRC_USUARIO_SET_ESTADO",
            new { UsuarioId = caso == "ADMIN" ? admin : 999, Activo = false, AdminId = admin }, commandType: CommandType.StoredProcedure))
            resultado = await grid.ReadSingleAsync<string>();

        Assert.Equal(caso == "ADMIN" ? "NO_PERMITIDO" : "NO_ENCONTRADO", resultado);
        Assert.True(await c.ExecuteScalarAsync<bool>("SELECT Activo FROM [identity].Usuario WHERE UsuarioId = @admin", new { admin }));
    }

    [Fact]
    public async Task Bitacora_registra_eventos_y_se_consulta_paginada_del_mas_reciente_al_mas_antiguo()
    {
        await using var c = await AbrirAsync(await MigratedDatabase.CreateAsync(sql));
        foreach (var evento in new[] { "LOGIN_FALLIDO", "LOGIN_EXITOSO", "SESION_CERRADA" })
            await c.ExecuteAsync("audit.PRC_BITACORA_INSERT", new { UsuarioId = (int?)null, Evento = evento, Origen = "api", Detalle = (string?)null }, commandType: CommandType.StoredProcedure);

        var (total, items) = await PaginaAsync<EventoBitacora>(c, "audit.PRC_BITACORA_LIST", page: 1, pageSize: 2);

        Assert.Equal(3, total);
        Assert.Equal(["SESION_CERRADA", "LOGIN_EXITOSO"], items.Select(i => i.Evento));
    }
}
