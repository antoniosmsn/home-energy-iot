using System.Data;
using Dapper;
using HomeEnergy.DataAccess;

namespace HomeEnergy.Modules;

/// <summary>Llamadas Dapper a stored procedures (H-001): una conexión por llamada, siempre con CommandType.StoredProcedure.</summary>
internal static class StoredProcedures
{
    public static async Task<T> SingleAsync<T>(this ISqlConnectionFactory f, string sp, object? p, CancellationToken ct)
    {
        await using var c = await f.CreateAsync(ct);
        return await c.QuerySingleAsync<T>(Cmd(sp, p, ct));
    }

    public static async Task<T?> SingleOrDefaultAsync<T>(this ISqlConnectionFactory f, string sp, object? p, CancellationToken ct)
    {
        await using var c = await f.CreateAsync(ct);
        return await c.QuerySingleOrDefaultAsync<T>(Cmd(sp, p, ct));
    }

    public static async Task<IReadOnlyList<T>> ListAsync<T>(this ISqlConnectionFactory f, string sp, object? p, CancellationToken ct)
    {
        await using var c = await f.CreateAsync(ct);
        return [.. await c.QueryAsync<T>(Cmd(sp, p, ct))];
    }

    public static async Task ExecuteAsync(this ISqlConnectionFactory f, string sp, object? p, CancellationToken ct)
    {
        await using var c = await f.CreateAsync(ct);
        await c.ExecuteAsync(Cmd(sp, p, ct));
    }

    /// <summary>SP paginado: primer conjunto = total; segundo = elementos de la página.</summary>
    public static async Task<Pagina<T>> PageAsync<T>(this ISqlConnectionFactory f, string sp, int page, int pageSize, CancellationToken ct)
    {
        await using var c = await f.CreateAsync(ct);
        using var grid = await c.QueryMultipleAsync(Cmd(sp, new { Page = page, PageSize = pageSize }, ct));
        var total = await grid.ReadSingleAsync<int>();
        var items = (await grid.ReadAsync<T>()).ToList();
        return new Pagina<T>(items, total, page, pageSize);
    }

    public static CommandDefinition Cmd(string sp, object? p, CancellationToken ct) =>
        new(sp, p, commandType: CommandType.StoredProcedure, cancellationToken: ct);
}

/// <summary>Lista paginada de XVI-F-1: {items,total,page,pageSize}.</summary>
public sealed record Pagina<T>(IReadOnlyList<T> Items, int Total, int Page, int PageSize);
