namespace HomeEnergy.Modules.Telemetry.Models;

/// <summary>Nombre del contexto en los eventos de SignalR (XVI-F-7): <c>normal</c> o <c>sim:{sesionSimulacionId}</c>.</summary>
public static class Contextos
{
    public const string Normal = "normal";

    public static string De(Guid? sesionSimulacionId) => sesionSimulacionId is { } s ? $"sim:{s}" : Normal;
}
