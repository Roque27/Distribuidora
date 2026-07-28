namespace Distribuidora.DatabaseMigrator;

public sealed class MigrationExecutionException : Exception
{
    public MigrationExecutionException(int version, string fileName, Exception innerException)
        : base($"Fallo al aplicar V{version:000} ({fileName}).", innerException)
    {
        Version = version;
        FileName = fileName;
    }

    public int Version { get; }

    public string FileName { get; }
}