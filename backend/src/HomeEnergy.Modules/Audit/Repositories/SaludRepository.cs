using System.Data;
using Dapper;
using HomeEnergy.DataAccess;

namespace HomeEnergy.Modules.Audit.Repositories;

public sealed class SaludRepository(ISqlConnectionFactory connections) : ISaludRepository
{
    public async Task<DateTime> PingAsync(CancellationToken cancellationToken)
    {
        await using var conn = await connections.CreateAsync(cancellationToken);
        var instante = await conn.QuerySingleAsync<DateTime>(new CommandDefinition(
            "audit.PRC_SALUD_PING", commandType: CommandType.StoredProcedure, cancellationToken: cancellationToken));
        return DateTime.SpecifyKind(instante, DateTimeKind.Utc);
    }
}
