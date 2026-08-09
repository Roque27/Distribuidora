using System.Security.Cryptography;
using System.Text;
using Distribuidora.Backend.Configuration;
using Microsoft.Extensions.Options;

namespace Distribuidora.Backend.Identity;

public sealed class PasswordHashVerifier
{
    private const string PersistedAlgorithm = "PBKDF2-SHA256";
    private const int MinimumIterations = 1_000;
    private const int MaximumIterations = 1_000_000;
    private const int SaltLength = 16;
    private const int HashLength = 32;
    private readonly PasswordHashingOptions options;
    private readonly string dummyHash;

    public PasswordHashVerifier(IOptions<PasswordHashingOptions> options)
    {
        this.options = options.Value;
        dummyHash = CreateDummyHash(this.options.Iterations);
    }

    public bool Verify(string? password, string? persistedHash)
    {
        if (password is null
            || password.Length > 1024
            || !string.Equals(options.Algorithm, "PBKDF2-HMAC-SHA256", StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(persistedHash)
            || persistedHash.Length > 500)
        {
            return false;
        }

        var parts = persistedHash.Split('$');
        if (parts.Length != 4
            || !string.Equals(parts[0], PersistedAlgorithm, StringComparison.Ordinal)
            || !int.TryParse(parts[1], out var iterations)
            || iterations is < MinimumIterations or > MaximumIterations
            || !TryDecode(parts[2], out var salt)
            || !TryDecode(parts[3], out var expectedHash)
            || salt.Length != SaltLength
            || expectedHash.Length == 0)
        {
            return false;
        }

        var passwordBytes = Encoding.UTF8.GetBytes(password + (options.Pepper ?? string.Empty));
        var derivedHash = Rfc2898DeriveBytes.Pbkdf2(
            passwordBytes,
            salt,
            iterations,
            HashAlgorithmName.SHA256,
            expectedHash.Length);

        try
        {
            return CryptographicOperations.FixedTimeEquals(derivedHash, expectedHash);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passwordBytes);
            CryptographicOperations.ZeroMemory(derivedHash);
            CryptographicOperations.ZeroMemory(expectedHash);
            CryptographicOperations.ZeroMemory(salt);
        }
    }

    public bool VerifyWithDummy(string password)
    {
        return Verify(password, dummyHash);
    }

    /// <summary>
    /// Produce el hash persistido de un password, con un salt aleatorio propio.
    ///
    /// Vive acá y no en una clase aparte porque esta es la que conoce el formato
    /// persistido. Dos clases con las mismas constantes son dos versiones del
    /// formato que van a divergir, y la que divergiría en silencio es la que
    /// escribe: recién se nota cuando alguien no puede iniciar sesión.
    /// </summary>
    public string Hash(string password)
    {
        ArgumentException.ThrowIfNullOrEmpty(password);

        // La misma condición que rechaza Verify. Sin esto, un algoritmo mal
        // configurado produciría hashes que después nadie puede verificar, y el
        // síntoma aparecería recién en el próximo inicio de sesión.
        if (!string.Equals(options.Algorithm, "PBKDF2-HMAC-SHA256", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "Authentication:PasswordHashing:Algorithm no es PBKDF2-HMAC-SHA256.");
        }

        var salt = RandomNumberGenerator.GetBytes(SaltLength);
        var passwordBytes = Encoding.UTF8.GetBytes(password + (options.Pepper ?? string.Empty));
        var derivedHash = Rfc2898DeriveBytes.Pbkdf2(
            passwordBytes,
            salt,
            options.Iterations,
            HashAlgorithmName.SHA256,
            HashLength);

        try
        {
            return string.Join(
                '$',
                PersistedAlgorithm,
                options.Iterations,
                Convert.ToBase64String(salt),
                Convert.ToBase64String(derivedHash));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passwordBytes);
            CryptographicOperations.ZeroMemory(derivedHash);
        }
    }

    private static bool TryDecode(string value, out byte[] bytes)
    {
        try
        {
            bytes = Convert.FromBase64String(value);
            return true;
        }
        catch (FormatException)
        {
            bytes = Array.Empty<byte>();
            return false;
        }
    }

    private static string CreateDummyHash(int iterations)
    {
        return string.Join(
            '$',
            PersistedAlgorithm,
            iterations,
            Convert.ToBase64String(new byte[SaltLength]),
            Convert.ToBase64String(new byte[HashLength]));
    }
}