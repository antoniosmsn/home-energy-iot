using HomeEnergy.Integrations.Mqtt;
using HomeEnergy.Modules.Audit.Repositories;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HomeEnergy.Api.Modules.Health;

public sealed record SaludResponse(string Sql, string Mqtt, DateTime InstanteUtc);

/// <summary>Estado del backend y sus dependencias. 503 si SQL Server no responde.</summary>
[ApiController]
[AllowAnonymous]
[Route("api/v1/health")]
public sealed partial class HealthController(ISaludRepository salud, IMqttConnectionState mqtt, TimeProvider time, ILogger<HealthController> logger) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<SaludResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<SaludResponse>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<SaludResponse>> Get(CancellationToken cancellationToken)
    {
        var estadoMqtt = mqtt.Conectado ? "conectado" : "desconectado";
        try
        {
            var instante = await salud.PingAsync(cancellationToken);
            return Ok(new SaludResponse("ok", estadoMqtt, instante));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogSqlNoDisponible(logger, ex);
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new SaludResponse("error", estadoMqtt, time.GetUtcNow().UtcDateTime));
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Salud: SQL Server no responde")]
    private static partial void LogSqlNoDisponible(ILogger logger, Exception ex);
}
