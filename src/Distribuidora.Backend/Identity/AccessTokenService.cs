using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Distribuidora.Backend.Configuration;
using Distribuidora.Backend.Identity.Sessions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Distribuidora.Backend.Identity;

public interface ISystemClock
{
    DateTimeOffset UtcNow { get; }
}

public sealed class SystemClock : ISystemClock
{
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
}

public sealed record AccessTokenResult(string Token, int ExpiresIn);

public sealed class AccessTokenService
{
    /// <summary>
    /// Claim que marca una credencial temporal sin cambiar. La puerta de US020
    /// lo lee para rechazar todo lo que no sea el cambio de password.
    /// </summary>
    public const string CredencialPendiente = "pwd_pendiente";

    private readonly JwtOptions options;
    private readonly ISystemClock clock;
    private readonly SigningCredentials signingCredentials;

    public AccessTokenService(IOptions<JwtOptions> options, ISystemClock clock)
    {
        this.options = options.Value;
        this.clock = clock;
        signingCredentials = new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(this.options.SigningKey ?? string.Empty)),
            SecurityAlgorithms.HmacSha256);
    }

    public AccessTokenResult Create(AuthenticatedUser user)
    {
        return Create(new SessionUser(
            user.IdUsuario,
            user.NombreUsuario,
            user.Email,
            user.CodigoRol,
            user.UsuarioActivo,
            user.RolActivo,
            user.CredencialPendiente));
    }

    public AccessTokenResult Create(SessionUser user)
    {
        var now = clock.UtcNow;
        var expires = now.AddMinutes(options.AccessTokenMinutes);
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.IdUsuario.ToString(CultureInfo.InvariantCulture)),
            new("name", user.NombreUsuario),
            new(JwtRegisteredClaimNames.Email, user.Email),
            new("role", user.CodigoRol),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
            new(
                JwtRegisteredClaimNames.Iat,
                now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
                ClaimValueTypes.Integer64)
        };

        // El claim solo aparece cuando hay algo pendiente. Un claim que dice
        // "false" obliga a distinguir ausente de negativo, y un token viejo sin
        // el claim se leería como pendiente o como no pendiente según quién lo
        // interprete.
        if (user.CredencialPendiente)
        {
            claims.Add(new Claim(CredencialPendiente, "1"));
        }
        var token = new JwtSecurityToken(
            issuer: options.Issuer,
            audience: options.Audience,
            claims: claims,
            notBefore: now.UtcDateTime,
            expires: expires.UtcDateTime,
            signingCredentials: signingCredentials);

        return new AccessTokenResult(
            new JwtSecurityTokenHandler().WriteToken(token),
            checked((int)(expires - now).TotalSeconds));
    }
}