namespace HomeEnergy.Modules.Billing.Models;

/// <summary>Tarifa vigente del hogar (RF-20): colones por kWh con su proveedor, fuente y fecha de publicación.</summary>
public sealed class Tarifa
{
    public string Proveedor { get; init; } = "";
    public decimal PrecioKWh { get; init; }
    public string Fuente { get; init; } = "";
    public DateTime FechaTarifa { get; init; }
    public DateTime ActualizadoUtc { get; init; }
}

public sealed record SolicitudTarifa(string Proveedor, decimal PrecioKWh, string Fuente, DateOnly FechaTarifa);
