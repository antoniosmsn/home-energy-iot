using HomeEnergy.Api.Configuration;
using HomeEnergy.Api.Hubs;
using HomeEnergy.Api.Infrastructure;
using HomeEnergy.Api.Security;
using HomeEnergy.DataAccess;
using HomeEnergy.DataAccess.Migrations;
using HomeEnergy.Integrations.Mqtt;
using HomeEnergy.Modules.Admin.BusinessLogic;
using HomeEnergy.Modules.Admin.Repositories;
using HomeEnergy.Modules.Audit.Repositories;
using HomeEnergy.Modules.Devices.BusinessLogic;
using HomeEnergy.Modules.Devices.Repositories;
using HomeEnergy.Modules.Households.Repositories;
using HomeEnergy.Modules.Identity.BusinessLogic;
using HomeEnergy.Modules.Identity.Models;
using HomeEnergy.Modules.Identity.Repositories;
using HomeEnergy.Modules.Identity.Security;
using HomeEnergy.Modules.Identity.Stores;
using HomeEnergy.Modules.Telemetry.BusinessLogic;
using HomeEnergy.Modules.Telemetry.Repositories;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.ModelBinding.Metadata;
using Microsoft.AspNetCore.SignalR;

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
builder.Services.AddScoped<IEstadoSensorRepository, EstadoSensorRepository>();
builder.Services.AddScoped<MonitorSensores>();
builder.Services.AddScoped<ITelemetryService, TelemetryService>();
builder.Services.AddSingleton<IConsumoNotifier, SignalRConsumoNotifier>();
builder.Services.AddScoped<IBitacoraRepository, BitacoraRepository>();
builder.Services.AddScoped<IHogarRepository, HogarRepository>();
builder.Services.AddScoped<IDispositivoRepository, DispositivoRepository>();
builder.Services.AddScoped<ITipoDispositivoRepository, TipoDispositivoRepository>();
builder.Services.AddScoped<DevicesService>();
builder.Services.AddScoped<HomeEnergy.Modules.Alerts.Repositories.IAlertaRepository, HomeEnergy.Modules.Alerts.Repositories.AlertaRepository>();
builder.Services.AddScoped<HomeEnergy.Modules.Automation.Repositories.IComandoRepository, HomeEnergy.Modules.Automation.Repositories.ComandoRepository>();
builder.Services.AddScoped<HomeEnergy.Modules.Automation.BusinessLogic.ComandosService>();
builder.Services.AddScoped<HomeEnergy.Modules.Automation.BusinessLogic.IPublicadorComandos>(
    sp => sp.GetRequiredService<HomeEnergy.Modules.Automation.BusinessLogic.ComandosService>());
builder.Services.AddHostedService<HomeEnergy.Api.Workers.PublicadorComandosWorker>();
builder.Services.AddScoped<HomeEnergy.Modules.Automation.Repositories.IHorarioRepository, HomeEnergy.Modules.Automation.Repositories.HorarioRepository>();
builder.Services.AddScoped<HomeEnergy.Modules.Automation.BusinessLogic.HorariosService>();
builder.Services.AddHostedService<HomeEnergy.Api.Workers.HorariosWorker>();
builder.Services.AddScoped<IAdminRepository, AdminRepository>();
builder.Services.AddScoped<AdminService>();

// Tiempo real autenticado: registro conexión → sesión, filtro y barrido de sesiones (RNF-06).
builder.Services.AddSingleton<ConexionesHub>();
builder.Services.AddSingleton<IConexionesTiempoReal>(sp => sp.GetRequiredService<ConexionesHub>());
builder.Services.AddHostedService<BarridoSesionesHub>();
builder.Services.AddHostedService<HomeEnergy.Api.Workers.MonitorSensoresWorker>();
builder.Services.AddScoped<IOperacionSensorRepository, OperacionSensorRepository>();
builder.Services.AddScoped<HomeEnergy.Modules.Energy.Repositories.IConsumoRepository, HomeEnergy.Modules.Energy.Repositories.ConsumoRepository>();
builder.Services.AddScoped<HomeEnergy.Modules.Energy.BusinessLogic.EnergyService>();
builder.Services.AddScoped<HomeEnergy.Modules.Billing.Repositories.ITarifaRepository, HomeEnergy.Modules.Billing.Repositories.TarifaRepository>();
builder.Services.AddScoped<HomeEnergy.Modules.Energy.Repositories.IRecomendacionRepository, HomeEnergy.Modules.Energy.Repositories.RecomendacionRepository>();
builder.Services.AddScoped<HomeEnergy.Modules.Energy.BusinessLogic.RecomendacionesService>();
builder.Services.AddScoped<InventarioSensores>();
builder.Services.AddSingleton<EstadoSimulador>();
builder.Services.AddHostedService<HomeEnergy.Api.Workers.PublicadorOperacionesWorker>();
builder.Services.AddScoped<HomeEnergy.Modules.Simulation.Repositories.ISimulacionRepository, HomeEnergy.Modules.Simulation.Repositories.SimulacionRepository>();
builder.Services.AddSingleton<HomeEnergy.Modules.Simulation.BusinessLogic.AvisosSimulacion>();
builder.Services.AddSingleton<HomeEnergy.Modules.Simulation.BusinessLogic.INotificadorSimulacion>(sp => (SignalRConsumoNotifier)sp.GetRequiredService<IConsumoNotifier>());
builder.Services.AddScoped<HomeEnergy.Modules.Simulation.BusinessLogic.SimulacionesService>();
builder.Services.AddScoped<HomeEnergy.Modules.Simulation.BusinessLogic.CoordinadorSimulaciones>();
builder.Services.AddHostedService<HomeEnergy.Api.Workers.CoordinadorSimulacionesWorker>();

