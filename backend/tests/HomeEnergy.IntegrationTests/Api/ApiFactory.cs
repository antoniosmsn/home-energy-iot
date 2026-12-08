using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;

namespace HomeEnergy.IntegrationTests.Api;

/// <summary>Host real de la API (Development) contra una base que todavía no existe y un broker MQTT de prueba.</summary>
public sealed class ApiFactory(string connectionString, int mqttPort, IReadOnlyDictionary<string, string?>? extra = null, string environment = "Development")
    : WebApplicationFactory<Program>
{
    public const string AdminCorreo = "admin@local.test";
    public const string AdminContrasena = "Administrador.Pruebas.1";
    public const string DemoContrasena = "Demo.Pruebas.12345";
    public const string JwtKey = "clave-de-pruebas-de-al-menos-32-bytes-0123456789";

    public string ConnectionString { get; } = connectionString;

    /// <summary>Buzón de archivos de esta instancia (RF-03, H-002).</summary>
    public string Mailbox { get; } = Path.Combine(Path.GetTempPath(), "he-mailbox-" + Guid.NewGuid().ToString("N"));

    /// <summary>Cadena de una base con nombre único que aún no existe en el servidor de pruebas.</summary>
    public static async Task<string> NuevaBaseInexistenteAsync(SqlServerFixture sql)
    {
        var existente = await sql.CreateDatabaseAsync();
        return new SqlConnectionStringBuilder(existente) { InitialCatalog = "api_" + Guid.NewGuid().ToString("N") }.ConnectionString;
    }

    /// <summary>Cliente HTTPS con cookies (la cookie de refresco es Secure).</summary>
    public HttpClient CreateHttpsClient() =>
        CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = true });

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(environment);
        builder.UseSetting("ConnectionStrings:HomeEnergy", ConnectionString);
        builder.UseSetting("Database:ApplyDevSeed", "true");
        builder.UseSetting("DotEnv:Enabled", "false");
        builder.UseSetting("Mqtt:Host", "localhost");
        builder.UseSetting("Mqtt:Port", mqttPort.ToString(System.Globalization.CultureInfo.InvariantCulture));
        builder.UseSetting("Mqtt:UseTls", "false");
        builder.UseSetting("Mqtt:ClientId", "api-test-" + Guid.NewGuid().ToString("N"));
        builder.UseSetting("Skeleton:HogarId", "1");
        builder.UseSetting("Jwt:Key", JwtKey);
        builder.UseSetting("Mail:MailboxPath", Mailbox);
        builder.UseSetting("Admin:Correo", AdminCorreo);
        builder.UseSetting("Admin:Contrasena", AdminContrasena);
        builder.UseSetting("Seed:DemoPassword", DemoContrasena);
        foreach (var (clave, valor) in extra ?? new Dictionary<string, string?>())
            builder.UseSetting(clave, valor);
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        try { Directory.Delete(Mailbox, recursive: true); } catch (DirectoryNotFoundException) { } catch (IOException) { }
    }
}
