using System.Security.Cryptography;
using System.Text;
using Distribuidora.Backend.Configuration;
using Distribuidora.Backend.Identity;
using Microsoft.Extensions.Options;
using Xunit;

namespace Distribuidora.Backend.Tests;

public sealed class IdentityHashingTests
{
    [Fact]
    public void VerifiesPasswordUsingPersistedPbkdf2FormatAndPepper()
    {
        const string password = "Passw0rd!";
        const string pepper = "test-only-pepper";
        var salt = Encoding.UTF8.GetBytes("0123456789abcdef");
        var expected = Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(password + pepper),
            salt,
            100_000,
            HashAlgorithmName.SHA256,
            32);
        var hash = $"PBKDF2-SHA256$100000${Convert.ToBase64String(salt)}${Convert.ToBase64String(expected)}";
        var verifier = CreateVerifier(pepper);

        Assert.True(verifier.Verify(password, hash));
        Assert.False(verifier.Verify("incorrect", hash));
    }

    [Fact]
    public void RejectsMalformedAndOutOfRangeHashesBeforeDerivation()
    {
        var verifier = CreateVerifier("test-only-pepper");

        Assert.False(verifier.Verify("password", "not-a-pbkdf2-hash"));
        Assert.False(verifier.Verify(
            "password",
            "PBKDF2-SHA256$1000001$AAAAAAAAAAAAAAAAAAAAAA==$AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA="));
    }

    [Fact]
    public void DummyVerificationNeverMatchesTheSuppliedPassword()
    {
        var verifier = CreateVerifier("test-only-pepper");

        Assert.False(verifier.VerifyWithDummy("password"));
    }

    private static PasswordHashVerifier CreateVerifier(string pepper)
    {
        return new PasswordHashVerifier(Options.Create(new PasswordHashingOptions
        {
            Algorithm = "PBKDF2-HMAC-SHA256",
            Iterations = 100_000,
            Pepper = pepper
        }));
    }
}