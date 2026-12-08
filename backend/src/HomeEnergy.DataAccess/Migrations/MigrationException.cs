namespace HomeEnergy.DataAccess.Migrations;

/// <summary>Una migración no se pudo aplicar o un script ya aplicado fue modificado.</summary>
public sealed class MigrationException(string message, Exception? inner = null) : Exception(message, inner);
