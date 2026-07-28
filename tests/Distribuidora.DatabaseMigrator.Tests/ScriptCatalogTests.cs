using Distribuidora.DatabaseMigrator;
using Xunit;

namespace Distribuidora.DatabaseMigrator.Tests;

public sealed class ScriptCatalogTests
{
    [Fact]
    public void DiscoverSortsScriptsByNumericVersion()
    {
        using var directory = TemporaryDirectory.Create();
        File.WriteAllText(Path.Combine(directory.Path, "V010__ten.sql"), "SELECT 10;");
        File.WriteAllText(Path.Combine(directory.Path, "V002__two.sql"), "SELECT 2;");
        File.WriteAllText(Path.Combine(directory.Path, "V001__one.sql"), "SELECT 1;");

        var scripts = ScriptCatalog.Discover(directory.Path);

        Assert.Equal([1, 2, 10], scripts.Select(script => script.Version));
    }

    [Fact]
    public void DiscoverRejectsInvalidSqlFileName()
    {
        using var directory = TemporaryDirectory.Create();
        File.WriteAllText(Path.Combine(directory.Path, "not-a-migration.sql"), "SELECT 1;");

        var exception = Assert.Throws<MigrationValidationException>(
            () => ScriptCatalog.Discover(directory.Path));

        Assert.Contains("Nombre de script invalido", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void DiscoverRejectsDuplicateVersions()
    {
        using var directory = TemporaryDirectory.Create();
        File.WriteAllText(Path.Combine(directory.Path, "V001__first.sql"), "SELECT 1;");
        File.WriteAllText(Path.Combine(directory.Path, "V001__second.sql"), "SELECT 2;");

        var exception = Assert.Throws<MigrationValidationException>(
            () => ScriptCatalog.Discover(directory.Path));

        Assert.Contains("Version duplicada", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void DiscoverComputesChecksumFromExactBytesAndDetectsTransactionControl()
    {
        using var directory = TemporaryDirectory.Create();
        var content = "BEGIN;\r\nSELECT 1;\r\nCOMMIT;\r\n";
        File.WriteAllText(Path.Combine(directory.Path, "V004__transactional.sql"), content);

        var script = Assert.Single(ScriptCatalog.Discover(directory.Path));

        Assert.Equal(
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes(content))).ToLowerInvariant(),
            script.ChecksumSha256);
        Assert.True(script.ContainsTransactionControl);
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        private TemporaryDirectory(string path)
        {
            Path = path;
        }

        public string Path { get; }

        public static TemporaryDirectory Create()
        {
            var path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                $"distribuidora-migrator-{Guid.NewGuid():N}");
            Directory.CreateDirectory(path);
            return new TemporaryDirectory(path);
        }

        public void Dispose()
        {
            Directory.Delete(Path, recursive: true);
        }
    }
}