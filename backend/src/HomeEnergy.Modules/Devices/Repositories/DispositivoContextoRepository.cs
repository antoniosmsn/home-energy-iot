using System.Data;
using Dapper;
using HomeEnergy.DataAccess;

namespace HomeEnergy.Modules.Devices.Repositories;

public sealed class DispositivoContextoRepository(ISqlConnectionFactory connections) : IDispositivoContextoRepository
{
    public async Task<DispositivoContexto?> ObtenerAsync(int dispositivoId, CancellationToken cancellationToken)
    {
        await using var conn = await connections.CreateAsync(cancellationToken);
        return await conn.QuerySingleOrDefaultAsync<DispositivoContexto>(new CommandDefinition(
            "devices.PRC_DISPOSITIVO_GET_CONTEXTO",
            new { DispositivoId = dispositivoId },
            commandType: CommandType.StoredProcedure,
            cancellationToken: cancellationToken));
    }
}
