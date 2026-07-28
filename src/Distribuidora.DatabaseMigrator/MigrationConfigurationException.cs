namespace Distribuidora.DatabaseMigrator;

public sealed class MigrationConfigurationException : Exception
{
    public MigrationConfigurationException(string message)
        : base(message)
    {
    }
}