using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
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

public sealed class AuthControllerTests
{
    [Fact]
    public void MeReturnsOnlyTheSafeAuthenticatedUserSummary()
    {
        var controller = CreateController(new ClaimsPrincipal(new ClaimsIdentity(
            new[]
            {
                new Claim(JwtRegisteredClaimNames.Sub, "7"),
                new Claim("name", "Vendedor27"),
                new Claim(JwtRegisteredClaimNames.Email, "vendedor27@distribuidora.local"),
                new Claim("role", RoleCodes.Vendedor)
            },
            "Bearer")));

        var result = controller.Me();
        var response = Assert.IsType<OkObjectResult>(result.Result);
        var summary = Assert.IsType<LoginUserSummary>(response.Value);

        Assert.Equal(7, summary.IdUsuario);
        Assert.Equal("Vendedor27", summary.NombreUsuario);
        Assert.Equal("vendedor27@distribuidora.local", summary.Email);
        Assert.Equal(RoleCodes.Vendedor, summary.CodigoRol);
    }

    [Fact]
    public void MeRejectsAnIdentityWithoutRequiredClaims()
    {
        var controller = CreateController(new ClaimsPrincipal(new ClaimsIdentity(
            new[]
            {
                new Claim(JwtRegisteredClaimNames.Sub, "7"),
                new Claim("name", "Vendedor27"),
                new Claim(JwtRegisteredClaimNames.Email, "vendedor27@distribuidora.local")
            },
            "Bearer")));

        var result = controller.Me();
        var response = Assert.IsType<UnauthorizedObjectResult>(result.Result);
        var problem = Assert.IsType<ProblemDetails>(response.Value);

        Assert.Equal(StatusCodes.Status401Unauthorized, problem.Status);
    }

    [Fact]
    public void MeRejectsAnUnknownRole()
    {
        var controller = CreateController(new ClaimsPrincipal(new ClaimsIdentity(
            new[]
            {
                new Claim(JwtRegisteredClaimNames.Sub, "7"),
                new Claim("name", "Unknown"),
                new Claim(JwtRegisteredClaimNames.Email, "unknown@distribuidora.local"),
                new Claim("role", "ROL_DESCONOCIDO")
            },
            "Bearer")));

        var result = controller.Me();

        Assert.IsType<ForbidResult>(result.Result);
    }

    private static AuthController CreateController(ClaimsPrincipal principal)
    {
        var hashingOptions = Options.Create(new PasswordHashingOptions
        {
            Algorithm = "PBKDF2-HMAC-SHA256",
            Iterations = 100_000,
            Pepper = "test-pepper"
        });
        var authenticationService = new AuthenticationService(
            new EmptyUserRepository(),
            new PasswordHashVerifier(hashingOptions),
            new SystemClock());
        var tokenOptions = Options.Create(new JwtOptions
        {
            Issuer = "test-issuer",
            Audience = "test-audience",
            SigningKey = "01234567890123456789012345678901",
            AccessTokenMinutes = 15
        });
        var accessTokenService = new AccessTokenService(tokenOptions, new SystemClock());
        var limiter = new LoginAttemptLimiter(Options.Create(new LoginRateLimitOptions()));
        var loggerFactory = LoggerFactory.Create(_ => { });
        var sessionService = new SessionService(
            new EmptyUserSessionRepository(),
            new FixedRefreshTokenGenerator(),
            new Sha256RefreshTokenHasher(),
            Options.Create(new SessionOptions()),
            new SystemClock(),
            loggerFactory.CreateLogger<SessionService>());
        var cookieService = new SessionCookieService(new TestHostEnvironment());
        var originValidator = new SessionOriginValidator(Options.Create(new CorsOptions()));
        var controller = new AuthController(
            authenticationService,
            accessTokenService,
            limiter,
            sessionService,
            cookieService,
            originValidator)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = principal
                }
            }
        };

        return controller;
    }

    private sealed class EmptyUserRepository : IUserAuthenticationRepository
    {
        public Task<AuthenticatedUser?> FindByIdentifierAsync(
            string identifier,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult<AuthenticatedUser?>(null);
        }
    }

    private sealed class EmptyUserSessionRepository : IUserSessionRepository
    {
        public Task CreateAsync(
            UserSession session,
            byte[] refreshTokenHash,
            CancellationToken cancellationToken = default)
        {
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
            return Task.FromResult(new SessionRotationResult(
                SessionRotationStatus.Missing,
                null,
                null));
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

    private sealed class FixedRefreshTokenGenerator : IRefreshTokenGenerator
    {
        public string Generate()
        {
            return "test-refresh-token";
        }
    }

    private sealed class TestHostEnvironment : IHostEnvironment
    {
        public string ApplicationName { get; set; } = "Tests";

        public string EnvironmentName { get; set; } = Environments.Development;

        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}