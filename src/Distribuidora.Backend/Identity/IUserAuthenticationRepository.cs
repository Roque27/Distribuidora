namespace Distribuidora.Backend.Identity;

public interface IUserAuthenticationRepository
{
    Task<AuthenticatedUser?> FindByIdentifierAsync(
        string identifier,
        CancellationToken cancellationToken = default);
}