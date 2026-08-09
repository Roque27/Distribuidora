namespace Distribuidora.Backend.Identity.Sessions;

public sealed record SessionUser(
    int IdUsuario,
    string NombreUsuario,
    string Email,
    string CodigoRol,
    bool UsuarioActivo,
    bool RolActivo,

    /// <summary>
    /// Se relee de la base en cada renovación. Un token emitido antes de un
    /// reseteo administrativo no puede saber que la credencial quedó pendiente;
    /// la renovación es donde eso se corrige, igual que con el cambio de rol.
    /// </summary>
    bool CredencialPendiente = false);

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

    /// <summary>
    /// Revoca todas las sesiones del usuario salvo la identificada por el
    /// refresh token informado. Es lo que necesita el cambio de password propio:
    /// echa a los demás dispositivos sin echar a quien está haciendo el cambio.
    /// La excepción se expresa por hash de token y no por identificador de
    /// sesión porque es lo único que el request trae.
    /// </summary>
    Task RevokeAllForUserExceptAsync(
        int idUsuario,
        byte[] refreshTokenHashConservado,
        DateTimeOffset now,
        string reason,
        CancellationToken cancellationToken = default);

    Task<int> DeleteExpiredAsync(
        DateTimeOffset retentionCutoff,
        CancellationToken cancellationToken = default);
}