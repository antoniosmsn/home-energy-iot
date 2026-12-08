using System.Data;
using Dapper;
using HomeEnergy.DataAccess;
using HomeEnergy.Modules.Telemetry.Models;

namespace HomeEnergy.Modules.Telemetry.Repositories;

public sealed class MedicionRepository(ISqlConnectionFactory connections) : IMedicionRepository
{
    private sealed record Fila(string Resultado, long? MedicionId);

    public async Task<(bool Insertada, long? MedicionId)> InsertarAsync(MedicionMensaje m, DateTime recibidoUtc, CancellationToken cancellationToken)
    {
        await using var conn = await connections.CreateAsync(cancellationToken);
        var fila = await conn.QuerySingleAsync<Fila>(new CommandDefinition(
            "telemetry.PRC_MEDICION_INSERT",
            new
            {
                m.MensajeId,
                m.DispositivoId,
                m.PotenciaW,
                m.InstanteUtc,
                RecibidoUtc = recibidoUtc,
                m.SesionSimulacionId,
            },
            commandType: CommandType.StoredProcedure,
            cancellationToken: cancellationToken));
        return fila.Resultado == "INSERTADA" ? (true, fila.MedicionId) : (false, null);
    }
}
