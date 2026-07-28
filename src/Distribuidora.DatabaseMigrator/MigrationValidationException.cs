namespace Distribuidora.DatabaseMigrator;

public sealed class MigrationValidationException : Exception
{
    public MigrationValidationException(string message)
        : base(message)
    {
    }
}