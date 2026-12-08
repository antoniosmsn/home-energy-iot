using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;

namespace HomeEnergy.IntegrationTests.Api;

/// <summary>Host real de la API (Development) contra una base que todavía no existe y un broker MQTT de prueba.</summary>
public sealed class ApiFactory(string connectionString, int mqttPort) : WebApplicationFactory<Program>
{
    public string ConnectionString { get; } = connectionString;

    /// <summary>Cadena de una base con nombre único que aún no existe en el servidor de pruebas.</summary>
    public static async Task<string> NuevaBaseInexistenteAsync(SqlServerFixture sql)
    {
        var existente = await sql.CreateDatabaseAsync();
        return new SqlConnectionStringBuilder(existente) { InitialCatalog = "api_" + Guid.NewGuid().ToString("N") }.ConnectionString;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:HomeEnergy", ConnectionString);
        builder.UseSetting("Database:ApplyDevSeed", "true");
        builder.UseSetting("DotEnv:Enabled", "false");
        builder.UseSetting("Mqtt:Host", "localhost");
        builder.UseSetting("Mqtt:Port", mqttPort.ToString(System.Globalization.CultureInfo.InvariantCulture));
        builder.UseSetting("Mqtt:UseTls", "false");
        builder.UseSetting("Mqtt:ClientId", "api-test-" + Guid.NewGuid().ToString("N"));
        builder.UseSetting("Skeleton:HogarId", "1");
    }
}
