namespace Distribuidora.Backend.Identity;

public sealed class AuthenticationService
{
    private readonly IUserAuthenticationRepository repository;
    private readonly PasswordHashVerifier passwordHashVerifier;
    private readonly ISystemClock clock;

    public AuthenticationService(
        IUserAuthenticationRepository repository,
        PasswordHashVerifier passwordHashVerifier,
        ISystemClock clock)
    {
        this.repository = repository;
        this.passwordHashVerifier = passwordHashVerifier;
        this.clock = clock;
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

        // Una credencial temporal vencida no autentica y exige un reseteo nuevo.
        // Se comprueba después de verificar el password y no antes: adelantarlo
        // convertiría el vencimiento en un oráculo que responde distinto según si
        // el password era correcto.
        if (user.CredencialPendiente
            && user.CredencialExpira is { } vencimiento
            && clock.UtcNow >= vencimiento)
        {
            return null;
        }

        return user;
    }
}
