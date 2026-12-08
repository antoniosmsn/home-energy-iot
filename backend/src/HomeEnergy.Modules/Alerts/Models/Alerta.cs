namespace HomeEnergy.Modules.Alerts.Models;

/// <summary>Fila de alerts.Alerta con el nombre del dispositivo (RF-18, RF-19). <see cref="DiaLocal"/> es la fecha de Costa Rica.</summary>
public sealed class Alerta
{
    public int AlertaId { get; init; }
    public int DispositivoId { get; init; }
    public string Dispositivo { get; init; } = "";
    public Guid? SesionSimulacionId { get; init; }
    public DateTime DiaLocal { get; init; }
    public decimal LimiteKWh { get; init; }
    public decimal ConsumoKWh { get; init; }
    public DateTime CreadaUtc { get; init; }
    public DateTime? LeidaUtc { get; init; }
}

/// <summary>Evento AlertCreated para la PWA (RNF-07: visible en 10 s como máximo desde la recepción de la muestra).</summary>
public sealed record AlertaEvento(int AlertaId, int DispositivoId, string Dispositivo, DateOnly DiaLocal, decimal LimiteKWh, decimal ConsumoKWh,
    DateTime CreadaUtc, string Contexto)
{
    public static AlertaEvento De(Alerta a, string contexto) =>
        new(a.AlertaId, a.DispositivoId, a.Dispositivo, DateOnly.FromDateTime(a.DiaLocal), a.LimiteKWh, decimal.Round(a.ConsumoKWh, 9),
            DateTime.SpecifyKind(a.CreadaUtc, DateTimeKind.Utc), contexto);
}
