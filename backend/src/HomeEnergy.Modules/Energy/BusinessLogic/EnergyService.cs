using System.Globalization;
using HomeEnergy.Modules.Billing.Repositories;
using HomeEnergy.Modules.Energy.Models;
using HomeEnergy.Modules.Energy.Repositories;
using HomeEnergy.Modules.Simulation.Repositories;

namespace HomeEnergy.Modules.Energy.BusinessLogic;

/// <summary>
/// Consultas de consumo del hogar autenticado (RF-12, RF-13, RF-14, RF-28; XVI-F-4). Los períodos son días y meses
/// locales de Costa Rica (UTC−6 fijo, RNF-10); sin sesión explícita solo se usa el contexto normal.
/// </summary>
public sealed class EnergyService(IConsumoRepository consumo, ISimulacionRepository simulaciones, TimeProvider timeProvider, ITarifaRepository tarifas)
{
    /// <summary>Una lectura es vigente si se recibió hace menos de 15 s: tres intervalos de muestreo (RF-11).</summary>
    public const int VigenciaSegundos = 15;

    private static readonly TimeSpan DesfaseLocal = TimeSpan.FromHours(-6);

    public async Task<ResumenActual> ActualAsync(int hogarId, CancellationToken ct)
    {
        var ahora = timeProvider.GetUtcNow().UtcDateTime;
        var dispositivos = (await consumo.ActualAsync(hogarId, ahora, VigenciaSegundos, ct))
            .Select(d => d with { UltimaLecturaUtc = d.UltimaLecturaUtc is { } u ? DateTime.SpecifyKind(u, DateTimeKind.Utc) : null })
            .ToList();
        return new ResumenActual(ahora, dispositivos.Sum(d => d.PotenciaW ?? 0m), dispositivos.Any(d => d.PotenciaW is null), dispositivos);
    }

    public async Task<ResultadoConsulta<HistorialConsumo>> HistorialAsync(int hogarId, FiltroConsumo filtro, CancellationToken ct)
    {
        if (await ValidarAsync(hogarId, filtro, ct) is { } error)
            return error.Como<HistorialConsumo>();
        var p = Periodo.De(filtro, await HoyAsync(hogarId, filtro.SesionSimulacionId, ct));
        var tramos = await consumo.SerieAsync(hogarId, p.EsDia ? "hora" : "dia", p.DesdeLocal, p.HastaLocal, filtro.DeviceId,
            filtro.SesionSimulacionId, ct);
        var porTramo = tramos.ToDictionary(t => t.Tramo, t => t.EnergiaKWh);

        var series = new List<PuntoSerie>();
        for (var t = p.DesdeLocal; t < p.HastaLocal; t = p.EsDia ? t.AddHours(1) : t.AddDays(1))
            series.Add(new PuntoSerie(p.EsDia
                    ? new DateTimeOffset(t, DesfaseLocal).ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture)
                    : t.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                porTramo.GetValueOrDefault(t)));

