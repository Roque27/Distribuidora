using System.Security.Cryptography;
using System.Text;
using Distribuidora.Backend.Configuration;
using Distribuidora.Backend.Controllers;
using Distribuidora.Backend.Identity;
using Distribuidora.Backend.Identity.Sessions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace Distribuidora.Backend.Tests;

public sealed class SessionControllerTests
{
    [Fact]
    public async Task SuccessfulLoginStoresAHashAndReturnsRefreshOnlyInCookie()
    {
        const string password = "Passw0rd!";
        const string refreshToken = "test-refresh-token";
        var user = new AuthenticatedUser(
            7,
            "Vendedor27",
            "vendedor27@distribuidora.local",
            CreateHash(password, "test-pepper"),
            true,
            "VENDEDOR",
            true);
        var sessionRepository = new CapturingUserSessionRepository();
        var controller = CreateController(user, sessionRepository, refreshToken);

        var result = await controller.Login(
            new LoginRequest
            {
                Identifier = "Vendedor27",
                Password = password
            },
            CancellationToken.None);

        var response = Assert.IsType<OkObjectResult>(result.Result);
        var loginResponse = Assert.IsType<LoginResponse>(response.Value);
        var cookieHeader = Assert.Single(controller.Response.Headers.SetCookie.ToArray());

        Assert.NotNull(sessionRepository.CreatedSession);
        Assert.Equal(
            SHA256.HashData(Encoding.UTF8.GetBytes(refreshToken)),
            sessionRepository.CreatedHash);
        Assert.Contains("distribuidora-refresh=test-refresh-token", cookieHeader, StringComparison.Ordinal);
        Assert.Contains("httponly", cookieHeader, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("RefreshToken", string.Join('|', loginResponse.GetType().GetProperties().Select(property => property.Name)), StringComparison.Ordinal);
        Assert.DoesNotContain(refreshToken, System.Text.Json.JsonSerializer.Serialize(loginResponse), StringComparison.Ordinal);
    }

    private static AuthController CreateController(
        AuthenticatedUser user,
        CapturingUserSessionRepository sessionRepository,
        string refreshToken)
    {
        var configuration = new Configuration.PasswordHashingOptions
        {
            Algorithm = "PBKDF2-HMAC-SHA256",
            Iterations = 100_000,
            Pepper = "test-pepper"
        };
        var authenticationService = new AuthenticationService(
            new CapturingUserAuthenticationRepository(user),
            new PasswordHashVerifier(Options.Create(configuration)),
            new SystemClock());
        var accessTokenService = new AccessTokenService(
            Options.Create(new JwtOptions
            {
                Issuer = "test-issuer",
                Audience = "test-audience",
                SigningKey = "01234567890123456789012345678901",
                AccessTokenMinutes = 15
            }),
            new FixedClock());
        var loggerFactory = LoggerFactory.Create(_ => { });
        var sessionService = new SessionService(
            sessionRepository,
            new FixedRefreshTokenGenerator(refreshToken),
            new Sha256RefreshTokenHasher(),
            Options.Create(new SessionOptions()),
            new FixedClock(),
            loggerFactory.CreateLogger<SessionService>());
        var httpContext = new DefaultHttpContext();
        var controller = new AuthController(
            authenticationService,
            accessTokenService,
            new LoginAttemptLimiter(Options.Create(new LoginRateLimitOptions())),
            sessionService,
            new SessionCookieService(new TestHostEnvironment()),
            new SessionOriginValidator(Options.Create(new CorsOptions())))
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = httpContext
            }
        };

        return controller;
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

    private sealed class CapturingUserAuthenticationRepository(AuthenticatedUser user) : IUserAuthenticationRepository
    {
        public Task<AuthenticatedUser?> FindByIdentifierAsync(
            string identifier,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult<AuthenticatedUser?>(user);
        }
    }

    private sealed class CapturingUserSessionRepository : IUserSessionRepository
    {
        public UserSession? CreatedSession { get; private set; }

        public byte[]? CreatedHash { get; private set; }

        public Task CreateAsync(
            UserSession session,
            byte[] refreshTokenHash,
            CancellationToken cancellationToken = default)
        {
            CreatedSession = session;
            CreatedHash = refreshTokenHash;
            return Task.CompletedTask;
        }

        public Task<SessionRotationResult> RotateAsync(
            byte[] currentRefreshTokenHash,
            Guid replacementSessionId,
            byte[] replacementRefreshTokenHash,
            DateTimeOffset now,
            DateTimeOffset requestedInactivityExpiry,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new SessionRotationResult(SessionRotationStatus.Missing, null, null));
        }

        public Task RevokeByRefreshTokenHashAsync(
            byte[] refreshTokenHash,
            DateTimeOffset now,
            string reason,
            CancellationToken cancellationToken = default)
        {
            return Task.CompletedTask;
        }

        public Task RevokeAllForUserAsync(
            int idUsuario,
            DateTimeOffset now,
            string reason,
            CancellationToken cancellationToken = default)
        {
            return Task.CompletedTask;
        }

        public Task RevokeAllForUserExceptAsync(
            int idUsuario,
            byte[] refreshTokenHashConservado,
            DateTimeOffset now,
            string reason,
            CancellationToken cancellationToken = default)
        {
            return Task.CompletedTask;
        }

        public Task<int> DeleteExpiredAsync(
            DateTimeOffset retentionCutoff,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(0);
        }
    }

    private sealed class FixedRefreshTokenGenerator(string token) : IRefreshTokenGenerator
    {
        public string Generate()
        {
            return token;
        }
    }

    private sealed class FixedClock : ISystemClock
    {
        public DateTimeOffset UtcNow => new(2026, 7, 28, 12, 0, 0, TimeSpan.Zero);
    }

    private sealed class TestHostEnvironment : IHostEnvironment
    {
        public string ApplicationName { get; set; } = "Tests";

        public string EnvironmentName { get; set; } = Environments.Development;

        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}