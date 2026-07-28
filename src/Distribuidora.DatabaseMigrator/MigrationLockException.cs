namespace Distribuidora.DatabaseMigrator;

public sealed class MigrationLockException : Exception
{
    public MigrationLockException(string message)
        : base(message)
    {
    }
}