namespace HomeEnergy.IntegrationTests;

/// <summary>Rutas del monorepo, buscadas hacia arriba desde el directorio de salida de las pruebas.</summary>
public static class RepoPaths
{
    public static string Root { get; } = FindRoot();
    public static string Migrations => Path.Combine(Root, "database", "migrations");
    public static string DevSeed => Path.Combine(Root, "database", "seed-dev");

    private static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (Directory.Exists(Path.Combine(dir.FullName, "database", "migrations")))
                return dir.FullName;
        throw new InvalidOperationException("No se encontró la raíz del repositorio (carpeta database/migrations).");
    }
}
