using System.Globalization;
using System.Text.RegularExpressions;

namespace HomeEnergy.Modules.Devices.Models;

/// <summary>
/// Períodos de uso de un perfil de simulación (RF-07, XVI-F-3): lista "HH:mm-HH:mm" separada por comas. Un intervalo
/// puede cruzar medianoche y se normaliza en dos segmentos; los segmentos no pueden superponerse. 24:00 solo como fin.
/// </summary>
public sealed partial class PeriodosUso
{
    private PeriodosUso(string texto, IReadOnlyList<(int Inicio, int Fin)> segmentos)
    {
        Texto = texto;
        Segmentos = segmentos;
    }

    /// <summary>Texto normalizado, tal como se guarda.</summary>
    public string Texto { get; }

    /// <summary>Segmentos en minutos desde las 00:00 [inicio, fin), ordenados.</summary>
    public IReadOnlyList<(int Inicio, int Fin)> Segmentos { get; }

    public static bool TryParse(string? texto, out PeriodosUso? periodos, out string? error)
    {
        periodos = null;
        if (string.IsNullOrWhiteSpace(texto))
        {
            error = "Indique al menos un período de uso.";
            return false;
        }
        var partes = texto.Split(',', StringSplitOptions.TrimEntries);
        var normalizados = new List<string>();
        var segmentos = new List<(int Inicio, int Fin)>();
        foreach (var parte in partes)
        {
            var m = Intervalo().Match(parte);
            if (!m.Success || !Minutos(m.Groups[1].Value, esFin: false, out var inicio) || !Minutos(m.Groups[2].Value, esFin: true, out var fin))
            {
                error = $"El período «{parte}» debe tener el formato HH:mm-HH:mm.";
                return false;
            }
            if (inicio == fin || (inicio == 0 && fin == 0))
            {
                error = $"El período «{parte}» no puede empezar y terminar a la misma hora.";
                return false;
            }
            normalizados.Add($"{m.Groups[1].Value}-{m.Groups[2].Value}");
            if (fin > inicio)
                segmentos.Add((inicio, fin));
            else
            {
                segmentos.Add((inicio, 1440));
                if (fin > 0)
                    segmentos.Add((0, fin));
            }
        }
        segmentos.Sort();
        for (var i = 1; i < segmentos.Count; i++)
            if (segmentos[i].Inicio < segmentos[i - 1].Fin)
            {
                error = "Los períodos de uso no pueden superponerse.";
                return false;
            }
        periodos = new PeriodosUso(string.Join(',', normalizados), segmentos);
        error = null;
        return true;
    }

    private static bool Minutos(string hhmm, bool esFin, out int minutos)
    {
        var h = int.Parse(hhmm[..2], CultureInfo.InvariantCulture);
        var m = int.Parse(hhmm[3..], CultureInfo.InvariantCulture);
        minutos = h * 60 + m;
        return m < 60 && (h < 24 || (esFin && h == 24 && m == 0));
    }

    [GeneratedRegex(@"^([0-9]{2}:[0-9]{2})-([0-9]{2}:[0-9]{2})$")]
    private static partial Regex Intervalo();
}
