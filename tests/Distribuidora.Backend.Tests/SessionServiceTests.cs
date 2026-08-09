using System.Security.Cryptography;
using System.Text;
using Distribuidora.Backend.Configuration;
using Distribuidora.Backend.Identity;
using Distribuidora.Backend.Identity.Sessions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;
using SessionConfiguration = Distribuidora.Backend.Configuration.SessionOptions;

namespace Distribuidora.Backend.Tests;

public sealed class SessionServiceTests
{
    [Fact]
    public async Task StartPersistsOnlyTheSha256HashAndReturnsOpaqueToken()
    {
        var repository = new InMemoryUserSessionRepository();
        var generator = new CryptographicRefreshTokenGenerator();
        var service = CreateService(repository, generator, new FixedClock());

        var result = await service.StartAsync(CreateUser());

        var storedHash = Assert.Single(repository.StoredHashes);
        Assert.Equal(
            SHA256.HashData(Encoding.UTF8.GetBytes(result.RefreshToken)),
            storedHash);
        Assert.NotEqual(result.RefreshToken, Encoding.UTF8.GetString(storedHash));
        Assert.DoesNotContain(result.RefreshToken, repository.StoredValues);
        Assert.Equal(43, result.RefreshToken.Length);
    }

    [Fact]
    public async Task RefreshRotatesOnceAndReuseRevokesTheWholeFamily()
    {
        var repository = new InMemoryUserSessionRepository();
        var generator = new SequenceRefreshTokenGenerator(
            "first-token",
            "second-token",
            "third-token",
            "fourth-token");
        var service = CreateService(repository, generator, new FixedClock());
        var started = await service.StartAsync(CreateUser());

        var rotated = await service.RefreshAsync(started.RefreshToken);
        var reused = await service.RefreshAsync(started.RefreshToken);
        var replacementAfterReuse = await service.RefreshAsync(rotated.RefreshToken);

        Assert.Equal(SessionRotationStatus.Rotated, rotated.Status);
        Assert.Equal("second-token", rotated.RefreshToken);
        Assert.Equal(SessionRotationStatus.Reused, reused.Status);
        Assert.Equal(SessionRotationStatus.Invalid, replacementAfterReuse.Status);
        Assert.All(repository.Sessions, session => Assert.NotNull(session.FechaRevocacion));
    }

    [Fact]
    public async Task LogoutAllRevokesSessionsFromTheSameUserOnly()
    {
        var repository = new InMemoryUserSessionRepository();
        var generator = new SequenceRefreshTokenGenerator(
            "user-one",
            "user-two",
            "other-user",
            "unused-one",
            "unused-two",
            "replacement");
        var clock = new FixedClock();
        var service = CreateService(repository, generator, clock);
        var firstUserSession = await service.StartAsync(CreateUser(1));
        var secondUserSession = await service.StartAsync(CreateUser(1));
        var otherUserSession = await service.StartAsync(CreateUser(2));

        await service.RevokeAllForUserAsync(1);

        Assert.Equal(SessionRotationStatus.Invalid, (await service.RefreshAsync(firstUserSession.RefreshToken)).Status);
        Assert.Equal(SessionRotationStatus.Invalid, (await service.RefreshAsync(secondUserSession.RefreshToken)).Status);
        Assert.Equal(SessionRotationStatus.Rotated, (await service.RefreshAsync(otherUserSession.RefreshToken)).Status);
    }

    [Fact]
    public async Task LogoutRevokesOnlyTheProvidedSession()
    {
        var repository = new InMemoryUserSessionRepository();
        var generator = new SequenceRefreshTokenGenerator(
            "current-device",
            "other-device",
            "unused-current",
            "replacement");
        var service = CreateService(repository, generator, new FixedClock());
        var currentDevice = await service.StartAsync(CreateUser());
        var otherDevice = await service.StartAsync(CreateUser());

        await service.LogoutAsync(currentDevice.RefreshToken);

        Assert.Equal(SessionRotationStatus.Invalid, (await service.RefreshAsync(currentDevice.RefreshToken)).Status);
        Assert.Equal(SessionRotationStatus.Rotated, (await service.RefreshAsync(otherDevice.RefreshToken)).Status);
    }

    [Fact]
    public async Task ExpiredSessionCannotBeRefreshed()
    {
        var repository = new InMemoryUserSessionRepository();
        var generator = new SequenceRefreshTokenGenerator("expiring-token", "unused-token");
        var clock = new FixedClock();
        var service = CreateService(repository, generator, clock, inactivityDays: 1, absoluteDays: 2);
        var started = await service.StartAsync(CreateUser());

        clock.UtcNow = clock.UtcNow.AddDays(1).AddSeconds(1);

        var result = await service.RefreshAsync(started.RefreshToken);

        Assert.Equal(SessionRotationStatus.Invalid, result.Status);
    }

