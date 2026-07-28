using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Distribuidora.DatabaseMigrator;

public sealed class MigrationOptions
{
    private MigrationOptions(string connectionString)
    {
        ConnectionString = connectionString;
    }

    public string ConnectionString { get; }

    public static MigrationOptions FromConfiguration(IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("DefaultConnection");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new MigrationConfigurationException(
                "Falta la configuracion requerida ConnectionStrings:DefaultConnection.");
        }

        try
        {
            _ = new NpgsqlConnectionStringBuilder(connectionString);
        }
        catch (ArgumentException)
        {
            throw new MigrationConfigurationException(
                "La configuracion ConnectionStrings:DefaultConnection no tiene un formato valido.");
        }

        return new MigrationOptions(connectionString);
    }
}