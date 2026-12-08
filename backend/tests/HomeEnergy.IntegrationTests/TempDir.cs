namespace HomeEnergy.IntegrationTests;

/// <summary>Directorio temporal con scripts de migración de prueba.</summary>
public sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "he-mig-" + Guid.NewGuid().ToString("N"));

    public TempDir() => Directory.CreateDirectory(Path);

    public TempDir With(string file, string sql)
    {
        File.WriteAllText(System.IO.Path.Combine(Path, file), sql);
        return this;
    }

    public void Dispose()
    {
        try { Directory.Delete(Path, recursive: true); } catch (IOException) { }
    }
}
