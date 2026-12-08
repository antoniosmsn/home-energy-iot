namespace HomeEnergy.Modules.Energy.Models;

// Consultas de consumo (XVI-F-4). Energía en kWh y potencia en W (RF-10).

/// <summary>Fila de telemetry.PRC_CONSUMO_ACTUAL. PotenciaW es null si la última recepción no es vigente.</summary>
public sealed record ConsumoDispositivoActual(int Id, string Nombre, decimal? PotenciaW, decimal ConsumoHoyKWh, string EstadoSensor,
    bool? EstadoConfirmado, DateTime? UltimaLecturaUtc);

/// <summary>Resumen actual del hogar (RF-12): la suma solo incluye lecturas vigentes y Parcial indica si falta alguna.</summary>
public sealed record ResumenActual(DateTime ActualizadoUtc, decimal TotalPotenciaW, bool Parcial, IReadOnlyList<ConsumoDispositivoActual> Dispositivos);

/// <summary>Fila de telemetry.PRC_CONSUMO_SERIE: un tramo con datos (hora o día local).</summary>
public sealed record TramoConsumo(DateTime Tramo, decimal EnergiaKWh, decimal SegundosIntegrados, int Dispositivos);

/// <summary>Un punto de la serie: hora local con desplazamiento (día) o fecha local (mes).</summary>
public sealed record PuntoSerie(string Fecha, decimal EnergiaKWh);

/// <summary>Historial (RF-13). Cobertura: segundos integrados ÷ segundos transcurridos del período por dispositivo con datos (0–1).</summary>
public sealed record HistorialConsumo(string Periodo, DateTime DesdeUtc, DateTime HastaUtc, decimal EnergiaKWh, IReadOnlyList<PuntoSerie> Series, decimal Cobertura);

/// <summary>Fila de telemetry.PRC_CONSUMO_COMPARACION.</summary>
public sealed record EnergiaDispositivo(int Id, string Nombre, decimal EnergiaKWh, bool Archivado, bool SinLecturas);

public sealed record ParticipacionDispositivo(int Id, string Nombre, decimal EnergiaKWh, decimal Porcentaje, bool Archivado, bool SinLecturas);

/// <summary>Comparación (RF-14, RF-28), descendente por energía.</summary>
public sealed record ComparacionConsumo(decimal EnergiaTotalKWh, IReadOnlyList<ParticipacionDispositivo> Dispositivos);

/// <summary>Filtros de período y contexto tal como llegan de la consulta.</summary>
public sealed record FiltroConsumo(string? Period, string? Date, int? DeviceId, Guid? SesionSimulacionId);

public abstract record ResultadoConsulta<T>
{
    public sealed record Ok(T Valor) : ResultadoConsulta<T>;
    public sealed record Invalido(IReadOnlyDictionary<string, string[]> Errores) : ResultadoConsulta<T>;
    public sealed record NoEncontrado(string Motivo) : ResultadoConsulta<T>;
}
