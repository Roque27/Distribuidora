namespace Distribuidora.Backend.Identity.Sessions;

public sealed record SessionUser(
    int IdUsuario,
    string NombreUsuario,
    string Email,
    string CodigoRol,
    bool UsuarioActivo,
    bool RolActivo);

public sealed record UserSession(
    Guid IdSesion,
    int IdUsuario,
    Guid FamiliaToken,
    DateTimeOffset FechaCreacion,
    DateTimeOffset FechaExpiracionInactividad,
    DateTimeOffset FechaExpiracionAbsoluta,
    DateTimeOffset? FechaUso,
    DateTimeOffset? FechaRevocacion,
    string? MotivoRevocacion,
    Guid? ReemplazadaPor,
    SessionUser? User);

public enum SessionRotationStatus
{
    Missing,
    Invalid,
    Reused,
    Rotated
}

public sealed record SessionRotationResult(
    SessionRotationStatus Status,
    SessionUser? User,
    DateTimeOffset? RefreshExpiresAt);

public interface IUserSessionRepository
{
    Task CreateAsync(
        UserSession session,
        byte[] refreshTokenHash,
        CancellationToken cancellationToken = default);

    Task<SessionRotationResult> RotateAsync(
        byte[] currentRefreshTokenHash,
        Guid replacementSessionId,
        byte[] replacementRefreshTokenHash,
        DateTimeOffset now,
        DateTimeOffset requestedInactivityExpiry,
        CancellationToken cancellationToken = default);

    Task RevokeByRefreshTokenHashAsync(
        byte[] refreshTokenHash,
        DateTimeOffset now,
        string reason,
        CancellationToken cancellationToken = default);

    Task RevokeAllForUserAsync(
        int idUsuario,
        DateTimeOffset now,
        string reason,
        CancellationToken cancellationToken = default);

    Task<int> DeleteExpiredAsync(
        DateTimeOffset retentionCutoff,
        CancellationToken cancellationToken = default);
}