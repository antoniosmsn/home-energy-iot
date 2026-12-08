namespace HomeEnergy.Modules.Telemetry.Models;

/// <summary>
/// Evento ConsumptionUpdated de SignalR (sección XVI-F-7). En la fase 0 aún no incluye consumoHoyKWh;
/// la energía acumulada se agrega en el incremento 2.
/// </summary>
public sealed record ConsumoActualizadoEvento(int DispositivoId, decimal PotenciaW, DateTime ActualizadoUtc, string Contexto);
