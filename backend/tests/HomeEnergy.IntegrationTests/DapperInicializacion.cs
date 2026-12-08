using System.Runtime.CompilerServices;
using HomeEnergy.DataAccess;

namespace HomeEnergy.IntegrationTests;

/// <summary>
/// Las pruebas que llaman SPs con <c>SqlConnection</c> directa necesitan el mismo mapeo de <see cref="DateTime"/> a
/// <c>datetime2</c> que la aplicación; sin él, el resultado dependería de si otra prueba creó antes una fábrica.
/// </summary>
internal static class DapperInicializacion
{
    [ModuleInitializer]
    internal static void Aplicar() => DapperConfiguration.Apply();
}
