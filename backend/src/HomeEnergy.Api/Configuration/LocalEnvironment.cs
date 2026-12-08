namespace HomeEnergy.Api.Configuration;

/// <summary>
/// Traduce las variables del archivo <c>.env</c> de la raíz del monorepo (y las del entorno) a las claves de
/// configuración del backend. Tienen la prioridad más baja: appsettings, user-secrets y argumentos las reemplazan.
/// El archivo <c>.env</c> solo se lee en Development; en contenedores llegan como variables de entorno.
/// </summary>
public static class LocalEnvironment
{
    private static readonly (string Variable, string Clave)[] Mapa =
    [
        ("MQTT_HOST", "Mqtt:Host"),
        ("MQTT_PORT", "Mqtt:Port"),
        ("MQTT_BACKEND_USER", "Mqtt:User"),
        ("MQTT_BACKEND_PASSWORD", "Mqtt:Password"),
        ("SKELETON_HOGAR_ID", "Skeleton:HogarId"),
        ("JWT_KEY", "Jwt:Key"),
        ("ADMIN_EMAIL", "Admin:Correo"),
        ("ADMIN_PASSWORD", "Admin:Contrasena"),
        ("DEMO_PASSWORD", "Seed:DemoPassword"),
    ];

    /// <summary>Claves que se llenan desde .env o el entorno; appsettings no debe definirlas.</summary>
    public static IReadOnlyList<string> ClavesMapeadas { get; } =
        [.. Mapa.Select(m => m.Clave), "Mqtt:CaFile", "ConnectionStrings:HomeEnergy"];

    public static void AddLocalEnvironment(this IConfigurationManager configuration, IHostEnvironment environment)
    {
        var variables = new Dictionary<string, string>(StringComparer.Ordinal);
        string? baseDir = null;
        if (environment.IsDevelopment() && configuration.GetValue("DotEnv:Enabled", true))
        {
            var archivo = BuscarHaciaArriba(environment.ContentRootPath, ".env");
            if (archivo is not null)
            {
                baseDir = Path.GetDirectoryName(archivo);
                foreach (var (k, v) in Leer(archivo))
                    variables[k] = v;
            }
        }
        foreach (var nombre in Mapa.Select(m => m.Variable).Concat(["SQL_SERVER", "SQL_DATABASE", "SQL_USER", "SQL_PASSWORD", "MQTT_CA_FILE"]))
            if (Environment.GetEnvironmentVariable(nombre) is { Length: > 0 } valor)
                variables[nombre] = valor;

        var valores = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (variable, clave) in Mapa)
            if (variables.TryGetValue(variable, out var v))
                valores[clave] = v;
        if (variables.TryGetValue("MQTT_CA_FILE", out var ca))
            valores["Mqtt:CaFile"] = Path.IsPathRooted(ca) || baseDir is null ? ca : Path.GetFullPath(Path.Combine(baseDir, ca));
        if (variables.TryGetValue("SQL_SERVER", out var server) && variables.TryGetValue("SQL_DATABASE", out var db))
        {
            var cs = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder
            {
                DataSource = server,
                InitialCatalog = db,
                UserID = variables.GetValueOrDefault("SQL_USER"),
                Password = variables.GetValueOrDefault("SQL_PASSWORD"),
                TrustServerCertificate = true, // contenedor local con certificado autofirmado de SQL Server
            };
            valores["ConnectionStrings:HomeEnergy"] = cs.ConnectionString;
        }

        // Prioridad más baja: se inserta como primera fuente.
        configuration.Sources.Insert(0, new Microsoft.Extensions.Configuration.Memory.MemoryConfigurationSource { InitialData = valores });
    }

    public static string? BuscarHaciaArriba(string desde, string relativo)
    {
        for (var dir = new DirectoryInfo(desde); dir is not null; dir = dir.Parent)
        {
            var ruta = Path.Combine(dir.FullName, relativo);
            if (File.Exists(ruta) || Directory.Exists(ruta))
                return ruta;
        }
        return null;
    }

    internal static IEnumerable<(string Clave, string Valor)> Leer(string archivo)
    {
        foreach (var linea in File.ReadLines(archivo))
        {
            var t = linea.Trim();
            if (t.Length == 0 || t.StartsWith('#'))
                continue;
            var igual = t.IndexOf('=', StringComparison.Ordinal);
            if (igual <= 0)
                continue;
            yield return (t[..igual].Trim(), t[(igual + 1)..].Trim().Trim('"'));
        }
    }
}
