using Npgsql;

namespace Distribuidora.DatabaseMigrator;

public sealed class MigrationJournal
{
    public async Task<JournalSnapshot> ReadAsync(
        NpgsqlConnection connection,
        CancellationToken cancellationToken = default)
    {
        var columns = await ReadColumnsAsync(connection, cancellationToken);
        if (!columns.Contains("script_name"))
        {
            return JournalSnapshot.Missing;
        }

        var hasMetadata = columns.Contains("checksum_sha256")
            && columns.Contains("execution_ms")
            && columns.Contains("success");
        var checksumExpression = columns.Contains("checksum_sha256")
            ? "checksum_sha256"
            : "NULL::varchar";
        var executionExpression = columns.Contains("execution_ms")
            ? "execution_ms"
            : "NULL::bigint";
        var successExpression = columns.Contains("success")
            ? "success"
            : "TRUE";

        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT script_name, applied_on,
                   {checksumExpression} AS checksum_sha256,
                   {executionExpression} AS execution_ms,
                   {successExpression} AS success
            FROM schema_versions
            ORDER BY id;
            """;

        var entries = new Dictionary<string, JournalEntry>(StringComparer.Ordinal);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var scriptName = reader.GetString(0);
            entries[scriptName] = new JournalEntry(
                scriptName,
                reader.GetFieldValue<DateTime>(1),
                reader.IsDBNull(2) ? null : reader.GetString(2),
                reader.IsDBNull(3) ? null : reader.GetInt64(3),
                reader.GetBoolean(4));
        }

        return new JournalSnapshot(true, hasMetadata, entries);
    }

    public async Task InsertAsync(
        NpgsqlConnection connection,
        ScriptDefinition script,
        long executionMilliseconds,
        bool hasMetadata,
        CancellationToken cancellationToken = default)
    {
        await using var command = connection.CreateCommand();
        if (hasMetadata)
        {
            command.CommandText = """
                INSERT INTO schema_versions
                    (script_name, checksum_sha256, execution_ms, success)
                VALUES (@script_name, @checksum_sha256, @execution_ms, TRUE);
                """;
            command.Parameters.AddWithValue("checksum_sha256", script.ChecksumSha256);
            command.Parameters.AddWithValue("execution_ms", executionMilliseconds);
        }
        else
        {
            command.CommandText = """
                INSERT INTO schema_versions (script_name)
                VALUES (@script_name);
                """;
        }

        command.Parameters.AddWithValue("script_name", script.FileName);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<HashSet<string>> ReadColumnsAsync(
        NpgsqlConnection connection,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT column_name
            FROM information_schema.columns
            WHERE table_schema = 'public'
              AND table_name = 'schema_versions';
            """;

        var columns = new HashSet<string>(StringComparer.Ordinal);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            columns.Add(reader.GetString(0));
        }

        return columns;
    }
}

public sealed record JournalSnapshot(
    bool Exists,
    bool HasMetadata,
    IReadOnlyDictionary<string, JournalEntry> Entries)
{
    public static JournalSnapshot Missing { get; } = new(
        false,
        false,
        new Dictionary<string, JournalEntry>(StringComparer.Ordinal));
}

public sealed record JournalEntry(
    string ScriptName,
    DateTime AppliedOn,
    string? ChecksumSha256,
    long? ExecutionMilliseconds,
    bool Success);