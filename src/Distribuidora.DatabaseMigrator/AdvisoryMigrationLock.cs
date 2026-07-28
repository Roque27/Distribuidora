using Npgsql;

namespace Distribuidora.DatabaseMigrator;

public sealed class AdvisoryMigrationLock : IAsyncDisposable
{
    private const string LockName = "Distribuidora.DatabaseMigrator";
    private readonly NpgsqlConnection connection;
    private bool held;

    private AdvisoryMigrationLock(NpgsqlConnection connection)
    {
        this.connection = connection;
        held = true;
    }

    public static async Task<AdvisoryMigrationLock> AcquireAsync(
        NpgsqlConnection connection,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        var deadline = DateTimeOffset.UtcNow.Add(timeout);
        while (DateTimeOffset.UtcNow < deadline)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT pg_try_advisory_lock(hashtextextended(@lock_name, 0));";
            command.Parameters.AddWithValue("lock_name", LockName);
            if (await command.ExecuteScalarAsync(cancellationToken) is true)
            {
                return new AdvisoryMigrationLock(connection);
            }

            await Task.Delay(TimeSpan.FromMilliseconds(250), cancellationToken);
        }

        throw new MigrationLockException(
            "No se pudo obtener el bloqueo de migraciones dentro del tiempo limite de 30 segundos.");
    }

    public async ValueTask DisposeAsync()
    {
        if (!held)
        {
            return;
        }

        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT pg_advisory_unlock(hashtextextended(@lock_name, 0));";
        command.Parameters.AddWithValue("lock_name", LockName);
        await command.ExecuteScalarAsync();
        held = false;
    }
}