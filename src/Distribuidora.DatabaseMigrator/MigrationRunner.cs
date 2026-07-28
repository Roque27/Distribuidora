using System.Diagnostics;
using Npgsql;

namespace Distribuidora.DatabaseMigrator;

public sealed class MigrationRunner
{
    private readonly NpgsqlDataSource dataSource;
    private readonly IReadOnlyList<ScriptDefinition> scripts;
    private readonly MigrationJournal journal;

    public MigrationRunner(
        NpgsqlDataSource dataSource,
        IReadOnlyList<ScriptDefinition> scripts,
        MigrationJournal? journal = null)
    {
        this.dataSource = dataSource;
        this.scripts = scripts;
        this.journal = journal ?? new MigrationJournal();
    }

    public async Task<MigrationStatus> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var snapshot = await journal.ReadAsync(connection, cancellationToken);
        ValidateChecksums(snapshot);
        MigrationHistoryValidator.Validate(scripts, snapshot);
        return BuildStatus(snapshot);
    }

    public async Task ValidateAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var snapshot = await journal.ReadAsync(connection, cancellationToken);
        ValidateChecksums(snapshot);
        MigrationHistoryValidator.Validate(scripts, snapshot);
    }

    public async Task<MigrationExecutionResult> RunAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var migrationLock = await AdvisoryMigrationLock.AcquireAsync(
            connection,
            TimeSpan.FromSeconds(30),
            cancellationToken);

        var snapshot = await journal.ReadAsync(connection, cancellationToken);
        ValidateChecksums(snapshot);
        MigrationHistoryValidator.Validate(scripts, snapshot);

        var applied = new List<ScriptDefinition>();
        var skipped = new List<ScriptDefinition>();
        foreach (var script in scripts)
        {
            if (snapshot.Entries.TryGetValue(script.FileName, out var entry))
            {
                ValidateChecksum(script, entry);
                skipped.Add(script);
                continue;
            }

            var elapsed = Stopwatch.StartNew();
            try
            {
                await ExecuteScriptAsync(connection, script, cancellationToken);
                elapsed.Stop();

                var afterScript = await journal.ReadAsync(connection, cancellationToken);
                await journal.InsertAsync(
                    connection,
                    script,
                    elapsed.ElapsedMilliseconds,
                    afterScript.HasMetadata,
                    cancellationToken);

                var entries = new Dictionary<string, JournalEntry>(
                    afterScript.Entries,
                    StringComparer.Ordinal)
                {
                    [script.FileName] = new JournalEntry(
                        script.FileName,
                        DateTime.UtcNow,
                        afterScript.HasMetadata ? script.ChecksumSha256 : null,
                        afterScript.HasMetadata ? elapsed.ElapsedMilliseconds : null,
                        true)
                };
                snapshot = afterScript with { Entries = entries };
                applied.Add(script);
            }
            catch (Exception exception) when (exception is not MigrationExecutionException)
            {
                throw new MigrationExecutionException(script.Version, script.FileName, exception);
            }
        }

        return new MigrationExecutionResult(applied, skipped);
    }

    private MigrationStatus BuildStatus(JournalSnapshot snapshot)
    {
        var applied = scripts
            .Where(script => snapshot.Entries.ContainsKey(script.FileName))
            .ToArray();
        var pending = scripts
            .Where(script => !snapshot.Entries.ContainsKey(script.FileName))
            .ToArray();
        return new MigrationStatus(snapshot.Exists, snapshot.HasMetadata, applied, pending);
    }

    private void ValidateChecksums(JournalSnapshot snapshot)
    {
        var knownNames = scripts
            .Select(script => script.FileName)
            .ToHashSet(StringComparer.Ordinal);
        var unknownEntry = snapshot.Entries.Values
            .FirstOrDefault(entry => !knownNames.Contains(entry.ScriptName));
        if (unknownEntry is not null)
        {
            throw new MigrationValidationException(
                $"schema_versions registra un script ausente del catalogo: {unknownEntry.ScriptName}.");
        }

        foreach (var script in scripts)
        {
            if (snapshot.Entries.TryGetValue(script.FileName, out var entry))
            {
                ValidateChecksum(script, entry);
            }
        }
    }

    private static void ValidateChecksum(ScriptDefinition script, JournalEntry entry)
    {
        if (!string.IsNullOrWhiteSpace(entry.ChecksumSha256)
            && !string.Equals(entry.ChecksumSha256, script.ChecksumSha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new MigrationValidationException(
                $"El checksum de {script.FileName} difiere del registrado en schema_versions.");
        }
    }

    private static async Task ExecuteScriptAsync(
        NpgsqlConnection connection,
        ScriptDefinition script,
        CancellationToken cancellationToken)
    {
        if (script.ContainsTransactionControl)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = script.Text;
            await command.ExecuteNonQueryAsync(cancellationToken);
            return;
        }

        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using var transactionalCommand = connection.CreateCommand();
        transactionalCommand.Transaction = transaction;
        transactionalCommand.CommandText = script.Text;
        await transactionalCommand.ExecuteNonQueryAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}

public sealed record MigrationStatus(
    bool JournalExists,
    bool JournalHasMetadata,
    IReadOnlyList<ScriptDefinition> Applied,
    IReadOnlyList<ScriptDefinition> Pending);

public sealed record MigrationExecutionResult(
    IReadOnlyList<ScriptDefinition> Applied,
    IReadOnlyList<ScriptDefinition> Skipped);