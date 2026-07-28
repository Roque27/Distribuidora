namespace Distribuidora.Backend.Identity;

public sealed class AuthenticationService
{
    private readonly IUserAuthenticationRepository repository;
    private readonly PasswordHashVerifier passwordHashVerifier;

    public AuthenticationService(
        IUserAuthenticationRepository repository,
        PasswordHashVerifier passwordHashVerifier)
    {
        this.repository = repository;
        this.passwordHashVerifier = passwordHashVerifier;
    }

    public async Task<AuthenticatedUser?> AuthenticateAsync(
        string identifier,
        string password,
        CancellationToken cancellationToken = default)
    {
        var normalizedIdentifier = identifier.Trim();
        var user = await repository.FindByIdentifierAsync(normalizedIdentifier, cancellationToken);
        if (user is null)
        {
            passwordHashVerifier.VerifyWithDummy(password);
            return null;
        }

        var passwordValid = passwordHashVerifier.Verify(password, user.PasswordHash);
        if (!passwordValid || !user.UsuarioActivo || !user.RolActivo)
        {
            return null;
        }

        return user;
    }
}