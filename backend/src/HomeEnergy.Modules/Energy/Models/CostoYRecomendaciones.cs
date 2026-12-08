namespace HomeEnergy.Modules.Energy.Models;

/// <summary>
/// Costo estimado del período (RF-21): energía del historial × precio de la tarifa vigente, redondeado a céntimos.
/// Sin tarifa, precio y costo son nulos.
/// </summary>
public sealed record CostoConsumo(string Periodo, DateTime DesdeUtc, DateTime HastaUtc, decimal EnergiaKWh, decimal? PrecioKWh, decimal? CostoCRC,
    string? Proveedor, string? Fuente, string? FechaTarifa);

/// <summary>Fila de telemetry.PRC_RECOMENDACIONES.</summary>
public sealed record ReglaActivada(string Regla, int DispositivoId, string Dispositivo, bool Controlable, decimal Valor, decimal Referencia);

/// <summary>Recomendación de ahorro (RF-22): la regla, el equipo, qué hacer y la condición que la activó.</summary>
public sealed record Recomendacion(string Regla, int DispositivoId, string Dispositivo, string Mensaje, string Condicion);
