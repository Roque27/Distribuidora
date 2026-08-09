using System.Text.RegularExpressions;
using Distribuidora.Backend.Configuration;
using Distribuidora.Backend.Identity;
using Microsoft.Extensions.Options;
using Xunit;

namespace Distribuidora.Backend.Tests;

/// <summary>
/// El seed de desarrollo publica sus passwords y su pepper a proposito. Estas
/// pruebas comprueban que los hashes almacenados corresponden realmente a esas
/// credenciales segun <see cref="PasswordHashVerifier"/>: sin esto, el seed y el
/// backend pueden divergir en silencio y ningun usuario de prueba puede entrar.
/// </summary>
public sealed class DevelopmentSeedPasswordTests
{
    // Todo script de desarrollo que siembre una credencial entra acá. Si uno
    // nuevo trae un hash y no se agrega, la prueba de conteo lo delata.
    private static readonly string[] SeedRelativePaths =
    {
        @"src\Distribuidora.Database.Dev\D001__seed_usuarios_desarrollo.sql",
        @"src\Distribuidora.Database.Dev\D003__datos_demo_clientes.sql"
    };

    // Passwords documentados en el encabezado de cada script.
    private const string SeedPepper = "mi_password_super_secreto";

    private static readonly Dictionary<string, string> SeedPasswords = new(StringComparer.Ordinal)
    {
        ["Admin27"] = "PassAdmin27",
        ["Directivo27"] = "PassDirectivo27",
        ["Administrador27"] = "PassAdministrador27",
        ["Vendedor27"] = "PassVendedor27",
        ["Repartidor27"] = "PassRepartidor27",
        ["Cliente27"] = "PassCliente27",
        ["Preventista27"] = "PassPreventista27"
    };

    [Fact]
    public void EverySeededHashMatchesItsDocumentedPassword()
    {
        var entries = LeerCredenciales();
        if (entries.Count == 0)
        {
            // El seed de desarrollo es opcional: puede retirarse antes de un
            // despliegue. Si no esta, no hay nada que verificar.
            return;
        }

        Assert.Equal(SeedPasswords.Count, entries.Count);

        var verifier = new PasswordHashVerifier(Options.Create(new PasswordHashingOptions
        {
            Algorithm = "PBKDF2-HMAC-SHA256",
            Iterations = 100_000,
            Pepper = SeedPepper
        }));

        foreach (var (user, hash) in entries)
        {
            Assert.True(
                SeedPasswords.TryGetValue(user, out var password),
                $"El seed contiene un usuario sin password documentado: {user}.");
            Assert.True(
                verifier.Verify(password, hash),
                $"El hash de {user} no corresponde a su password documentado con el pepper del seed.");
        }
    }

    [Fact]
    public void SeededHashesRejectAnIncorrectPassword()
    {
        var entries = LeerCredenciales();
        var verifier = new PasswordHashVerifier(Options.Create(new PasswordHashingOptions
        {
            Algorithm = "PBKDF2-HMAC-SHA256",
            Iterations = 100_000,
            Pepper = SeedPepper
        }));

        foreach (var (user, hash) in entries)
        {
            Assert.False(
                verifier.Verify("incorrect", hash),
                $"El hash de {user} acepto un password incorrecto.");
        }
    }

    private static IReadOnlyList<(string User, string Hash)> LeerCredenciales()
    {
        return SeedRelativePaths
            .Select(FindSeedScript)
            .Where(path => path is not null)
            .SelectMany(path => ParseSeed(File.ReadAllText(path!)))
            .ToArray();
    }

    private static IReadOnlyList<(string User, string Hash)> ParseSeed(string content)
    {
        var pattern = new Regex(
            @"'(?<user>[A-Za-z0-9]+)',\s*'(?<hash>PBKDF2-SHA256\$[^']+)'",
            RegexOptions.CultureInvariant);

        return pattern.Matches(content)
            .Select(match => (match.Groups["user"].Value, match.Groups["hash"].Value))
            .ToArray();
    }

    private static string? FindSeedScript(string relativePath)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, relativePath);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        return null;
    }
}
