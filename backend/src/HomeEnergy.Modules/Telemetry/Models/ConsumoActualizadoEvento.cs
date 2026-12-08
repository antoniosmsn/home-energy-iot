namespace HomeEnergy.Modules.Telemetry.Models;

/// <summary>Evento ConsumptionUpdated de SignalR (sección XVI-F-7), emitido después de persistir la muestra.</summary>
public sealed record ConsumoActualizadoEvento(int DispositivoId, decimal PotenciaW, decimal ConsumoHoyKWh, DateTime ActualizadoUtc, string Contexto);
