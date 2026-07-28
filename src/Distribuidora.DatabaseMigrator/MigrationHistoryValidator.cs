namespace Distribuidora.DatabaseMigrator;

public static class MigrationHistoryValidator
{
    public static void Validate(
        IReadOnlyList<ScriptDefinition> scripts,
        JournalSnapshot snapshot)
    {
        var pendingVersionSeen = false;
        foreach (var script in scripts)
        {
            if (!snapshot.Entries.TryGetValue(script.FileName, out var entry))
            {
                pendingVersionSeen = true;
                continue;
            }

            if (!entry.Success)
            {
                throw new MigrationValidationException(
                    $"schema_versions registra una migracion fallida: {entry.ScriptName}.");
            }

            if (pendingVersionSeen)
            {
                throw new MigrationValidationException(
                    $"schema_versions tiene una historia no contigua: {entry.ScriptName} esta aplicada despues de una version pendiente.");
            }
        }
    }
}