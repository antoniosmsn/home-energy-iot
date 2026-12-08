using System.Data;
using Dapper;

namespace HomeEnergy.DataAccess;

/// <summary>
/// Configuración global de Dapper. Los instantes se guardan como <c>datetime2(3)</c>: sin este mapeo Dapper envía
/// <see cref="DateTime"/> como <c>datetime</c>, que redondea a 1/300 s antes de llegar al SP.
/// </summary>
public static class DapperConfiguration
{
    private static int _aplicada;

    public static void Apply()
    {
        if (Interlocked.Exchange(ref _aplicada, 1) == 1)
            return;
        SqlMapper.AddTypeMap(typeof(DateTime), DbType.DateTime2);
        SqlMapper.AddTypeMap(typeof(DateTime?), DbType.DateTime2);
    }
}
