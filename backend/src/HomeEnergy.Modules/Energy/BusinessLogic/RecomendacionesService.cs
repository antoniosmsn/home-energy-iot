using System.Globalization;
using HomeEnergy.Modules.Energy.Models;
using HomeEnergy.Modules.Energy.Repositories;
using HomeEnergy.Modules.Simulation.Repositories;

namespace HomeEnergy.Modules.Energy.BusinessLogic;

/// <summary>
/// Recomendaciones de ahorro (RF-22; Tabla XIII). La base decide qué reglas se activan; aquí se redacta el mensaje. «Hoy»
/// es el día local actual, o la fecha virtual de la demostración si se consulta una.
/// </summary>
public sealed class RecomendacionesService(IRecomendacionRepository reglas, ISimulacionRepository simulaciones, TimeProvider timeProvider)
{
    private static readonly TimeSpan DesfaseLocal = TimeSpan.FromHours(-6);

    // Coma decimal, como el resto de la interfaz en español de Costa Rica.
    private static readonly NumberFormatInfo Numeros = new() { NumberDecimalSeparator = ",", NumberGroupSeparator = " " };

    /// <summary><c>null</c> si la sesión no existe o es de otro hogar.</summary>
    public async Task<IReadOnlyList<Recomendacion>?> ListarAsync(int hogarId, Guid? sesionSimulacionId, CancellationToken ct)
    {
        DateTime referenciaUtc;
        if (sesionSimulacionId is { } id)
        {
            if (await simulaciones.ObtenerAsync(hogarId, id, ct) is not { } sesion)
                return null;
            referenciaUtc = sesion.InstanteVirtualUtc ?? sesion.InicioVirtualUtc;
        }
        else
            referenciaUtc = timeProvider.GetUtcNow().UtcDateTime;

        var hoy = DateOnly.FromDateTime(referenciaUtc + DesfaseLocal);
        return [.. (await reglas.ListarAsync(hogarId, sesionSimulacionId, hoy, ct)).Select(Redactar)];
    }

    internal static Recomendacion Redactar(ReglaActivada r) => r.Regla switch
    {
        "R1" => new(r.Regla, r.DispositivoId, r.Dispositivo,
            $"«{r.Dispositivo}» lleva {Kwh(r.Valor)} hoy, el {Pct(r.Valor / r.Referencia)} de su límite de {Kwh(r.Referencia)}. "
            + "Reduzca su uso por el resto del día para no superarlo.",
            "Consumo de hoy de al menos el 80 % del límite diario, sin superarlo."),
        "R2" => new(r.Regla, r.DispositivoId, r.Dispositivo,
            r.Controlable
                ? $"«{r.Dispositivo}» estuvo encendido {Horas(r.Valor)} seguidas en la madrugada. Programe su apagado nocturno."
                : $"«{r.Dispositivo}» consumió energía {Horas(r.Valor)} seguidas en la madrugada. Revise si ese uso es necesario.",
            "Más de 10 W durante 2 h continuas o más entre las 00:00 y las 05:00."),
        _ => new(r.Regla, r.DispositivoId, r.Dispositivo,
            $"«{r.Dispositivo}» consumió {Kwh(r.Valor)} en los últimos 7 días, un {Pct(r.Valor / r.Referencia - 1)} más que su promedio "
            + $"semanal de {Kwh(r.Referencia)}. Revise qué cambió en su uso.",
            "Consumo de los últimos 7 días mayor al 120 % del promedio semanal de las 4 semanas anteriores."),
    };

    private static string Kwh(decimal v) => v.ToString("0.00", Numeros) + " kWh";

    private static string Pct(decimal fraccion) => Math.Round(fraccion * 100m, 0, MidpointRounding.AwayFromZero).ToString("0", Numeros) + " %";

    private static string Horas(decimal h) => h.ToString("0.#", Numeros) + " h";
}
