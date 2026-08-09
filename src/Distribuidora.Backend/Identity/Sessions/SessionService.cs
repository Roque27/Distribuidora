using Distribuidora.Backend.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SessionConfiguration = Distribuidora.Backend.Configuration.SessionOptions;

namespace Distribuidora.Backend.Identity.Sessions;

public sealed record SessionStartResult(
    string RefreshToken,
    DateTimeOffset RefreshExpiresAt);

public sealed record SessionRefreshResult(
    SessionRotationStatus Status,
    SessionUser? User,
    string? RefreshToken,
    DateTimeOffset? RefreshExpiresAt);

public sealed class SessionService
{
    private readonly IUserSessionRepository repository;
    private readonly IRefreshTokenGenerator tokenGenerator;
    private readonly IRefreshTokenHasher tokenHasher;
    private readonly SessionConfiguration options;
    private readonly ISystemClock clock;
    private readonly ILogger<SessionService> logger;

    public SessionService(
        IUserSessionRepository repository,
        IRefreshTokenGenerator tokenGenerator,
        IRefreshTokenHasher tokenHasher,
        IOptions<SessionConfiguration> options,
        ISystemClock clock,
        ILogger<SessionService> logger)
    {
        this.repository = repository;
        this.tokenGenerator = tokenGenerator;
        this.tokenHasher = tokenHasher;
        this.options = options.Value;
        this.clock = clock;
        this.logger = logger;
    }

    public async Task<SessionStartResult> StartAsync(
        AuthenticatedUser user,
        CancellationToken cancellationToken = default)
    {
        var now = clock.UtcNow;
        var absoluteExpiry = now.AddDays(options.RefreshAbsoluteDays);
        var inactivityExpiry = Min(
            now.AddDays(options.RefreshInactivityDays),
            absoluteExpiry);
        var refreshToken = tokenGenerator.Generate();
        var session = new UserSession(
            Guid.NewGuid(),
            user.IdUsuario,
            Guid.NewGuid(),
            now,
            inactivityExpiry,
            absoluteExpiry,
            null,
            null,
            null,
            null,
            new SessionUser(
                user.IdUsuario,
                user.NombreUsuario,
                user.Email,
                user.CodigoRol,
                user.UsuarioActivo,
                user.RolActivo));

        await repository.CreateAsync(
            session,
            tokenHasher.Hash(refreshToken),
            cancellationToken);

        return new SessionStartResult(refreshToken, inactivityExpiry);
    }

    public async Task<SessionRefreshResult> RefreshAsync(
        string? refreshToken,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
        {
            return new SessionRefreshResult(SessionRotationStatus.Missing, null, null, null);
        }

        var now = clock.UtcNow;
        var replacementToken = tokenGenerator.Generate();
        var result = await repository.RotateAsync(
            tokenHasher.Hash(refreshToken),
            Guid.NewGuid(),
            tokenHasher.Hash(replacementToken),
            now,
            now.AddDays(options.RefreshInactivityDays),
            cancellationToken);

        if (result.Status == SessionRotationStatus.Reused)
        {
            logger.LogWarning("Refresh token reuse detected; the affected session family was revoked.");
        }

        return new SessionRefreshResult(
            result.Status,
            result.User,
            result.Status == SessionRotationStatus.Rotated ? replacementToken : null,
            result.RefreshExpiresAt);
    }

    public Task LogoutAsync(
        string? refreshToken,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
        {
            return Task.CompletedTask;
        }

        return repository.RevokeByRefreshTokenHashAsync(
            tokenHasher.Hash(refreshToken),
            clock.UtcNow,
            "logout",
            cancellationToken);
    }

    public Task RevokeAllForUserAsync(
        int idUsuario,
        CancellationToken cancellationToken = default)
    {
        return repository.RevokeAllForUserAsync(
            idUsuario,
            clock.UtcNow,
            "logout_all",
            cancellationToken);
    }

    /// <summary>
    /// Invalida las credenciales de un usuario desde afuera: reseteo
    /// administrativo, inactivación o cambio de rol. El motivo queda en la
    /// sesión para que la auditoría distinga esto de un cierre de sesión.
    /// </summary>
    public Task RevokeAllForUserAsync(
        int idUsuario,
        string reason,
        CancellationToken cancellationToken = default)
    {
        return repository.RevokeAllForUserAsync(idUsuario, clock.UtcNow, reason, cancellationToken);
    }

    /// <summary>
    /// Echa a los demás dispositivos y deja viva la sesión que originó el
    /// cambio. Si el request no trae refresh token no hay nada que conservar y
    /// se revoca todo: es más seguro cortar de más que dejar viva una sesión que
    /// no se pudo identificar.
    /// </summary>
    public Task RevokeAllForUserExceptCurrentAsync(
        int idUsuario,
        string? refreshTokenActual,
        string reason,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(refreshTokenActual))
        {
            return repository.RevokeAllForUserAsync(idUsuario, clock.UtcNow, reason, cancellationToken);
        }

        return repository.RevokeAllForUserExceptAsync(
            idUsuario,
            tokenHasher.Hash(refreshTokenActual),
            clock.UtcNow,
            reason,
            cancellationToken);
    }

    public Task<int> DeleteExpiredAsync(CancellationToken cancellationToken = default)
    {
        return repository.DeleteExpiredAsync(
            clock.UtcNow.AddDays(-options.SessionRetentionDays),
            cancellationToken);
    }

    private static DateTimeOffset Min(DateTimeOffset left, DateTimeOffset right)
    {
        return left <= right ? left : right;
    }
}