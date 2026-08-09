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
    public void DiscoverComputesChecksumFromLineEndingNormalizedContentAndDetectsTransactionControl()
    {
        using var directory = TemporaryDirectory.Create();
        var content = "BEGIN;\r\nSELECT 1;\r\nCOMMIT;\r\n";
        File.WriteAllText(Path.Combine(directory.Path, "V004__transactional.sql"), content);

        var script = Assert.Single(ScriptCatalog.Discover(directory.Path));

        Assert.Equal(
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes(content.Replace("\r\n", "\n", StringComparison.Ordinal))))
                .ToLowerInvariant(),
            script.ChecksumSha256);
        Assert.True(script.ContainsTransactionControl);
    }

    // El checksum no puede depender de core.autocrlf: el mismo script sacado en
    // una maquina con CRLF y en otra con LF tiene que dar el mismo hash, o la
    // cadena versionada se bloquea sin que haya cambiado una sentencia.
    [Fact]
    public void DiscoverComputesTheSameChecksumForCrLfAndLf()
    {
        using var crlfDirectory = TemporaryDirectory.Create();
        using var lfDirectory = TemporaryDirectory.Create();
        File.WriteAllText(
            Path.Combine(crlfDirectory.Path, "V001__same.sql"), "SELECT 1;\r\nSELECT 2;\r\n");
        File.WriteAllText(
            Path.Combine(lfDirectory.Path, "V001__same.sql"), "SELECT 1;\nSELECT 2;\n");

        var crlfScript = Assert.Single(ScriptCatalog.Discover(crlfDirectory.Path));
        var lfScript = Assert.Single(ScriptCatalog.Discover(lfDirectory.Path));

        Assert.Equal(lfScript.ChecksumSha256, crlfScript.ChecksumSha256);
    }

    // Un retorno de carro suelto no es un fin de linea de Windows y no se toca:
    // si un script cambia, el checksum tiene que cambiar.
    [Fact]
    public void DiscoverKeepsLoneCarriageReturnsInTheChecksum()
    {
        using var withCarriageReturn = TemporaryDirectory.Create();
        using var withoutCarriageReturn = TemporaryDirectory.Create();
        File.WriteAllText(
            Path.Combine(withCarriageReturn.Path, "V001__same.sql"), "SELECT 1;\rSELECT 2;");
        File.WriteAllText(
            Path.Combine(withoutCarriageReturn.Path, "V001__same.sql"), "SELECT 1;SELECT 2;");

        var conCarriageReturn = Assert.Single(ScriptCatalog.Discover(withCarriageReturn.Path));
        var sinCarriageReturn = Assert.Single(ScriptCatalog.Discover(withoutCarriageReturn.Path));

        Assert.NotEqual(sinCarriageReturn.ChecksumSha256, conCarriageReturn.ChecksumSha256);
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