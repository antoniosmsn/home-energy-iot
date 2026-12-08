using HomeEnergy.Api.Configuration;
using HomeEnergy.Api.Hubs;
using HomeEnergy.DataAccess;
using HomeEnergy.DataAccess.Migrations;
using HomeEnergy.Integrations.Mqtt;
using HomeEnergy.Modules.Audit.Repositories;
using HomeEnergy.Modules.Devices.Repositories;
using HomeEnergy.Modules.Telemetry.BusinessLogic;
using HomeEnergy.Modules.Telemetry.Repositories;

const string CorsDesarrollo = "pwa-desarrollo";

var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddLocalEnvironment(builder.Environment);

var connectionString = builder.Configuration.GetConnectionString("HomeEnergy")
    ?? throw new InvalidOperationException(
        "Falta ConnectionStrings:HomeEnergy. En desarrollo, copie .env.example a .env en la raíz del repositorio.");

// Acceso a datos y módulos (monolito modular, sección XV-B)
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<ISqlConnectionFactory>(new SqlConnectionFactory(connectionString));
builder.Services.AddSingleton<ISaludRepository, SaludRepository>();
builder.Services.AddScoped<IMedicionRepository, MedicionRepository>();
builder.Services.AddScoped<IDispositivoContextoRepository, DispositivoContextoRepository>();
builder.Services.AddScoped<ITelemetryService, TelemetryService>();
builder.Services.AddSingleton<IConsumoNotifier, SignalRConsumoNotifier>();

// MQTT
builder.Services.Configure<MqttOptions>(builder.Configuration.GetSection(MqttOptions.Section));
builder.Services.AddSingleton<MqttTelemetryListener>();
builder.Services.AddSingleton<IMqttConnectionState>(sp => sp.GetRequiredService<MqttTelemetryListener>());
builder.Services.AddHostedService(sp => sp.GetRequiredService<MqttTelemetryListener>());

builder.Services.AddControllers();
builder.Services.AddSignalR();
builder.Services.AddOpenApi();
builder.Services.AddCors(o => o.AddPolicy(CorsDesarrollo, p => p
    .WithOrigins(builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? [])
    .AllowAnyHeader()
    .AllowAnyMethod()
    .AllowCredentials()));

var app = builder.Build();

await MigrarAsync(app, connectionString);

if (app.Environment.IsDevelopment())
{
    app.UseCors(CorsDesarrollo);
    app.MapOpenApi();
}

app.MapControllers();
app.MapHub<EnergyHub>(EnergyHub.Path);

await app.RunAsync();

static async Task MigrarAsync(WebApplication app, string connectionString)
{
    var config = app.Configuration;
    var raiz = app.Environment.ContentRootPath;
    var migraciones = config["Database:MigrationsPath"]
        ?? LocalEnvironment.BuscarHaciaArriba(raiz, Path.Combine("database", "migrations"))
        ?? throw new InvalidOperationException("No se encontró la carpeta database/migrations; configure Database:MigrationsPath.");
    var logger = app.Services.GetRequiredService<ILogger<SqlMigrator>>();

    await DatabaseBootstrapper.EnsureDatabaseAsync(connectionString, CancellationToken.None);
    var migrator = new SqlMigrator(connectionString, migraciones, logger);
    await migrator.ApplyAsync(CancellationToken.None);

    // La semilla del hogar demo es solo de desarrollo (appsettings.Development.json).
    if (app.Environment.IsDevelopment() && config.GetValue("Database:ApplyDevSeed", false))
    {
        var semilla = config["Database:SeedPath"]
            ?? LocalEnvironment.BuscarHaciaArriba(raiz, Path.Combine("database", "seed-dev"))
            ?? throw new InvalidOperationException("No se encontró la carpeta database/seed-dev; configure Database:SeedPath.");
        await migrator.ApplySeedAsync(semilla, CancellationToken.None);
    }
}

/// <summary>Punto de entrada; parcial para WebApplicationFactory en las pruebas.</summary>
public partial class Program;
