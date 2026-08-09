using System.IdentityModel.Tokens.Jwt;
using System.Security.Cryptography;
using System.Text;
using Distribuidora.Backend.Configuration;
using Distribuidora.Backend.Identity;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace Distribuidora.Backend.Tests;

public sealed class IdentityTokenAndAuthenticationTests
{
    [Fact]
    public void AccessTokenContainsRequiredClaimsAndValidSignature()
    {
        var clock = new FixedClock(new DateTimeOffset(2026, 7, 28, 12, 0, 0, TimeSpan.Zero));
        var options = new JwtOptions
        {
            Issuer = "distribuidora-api",
            Audience = "distribuidora-clients",
            SigningKey = "01234567890123456789012345678901",
            AccessTokenMinutes = 15
        };
        var service = new AccessTokenService(Options.Create(options), clock);
        var user = new AuthenticatedUser(
            7,
            "Vendedor27",
            "vendedor27@distribuidora.local",
            "unused-in-token-test",
            true,
            "VENDEDOR",
            true);

        var result = service.Create(user);
        var handler = new JwtSecurityTokenHandler();
        var principal = handler.ValidateToken(
            result.Token,
            new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidIssuer = options.Issuer,
                ValidateAudience = true,
                ValidAudience = options.Audience,
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(options.SigningKey)),
                ValidateLifetime = true,
                ClockSkew = TimeSpan.Zero,
                LifetimeValidator = (_, expires, _, _) => expires > clock.UtcNow.UtcDateTime
            },
            out _);
        var token = handler.ReadJwtToken(result.Token);

        Assert.Equal(900, result.ExpiresIn);
        Assert.Equal("7", token.Claims.Single(claim => claim.Type == JwtRegisteredClaimNames.Sub).Value);
        Assert.Equal("Vendedor27", token.Claims.Single(claim => claim.Type == "name").Value);
        Assert.Equal("vendedor27@distribuidora.local", token.Claims.Single(claim => claim.Type == JwtRegisteredClaimNames.Email).Value);
        Assert.Equal("VENDEDOR", token.Claims.Single(claim => claim.Type == "role").Value);
        Assert.NotEmpty(token.Claims.Single(claim => claim.Type == JwtRegisteredClaimNames.Jti).Value);
        Assert.NotNull(token.Claims.Single(claim => claim.Type == JwtRegisteredClaimNames.Iat));
        Assert.True(token.ValidTo > clock.UtcNow.UtcDateTime);
        Assert.NotNull(principal.Identity);
    }

    [Fact]
    public void LoginLimiterRejectsTheSixthAttemptForTheSameIpAndIdentifier()
    {
        var limiter = new LoginAttemptLimiter(Options.Create(new LoginRateLimitOptions
        {
            MaxAttemptsPerIdentifier = 5,
            GlobalMaxAttemptsPerIp = 100,
            WindowSeconds = 60
        }));

        Assert.All(Enumerable.Range(0, 5), _ => Assert.True(limiter.TryAcquire("127.0.0.1", "User")));
        Assert.False(limiter.TryAcquire("127.0.0.1", "User"));
        Assert.True(limiter.TryAcquire("127.0.0.1", "OtherUser"));
    }

    [Fact]
    public async Task InactiveUserIsRejectedWithTheSameAuthenticationResult()
    {
        var repository = new StubUserRepository(new AuthenticatedUser(
            1,
            "User",
            "user@example.local",
            CreateHash("Passw0rd!", "pepper"),
            false,
            "CLIENTE",
            true));
        var service = new AuthenticationService(
            repository,
            new PasswordHashVerifier(Options.Create(CreateHashingOptions("pepper"))),
            new SystemClock());

        var result = await service.AuthenticateAsync("USER", "Passw0rd!");

        Assert.Null(result);
    }

    private static PasswordHashingOptions CreateHashingOptions(string pepper)
    {
        return new PasswordHashingOptions
        {
            Algorithm = "PBKDF2-HMAC-SHA256",
            Iterations = 100_000,
            Pepper = pepper
        };
    }

    private static string CreateHash(string password, string pepper)
    {
        var salt = Encoding.UTF8.GetBytes("0123456789abcdef");
        var hash = Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(password + pepper),
            salt,
            100_000,
            HashAlgorithmName.SHA256,
            32);
        return $"PBKDF2-SHA256$100000${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    private sealed class FixedClock : ISystemClock
    {
        public FixedClock(DateTimeOffset utcNow)
        {
            UtcNow = utcNow;
        }

        public DateTimeOffset UtcNow { get; }
    }

    private sealed class StubUserRepository : IUserAuthenticationRepository
    {
        private readonly AuthenticatedUser user;

        public StubUserRepository(AuthenticatedUser user)
        {
            this.user = user;
        }

        public Task<AuthenticatedUser?> FindByIdentifierAsync(
            string identifier,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult<AuthenticatedUser?>(user);
        }
    }
}