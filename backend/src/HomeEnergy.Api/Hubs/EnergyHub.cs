using Microsoft.AspNetCore.SignalR;

namespace HomeEnergy.Api.Hubs;

/// <summary>
/// Hub de tiempo real de la PWA (sección XV-B del paper). En la fase 0 no hay autenticación (hallazgo H-010):
/// solo en Development, cada conexión se une al grupo del hogar demo. La fase 1 lo reemplaza por el hogar del JWT.
/// </summary>
public sealed class EnergyHub(IHostEnvironment environment, IConfiguration configuration) : Hub
{
    public const string Path = "/hubs/energy";
    public const string ConsumptionUpdated = nameof(ConsumptionUpdated);

    public static string GrupoNormal(int hogarId) => $"hogar:{hogarId}:normal";

    public override async Task OnConnectedAsync()
    {
        if (environment.IsDevelopment())
            await Groups.AddToGroupAsync(Context.ConnectionId, GrupoNormal(configuration.GetValue("Skeleton:HogarId", 1)));
        await base.OnConnectedAsync();
    }
}
