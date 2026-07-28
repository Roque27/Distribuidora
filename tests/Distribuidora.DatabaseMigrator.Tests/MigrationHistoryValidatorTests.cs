using Distribuidora.DatabaseMigrator;
using Xunit;

namespace Distribuidora.DatabaseMigrator.Tests;

public sealed class MigrationHistoryValidatorTests
{
    [Fact]
    public void RejectsAnAppliedMigrationAfterAnEarlierPendingVersion()
    {
        var scripts = CreateScripts();
        var snapshot = CreateSnapshot("V001__one.sql", "V003__three.sql");

        var exception = Assert.Throws<MigrationValidationException>(
            () => MigrationHistoryValidator.Validate(scripts, snapshot));

        Assert.Contains("historia no contigua", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RejectsAJournalEntryMarkedAsFailed()
    {
        var scripts = CreateScripts();
        var snapshot = new JournalSnapshot(
            true,
            true,
            new Dictionary<string, JournalEntry>(StringComparer.Ordinal)
            {
                ["V001__one.sql"] = new(
                    "V001__one.sql",
                    DateTime.UtcNow,
                    "checksum",
                    1,
                    false)
            });

        var exception = Assert.Throws<MigrationValidationException>(
            () => MigrationHistoryValidator.Validate(scripts, snapshot));

        Assert.Contains("migracion fallida", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AcceptsAContiguousAppliedPrefix()
    {
        var scripts = CreateScripts();
        var snapshot = CreateSnapshot("V001__one.sql", "V002__two.sql");

        MigrationHistoryValidator.Validate(scripts, snapshot);
    }

    private static IReadOnlyList<ScriptDefinition> CreateScripts()
    {
        return
        [
            CreateScript(1, "V001__one.sql"),
            CreateScript(2, "V002__two.sql"),
            CreateScript(3, "V003__three.sql")
        ];
    }

    private static JournalSnapshot CreateSnapshot(params string[] scriptNames)
    {
        var entries = scriptNames.ToDictionary(
            name => name,
            name => new JournalEntry(name, DateTime.UtcNow, "checksum", 1, true),
            StringComparer.Ordinal);
        return new JournalSnapshot(true, true, entries);
    }

    private static ScriptDefinition CreateScript(int version, string fileName)
    {
        return new ScriptDefinition(
            version,
            fileName,
            "test",
            fileName,
            "SELECT 1;"u8.ToArray(),
            "checksum",
            false);
    }
}