using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Distribuidora.DatabaseMigrator;

public static partial class ScriptCatalog
{
    private const int MaximumVersion = 2_147_483_647;

    public static IReadOnlyList<ScriptDefinition> Discover(string scriptsDirectory)
    {
        if (!Directory.Exists(scriptsDirectory))
        {
            throw new MigrationValidationException(
                $"No existe el directorio de scripts: {scriptsDirectory}");
        }

        var files = Directory.EnumerateFiles(scriptsDirectory, "*.sql", SearchOption.TopDirectoryOnly)
            .OrderBy(path => Path.GetFileName(path), StringComparer.Ordinal)
            .ToArray();

        if (files.Length == 0)
        {
            throw new MigrationValidationException(
                $"No se encontraron scripts SQL en: {scriptsDirectory}");
        }

        var scripts = new List<ScriptDefinition>(files.Length);
        foreach (var file in files)
        {
            var fileName = Path.GetFileName(file);
            var match = ScriptNamePattern().Match(fileName);
            if (!match.Success)
            {
                throw new MigrationValidationException(
                    $"Nombre de script invalido: {fileName}. Se esperaba VNNN__descripcion.sql.");
            }

            if (!int.TryParse(
                    match.Groups["version"].Value,
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out var version) || version > MaximumVersion)
            {
                throw new MigrationValidationException(
                    $"Version numerica invalida en el script: {fileName}.");
            }

            var content = File.ReadAllBytes(file);
            if (content.Length == 0)
            {
                throw new MigrationValidationException(
                    $"El script esta vacio: {fileName}.");
            }

            scripts.Add(new ScriptDefinition(
                version,
                fileName,
                match.Groups["description"].Value,
                Path.GetFullPath(file),
                content,
                Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant(),
                TransactionControlPattern().IsMatch(System.Text.Encoding.UTF8.GetString(content))));
        }

        var duplicate = scripts
            .GroupBy(script => script.Version)
            .FirstOrDefault(group => group.Count() > 1);
        if (duplicate is not null)
        {
            var names = string.Join(", ", duplicate.Select(script => script.FileName));
            throw new MigrationValidationException(
                $"Version duplicada V{duplicate.Key:000}: {names}.");
        }

        return scripts
            .OrderBy(script => script.Version)
            .ThenBy(script => script.FileName, StringComparer.Ordinal)
            .ToArray();
    }

    [GeneratedRegex(@"^V(?<version>[0-9]+)__(?<description>[a-z0-9_]+)\.sql$", RegexOptions.CultureInvariant)]
    private static partial Regex ScriptNamePattern();

    [GeneratedRegex(@"(?im)^\s*(BEGIN|START\s+TRANSACTION|COMMIT|ROLLBACK|SAVEPOINT|RELEASE\s+SAVEPOINT)\b")]
    private static partial Regex TransactionControlPattern();
}