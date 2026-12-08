using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace HomeEnergy.DataAccess.Migrations;

/// <summary>Script numerado <c>NNNN_descripcion.sql</c>: versión, lotes separados por GO y checksum SHA-256.</summary>
public sealed partial class MigrationScript
{
    public int Version { get; }
    public string Name { get; }
    public IReadOnlyList<string> Batches { get; }
    public byte[] Checksum { get; }

    private MigrationScript(int version, string name, string normalizedText)
    {
        Version = version;
        Name = name;
        Checksum = SHA256.HashData(Encoding.UTF8.GetBytes(normalizedText));
        Batches = GoSeparator().Split(normalizedText)
            .Where(b => !string.IsNullOrWhiteSpace(b))
            .ToArray();
    }

    /// <summary>Lee los scripts <c>NNNN_*.sql</c> de un directorio, ordenados por número de versión.</summary>
    public static IReadOnlyList<MigrationScript> LoadAll(string directory)
    {
        if (!Directory.Exists(directory))
            throw new MigrationException($"No existe el directorio de scripts '{directory}'.");

        var scripts = new List<MigrationScript>();
        foreach (var path in Directory.EnumerateFiles(directory, "*.sql"))
        {
            var name = Path.GetFileName(path);
            var match = FileNamePattern().Match(name);
            if (!match.Success)
                throw new MigrationException($"El script '{name}' no sigue el formato NNNN_descripcion.sql.");
            // Normalizar fin de línea para que el checksum no dependa de cómo se hizo el checkout.
            var text = File.ReadAllText(path).Replace("\r\n", "\n");
            scripts.Add(new MigrationScript(int.Parse(match.Groups[1].Value), name, text));
        }

        var duplicated = scripts.GroupBy(s => s.Version).FirstOrDefault(g => g.Count() > 1);
        if (duplicated is not null)
            throw new MigrationException($"Hay dos scripts con la versión {duplicated.Key}: {string.Join(", ", duplicated.Select(s => s.Name))}.");

        return scripts.OrderBy(s => s.Version).ToArray();
    }

    [GeneratedRegex(@"^(\d{4})_[\w\-]+\.sql$", RegexOptions.IgnoreCase)]
    private static partial Regex FileNamePattern();

    [GeneratedRegex(@"^[ \t]*GO[ \t]*$", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex GoSeparator();
}