        var (inicio, fin) = await TranscurridoAsync(hogarId, p, filtro.SesionSimulacionId, ct);
        return new ResultadoConsulta<HistorialConsumo>.Ok(new HistorialConsumo(p.Nombre, p.DesdeUtc, p.HastaUtc,
            series.Sum(s => s.EnergiaKWh), series, Cobertura(inicio, fin, tramos)));
    }

    /// <summary>
    /// Costo estimado del período (RF-21): la energía es la misma del historial (misma consulta y filtros) y el precio el
    /// de la tarifa vigente del hogar; sin tarifa el costo es nulo. Redondeo a céntimos de colón.
    /// </summary>
    public async Task<ResultadoConsulta<CostoConsumo>> CostoAsync(int hogarId, FiltroConsumo filtro, CancellationToken ct)
    {
        switch (await HistorialAsync(hogarId, filtro, ct))
        {
            case ResultadoConsulta<HistorialConsumo>.Ok { Valor: var h }:
                var t = await tarifas.ObtenerAsync(hogarId, ct);
                return new ResultadoConsulta<CostoConsumo>.Ok(new CostoConsumo(h.Periodo, h.DesdeUtc, h.HastaUtc, h.EnergiaKWh, t?.PrecioKWh,
                    t is null ? null : Math.Round(h.EnergiaKWh * t.PrecioKWh, 2, MidpointRounding.AwayFromZero), t?.Proveedor, t?.Fuente,
                    t?.FechaTarifa.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
            case ResultadoConsulta<HistorialConsumo>.Invalido i:
                return new ResultadoConsulta<CostoConsumo>.Invalido(i.Errores);
            case ResultadoConsulta<HistorialConsumo>.NoEncontrado n:
                return new ResultadoConsulta<CostoConsumo>.NoEncontrado(n.Motivo);
            default:
                throw new InvalidOperationException();
        }
    }

    public async Task<ResultadoConsulta<ComparacionConsumo>> ComparacionAsync(int hogarId, FiltroConsumo filtro, CancellationToken ct)
    {
        // La comparación es entre dispositivos: un deviceId no la restringe, pero debe ser del hogar.
        if (await ValidarAsync(hogarId, filtro, ct) is { } error)
            return error.Como<ComparacionConsumo>();
        var p = Periodo.De(filtro, await HoyAsync(hogarId, filtro.SesionSimulacionId, ct));
        var filas = await consumo.ComparacionAsync(hogarId, DateOnly.FromDateTime(p.DesdeLocal), DateOnly.FromDateTime(p.HastaLocal),
            filtro.SesionSimulacionId, ct);
        var total = filas.Where(f => !f.SinLecturas).Sum(f => f.EnergiaKWh);
        var dispositivos = filas
            .Select(f => new ParticipacionDispositivo(f.Id, f.Nombre, f.EnergiaKWh,
                f.SinLecturas || total == 0 ? 0m : Math.Round(f.EnergiaKWh / total * 100m, 2, MidpointRounding.AwayFromZero),
                f.Archivado, f.SinLecturas))
            .OrderBy(d => d.SinLecturas).ThenByDescending(d => d.EnergiaKWh).ThenBy(d => d.Nombre, StringComparer.CurrentCulture)
            .ToList();
        return new ResultadoConsulta<ComparacionConsumo>.Ok(new ComparacionConsumo(total, dispositivos));
    }

    /// <summary>
    /// Tramo transcurrido del período: hasta ahora en el contexto normal; en una demostración, entre su inicio virtual y
    /// su último instante virtual confirmado, porque su tiempo corre acelerado.
    /// </summary>
    private async Task<(DateTime Inicio, DateTime Fin)> TranscurridoAsync(int hogarId, Periodo p, Guid? sesionId, CancellationToken ct)
    {
        if (sesionId is not { } id)
            return (p.DesdeUtc, Min(timeProvider.GetUtcNow().UtcDateTime, p.HastaUtc));
        var sesion = await simulaciones.ObtenerAsync(hogarId, id, ct);
        if (sesion is null)
            return (p.DesdeUtc, p.HastaUtc);
        return (Max(p.DesdeUtc, sesion.InicioVirtualUtc), Min(p.HastaUtc, sesion.InstanteVirtualUtc ?? sesion.InicioVirtualUtc));
    }

    /// <summary>Fracción del tiempo transcurrido que quedó integrada, por dispositivo con datos (0–1).</summary>
    private static decimal Cobertura(DateTime inicio, DateTime fin, IReadOnlyList<TramoConsumo> tramos)
    {
        var dispositivos = tramos.Count == 0 ? 0 : tramos.Max(t => t.Dispositivos);
        var transcurridos = (decimal)(fin - inicio).TotalSeconds;
        if (dispositivos == 0 || transcurridos <= 0)
            return 0m;
        return Math.Round(Math.Min(1m, tramos.Sum(t => t.SegundosIntegrados) / (transcurridos * dispositivos)), 4);
    }

    private static DateTime Min(DateTime a, DateTime b) => DateTime.SpecifyKind(a < b ? a : b, DateTimeKind.Utc);

    private static DateTime Max(DateTime a, DateTime b) => DateTime.SpecifyKind(a > b ? a : b, DateTimeKind.Utc);

    /// <summary>Día local por omisión: el actual o, en una demostración, el de su último instante virtual.</summary>
    private async Task<DateOnly> HoyAsync(int hogarId, Guid? sesionId, CancellationToken ct)
    {
        var referencia = timeProvider.GetUtcNow().UtcDateTime;
        if (sesionId is { } id && await simulaciones.ObtenerAsync(hogarId, id, ct) is { } sesion)
            referencia = sesion.InstanteVirtualUtc ?? sesion.InicioVirtualUtc;
        return DateOnly.FromDateTime(referencia + DesfaseLocal);
    }

    private async Task<Falla?> ValidarAsync(int hogarId, FiltroConsumo filtro, CancellationToken ct)
    {
        var errores = Periodo.Validar(filtro);
        if (errores.Count > 0)
            return new Falla(errores, null);
        var r = await consumo.ValidarFiltrosAsync(hogarId, filtro.DeviceId, filtro.SesionSimulacionId, ct);
        return r switch
        {
            "OK" => null,
            "SESION_NO_ENCONTRADA" => new Falla(null, "Sesión de demostración no encontrada."),
            _ => new Falla(null, "Dispositivo no encontrado."),
        };
    }

    private sealed record Falla(Dictionary<string, string[]>? Errores, string? NoEncontrado)
    {
        public ResultadoConsulta<T> Como<T>() => Errores is not null
            ? new ResultadoConsulta<T>.Invalido(Errores)
            : new ResultadoConsulta<T>.NoEncontrado(NoEncontrado!);
    }

    /// <summary>Día o mes local; desde y hasta en hora local (sin zona) y en UTC.</summary>
    private sealed record Periodo(string Nombre, DateTime DesdeLocal, DateTime HastaLocal)
    {
        public bool EsDia => Nombre == "day";
        public DateTime DesdeUtc => DateTime.SpecifyKind(DesdeLocal - DesfaseLocal, DateTimeKind.Utc);
        public DateTime HastaUtc => DateTime.SpecifyKind(HastaLocal - DesfaseLocal, DateTimeKind.Utc);

        public static Dictionary<string, string[]> Validar(FiltroConsumo f)
        {
            var errores = new Dictionary<string, string[]>();
            if (f.Period is not ("day" or "month"))
                errores["period"] = ["El período debe ser day o month."];
            // El último mes representable se excluye: su fin de período no existe.
            if (f.Date is not null && (!DateOnly.TryParseExact(f.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var fecha)
                                       || fecha.Year < 2000 || fecha >= new DateOnly(9999, 12, 1)))
                errores["date"] = ["La fecha debe tener el formato AAAA-MM-DD y estar entre el año 2000 y noviembre de 9999."];
            return errores;
        }

        /// <summary>Sin fecha se usa el día local actual.</summary>
        public static Periodo De(FiltroConsumo f, DateOnly hoy)
        {
            var fecha = f.Date is null ? hoy : DateOnly.ParseExact(f.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (f.Period == "day")
            {
                var desde = fecha.ToDateTime(TimeOnly.MinValue);
                return new Periodo("day", desde, desde.AddDays(1));
            }
            var inicio = new DateTime(fecha.Year, fecha.Month, 1);
            return new Periodo("month", inicio, inicio.AddMonths(1));
        }
    }
}
