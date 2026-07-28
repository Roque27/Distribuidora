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
            user.RolActivo));
    }

    public AccessTokenResult Create(SessionUser user)
    {
        var now = clock.UtcNow;
        var expires = now.AddMinutes(options.AccessTokenMinutes);
        var claims = new[]
        {
            new Claim(JwtRegisteredClaimNames.Sub, user.IdUsuario.ToString(CultureInfo.InvariantCulture)),
            new Claim("name", user.NombreUsuario),
            new Claim(JwtRegisteredClaimNames.Email, user.Email),
            new Claim("role", user.CodigoRol),
            new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
            new Claim(
                JwtRegisteredClaimNames.Iat,
                now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
                ClaimValueTypes.Integer64)
        };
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