// Identidad: ASP.NET Core Identity con almacenes Dapper y verificador Argon2id (RNF-06); sesiones JWT revocables.
builder.Services.AddScoped<IIdentityRepository, IdentityRepository>();
builder.Services.AddSingleton<IPasswordHasher<UsuarioIdentity>, Argon2idPasswordHasher>();
builder.Services.AddIdentityCore<UsuarioIdentity>(o =>
    {
        o.User.RequireUniqueEmail = true;
        o.User.AllowedUserNameCharacters = "";
        o.Password.RequiredLength = PoliticaContrasena.Minimo;
        o.Password.RequireDigit = false;
        o.Password.RequireLowercase = false;
        o.Password.RequireUppercase = false;
        o.Password.RequireNonAlphanumeric = false;
        o.Password.RequiredUniqueChars = 1;
    })
    .AddRoles<RolIdentity>()
    .AddUserStore<DapperUserStore>()
    .AddRoleStore<DapperRoleStore>();
builder.Services.Configure<CuentaOptions>(builder.Configuration.GetSection(CuentaOptions.Section));
builder.Services.AddScoped<AccountService>();
RechazarSecretosDeEjemplo(builder.Configuration, builder.Environment);
var buzon = CarpetaBuzon(builder.Configuration, builder.Environment);
builder.Services.AddSingleton<IEmailSender>(sp => new FileMailboxEmailSender(buzon, sp.GetRequiredService<TimeProvider>()));
builder.Services.AddAutenticacionJwt(builder.Configuration);

// MQTT
builder.Services.Configure<MqttOptions>(builder.Configuration.GetSection(MqttOptions.Section));
builder.Services.AddSingleton<MqttBus>();
builder.Services.AddSingleton<IMqttConnectionState>(sp => sp.GetRequiredService<MqttBus>());
builder.Services.AddSingleton<ICanalSimulador>(sp => sp.GetRequiredService<MqttBus>());
builder.Services.AddHostedService(sp => sp.GetRequiredService<MqttBus>());

builder.Services.AddControllers(o => o.ModelMetadataDetailsProviders.Add(new SystemTextJsonValidationMetadataProvider()));
builder.Services.AddProblemDetails();
builder.Services.AddSignalR(o => o.AddFilter<SesionHubFilter>());
builder.Services.AddOpenApi();
builder.Services.AddCors(o => o.AddPolicy(CorsDesarrollo, p => p
    .WithOrigins(builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? [])
    .AllowAnyHeader()
    .AllowAnyMethod()
    .AllowCredentials()));

var app = builder.Build();

await MigrarAsync(app, connectionString);
await InicializarCuentasAsync(app);

app.UseExceptionHandler();
app.UseStatusCodePages();
if (app.Environment.IsDevelopment())
{
    app.UseCors(CorsDesarrollo);
    app.MapOpenApi().AllowAnonymous();
}
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapHub<EnergyHub>(EnergyHub.Path, o => o.CloseOnAuthenticationExpiration = true);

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

// Administrador por configuración (RF-34) y, solo en desarrollo, contraseña de la cuenta demo de la semilla.
static async Task InicializarCuentasAsync(WebApplication app)
{
    var config = app.Configuration;
    var logger = app.Services.GetRequiredService<ILogger<AccountService>>();
    await using var scope = app.Services.CreateAsyncScope();
    var cuentas = scope.ServiceProvider.GetRequiredService<AccountService>();

    if (config["Admin:Correo"] is { Length: > 0 } correo && config["Admin:Contrasena"] is { Length: > 0 } contrasena)
        await cuentas.AsegurarAdministradorAsync(config["Admin:Nombre"] ?? "Administración", correo, contrasena, CancellationToken.None);
    else
        logger.LogWarning("Sin Admin:Correo y Admin:Contrasena (ADMIN_EMAIL, ADMIN_PASSWORD): no se crea la cuenta administradora.");

    if (app.Environment.IsDevelopment() && config.GetValue("Database:ApplyDevSeed", false) &&
        config["Seed:DemoPassword"] is { Length: > 0 } demo)
        await cuentas.EstablecerContrasenaDemoAsync("demo@local.test", demo, CancellationToken.None);
}

// Buzón de archivos del canal de recuperación (H-002): .mailbox en la raíz del repositorio durante el desarrollo.
// Fuera de Development el buzón y la URL del enlace deben configurarse explícitamente.
// La contraseña de administrador de .env.example es pública: fuera de Development no se acepta (como la clave JWT de ejemplo).
static void RechazarSecretosDeEjemplo(IConfiguration config, IHostEnvironment env)
{
    if (!env.IsDevelopment() && config["Admin:Contrasena"] == "Cambiar.Admin.2026")
        throw new InvalidOperationException("Admin:Contrasena (ADMIN_PASSWORD) conserva el valor de .env.example; configure una contraseña propia.");
}

static string CarpetaBuzon(IConfiguration config, IHostEnvironment env)
{
    if (!env.IsDevelopment() && (string.IsNullOrWhiteSpace(config["Mail:MailboxPath"]) || string.IsNullOrWhiteSpace(config["Cuenta:PwaUrl"])))
        throw new InvalidOperationException("Fuera de Development configure Mail:MailboxPath y Cuenta:PwaUrl (canal de recuperación, H-002).");
    if (config["Mail:MailboxPath"] is { Length: > 0 } ruta)
        return ruta;
    var database = LocalEnvironment.BuscarHaciaArriba(env.ContentRootPath, "database");
    return database is not null && env.IsDevelopment()
        ? Path.Combine(Path.GetDirectoryName(database)!, ".mailbox")
        : Path.Combine(env.ContentRootPath, ".mailbox");
}

/// <summary>Punto de entrada; parcial para WebApplicationFactory en las pruebas.</summary>
public partial class Program;
