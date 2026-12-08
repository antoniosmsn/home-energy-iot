namespace HomeEnergy.Modules.Telemetry.Models;

/// <summary>
/// Resultado de <c>telemetry.PRC_MEDICION_REGISTRAR</c>: <c>INSERTADA</c>, <c>DUPLICADA</c> o <c>RECHAZADA</c> (con motivo).
/// <see cref="ConsumoHoyKWh"/> es el acumulado del día local de la muestra en su contexto; <see cref="Integrada"/> es falso
/// para una muestra fuera de orden; <see cref="CambioAActivo"/> indica que el sensor acaba de pasar a activo (RF-11).
/// </summary>
public sealed record RegistroMedicion(string Resultado, string? Motivo, long? MedicionId, bool Integrada, decimal ConsumoHoyKWh, bool CambioAActivo, long Revision = 0);
