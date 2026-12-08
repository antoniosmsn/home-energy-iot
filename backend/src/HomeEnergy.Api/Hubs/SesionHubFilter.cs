using HomeEnergy.Api.Security;
using HomeEnergy.Modules.Identity.Repositories;
using Microsoft.AspNetCore.SignalR;

namespace HomeEnergy.Api.Hubs;

/// <summary>Revalida la sesión en cada invocación al hub; las invocaciones no cuentan como actividad (XVI-F-2).</summary>
public sealed class SesionHubFilter(IIdentityRepository repo) : IHubFilter
{
    public async ValueTask<object?> InvokeMethodAsync(HubInvocationContext invocationContext, Func<HubInvocationContext, ValueTask<object?>> next)
    {
        var contexto = invocationContext.Context;
        var v = await repo.ValidarSesionAsync(contexto.User!.SesionId(), tocarActividad: false, contexto.ConnectionAborted);
        if (!v.Valida)
        {
            contexto.Abort();
            throw new HubException("La sesión ya no es válida.");
        }
        return await next(invocationContext);
    }
}