    [Fact]
    public async Task AbsoluteExpiryCannotBeExtendedByRotation()
    {
        var repository = new InMemoryUserSessionRepository();
        var generator = new SequenceRefreshTokenGenerator("absolute-token", "unused-token");
        var clock = new FixedClock();
        var service = CreateService(repository, generator, clock, inactivityDays: 30, absoluteDays: 1);
        var started = await service.StartAsync(CreateUser());

        clock.UtcNow = clock.UtcNow.AddDays(1).AddSeconds(1);

        var result = await service.RefreshAsync(started.RefreshToken);

        Assert.Equal(SessionRotationStatus.Invalid, result.Status);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task InactiveUserOrRoleCannotBeRefreshed(bool userActive, bool roleActive)
    {
        var repository = new InMemoryUserSessionRepository();
        var generator = new SequenceRefreshTokenGenerator("inactive-token", "unused-token");
        var service = CreateService(repository, generator, new FixedClock());
        var started = await service.StartAsync(CreateUser() with
        {
            UsuarioActivo = userActive,
            RolActivo = roleActive
        });

        var result = await service.RefreshAsync(started.RefreshToken);

        Assert.Equal(SessionRotationStatus.Invalid, result.Status);
        Assert.All(repository.Sessions, session => Assert.NotNull(session.FechaRevocacion));
    }

    [Fact]
    public void DevelopmentHttpCookieIsNotSecureButProductionCookieIsHostScopedAndSecure()
    {
        var expiry = new DateTimeOffset(2026, 7, 28, 12, 0, 0, TimeSpan.Zero);
        var developmentContext = new DefaultHttpContext();
        var developmentService = new SessionCookieService(new TestHostEnvironment(Environments.Development));

        developmentService.Append(developmentContext, "development-token", expiry);

        var developmentHeader = Assert.Single(developmentContext.Response.Headers.SetCookie.ToArray());
        Assert.Contains("distribuidora-refresh=development-token", developmentHeader, StringComparison.Ordinal);
        Assert.Contains("httponly", developmentHeader, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", developmentHeader, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("secure", developmentHeader, StringComparison.OrdinalIgnoreCase);

        var productionContext = new DefaultHttpContext();
        var productionService = new SessionCookieService(new TestHostEnvironment(Environments.Production));

        productionService.Append(productionContext, "production-token", expiry);

        var productionHeader = Assert.Single(productionContext.Response.Headers.SetCookie.ToArray());
        Assert.Contains("__Host-distribuidora-refresh=production-token", productionHeader, StringComparison.Ordinal);
        Assert.Contains("secure", productionHeader, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/", productionHeader, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void OriginValidatorRejectsUnknownOriginsWhenAnAllowlistExists()
    {
        var validator = new SessionOriginValidator(Options.Create(new CorsOptions
        {
            AllowedOrigins = new[] { "http://localhost:3000" }
        }));
        var allowedRequest = new DefaultHttpContext().Request;
        allowedRequest.Headers.Origin = "http://localhost:3000";
        var rejectedRequest = new DefaultHttpContext().Request;
        rejectedRequest.Headers.Origin = "http://localhost:3001";

        Assert.True(validator.IsAllowed(allowedRequest));
        Assert.False(validator.IsAllowed(rejectedRequest));
    }

    private static SessionService CreateService(
        InMemoryUserSessionRepository repository,
        IRefreshTokenGenerator generator,
        FixedClock clock,
        int inactivityDays = 7,
        int absoluteDays = 30)
    {
        var loggerFactory = LoggerFactory.Create(_ => { });
        return new SessionService(
            repository,
            generator,
            new Sha256RefreshTokenHasher(),
            Options.Create(new SessionConfiguration
            {
                RefreshInactivityDays = inactivityDays,
                RefreshAbsoluteDays = absoluteDays
            }),
            clock,
            loggerFactory.CreateLogger<SessionService>());
    }

    private static AuthenticatedUser CreateUser(int idUsuario = 1)
    {
        return new AuthenticatedUser(
            idUsuario,
            $"User{idUsuario}",
            $"user{idUsuario}@example.local",
            "unused",
            true,
            "CLIENTE",
            true);
    }

    private sealed class SequenceRefreshTokenGenerator(params string[] tokens) : IRefreshTokenGenerator
    {
        private readonly Queue<string> remainingTokens = new(tokens);

        public string Generate()
        {
            return remainingTokens.Dequeue();
        }
    }

    private sealed class FixedClock : ISystemClock
    {
        public DateTimeOffset UtcNow { get; set; } = new(2026, 7, 28, 12, 0, 0, TimeSpan.Zero);
    }

    private sealed class TestHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string ApplicationName { get; set; } = "Tests";

        public string EnvironmentName { get; set; } = environmentName;

        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class InMemoryUserSessionRepository : IUserSessionRepository
    {
        private readonly Dictionary<string, UserSession> sessions = new(StringComparer.Ordinal);

        public IReadOnlyCollection<UserSession> Sessions => sessions.Values;

        public IReadOnlyCollection<byte[]> StoredHashes => sessions.Keys
            .Select(Convert.FromHexString)
            .ToArray();

        public IReadOnlyCollection<string> StoredValues => sessions.Keys;

        public Task CreateAsync(
            UserSession session,
            byte[] refreshTokenHash,
            CancellationToken cancellationToken = default)
        {
            sessions[HashKey(refreshTokenHash)] = session;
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
            if (!sessions.TryGetValue(HashKey(currentRefreshTokenHash), out var current))
            {
                return Task.FromResult(new SessionRotationResult(SessionRotationStatus.Missing, null, null));
            }

            if (current.FechaUso is not null || current.ReemplazadaPor is not null)
            {
                RevokeFamily(current.FamiliaToken, now, "reuso");
                return Task.FromResult(new SessionRotationResult(SessionRotationStatus.Reused, null, null));
            }

            if (current.FechaRevocacion is not null
                || now >= current.FechaExpiracionInactividad
                || now >= current.FechaExpiracionAbsoluta
                || current.User is null
                || !current.User.UsuarioActivo
                || !current.User.RolActivo)
            {
                sessions[HashKey(currentRefreshTokenHash)] = current with
                {
                    FechaRevocacion = now,
                    MotivoRevocacion = "invalida"
                };
                return Task.FromResult(new SessionRotationResult(SessionRotationStatus.Invalid, null, null));
            }

            var replacementExpiry = requestedInactivityExpiry < current.FechaExpiracionAbsoluta
                ? requestedInactivityExpiry
                : current.FechaExpiracionAbsoluta;
            var replacement = new UserSession(
                replacementSessionId,
                current.IdUsuario,
                current.FamiliaToken,
                now,
                replacementExpiry,
                current.FechaExpiracionAbsoluta,
                null,
                null,
                null,
                null,
                current.User);
            sessions[HashKey(replacementRefreshTokenHash)] = replacement;
            sessions[HashKey(currentRefreshTokenHash)] = current with
            {
                FechaUso = now,
                ReemplazadaPor = replacementSessionId
            };
            return Task.FromResult(new SessionRotationResult(
                SessionRotationStatus.Rotated,
                current.User,
                replacementExpiry));
        }

        public Task RevokeByRefreshTokenHashAsync(
            byte[] refreshTokenHash,
            DateTimeOffset now,
            string reason,
            CancellationToken cancellationToken = default)
        {
            var key = HashKey(refreshTokenHash);
            if (sessions.TryGetValue(key, out var session) && session.FechaRevocacion is null)
            {
                sessions[key] = session with
                {
                    FechaRevocacion = now,
                    MotivoRevocacion = reason
                };
            }

            return Task.CompletedTask;
        }

        public Task RevokeAllForUserExceptAsync(
            int idUsuario,
            byte[] refreshTokenHashConservado,
            DateTimeOffset now,
            string reason,
            CancellationToken cancellationToken = default)
        {
            var conservado = Convert.ToHexString(refreshTokenHashConservado);
            foreach (var entry in sessions.ToArray())
            {
                if (entry.Value.IdUsuario == idUsuario
                    && entry.Value.FechaRevocacion is null
                    && !string.Equals(entry.Key, conservado, StringComparison.Ordinal))
                {
                    sessions[entry.Key] = entry.Value with
                    {
                        FechaRevocacion = now,
                        MotivoRevocacion = reason
                    };
                }
            }

            return Task.CompletedTask;
        }

        public Task RevokeAllForUserAsync(
            int idUsuario,
            DateTimeOffset now,
            string reason,
            CancellationToken cancellationToken = default)
        {
            foreach (var entry in sessions.ToArray())
            {
                if (entry.Value.IdUsuario == idUsuario && entry.Value.FechaRevocacion is null)
                {
                    sessions[entry.Key] = entry.Value with
                    {
                        FechaRevocacion = now,
                        MotivoRevocacion = reason
                    };
                }
            }

            return Task.CompletedTask;
        }

        public Task<int> DeleteExpiredAsync(
            DateTimeOffset retentionCutoff,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(0);
        }

        private void RevokeFamily(Guid familyToken, DateTimeOffset now, string reason)
        {
            foreach (var entry in sessions.ToArray())
            {
                if (entry.Value.FamiliaToken == familyToken && entry.Value.FechaRevocacion is null)
                {
                    sessions[entry.Key] = entry.Value with
                    {
                        FechaRevocacion = now,
                        MotivoRevocacion = reason
                    };
                }
            }
        }

        private static string HashKey(byte[] hash)
        {
            return Convert.ToHexString(hash);
        }
    }
}