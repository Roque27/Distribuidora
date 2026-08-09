using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Distribuidora.Backend.Authorization;
using Distribuidora.Backend.Identity;
using Distribuidora.Backend.Identity.Sessions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Distribuidora.Backend.Controllers;

// Exento de la puerta de credencial pendiente. Renovar, cerrar sesión y saber
// quién sos son las tres cosas que un frontend necesita justamente para
// mostrarle a alguien la pantalla de cambio obligatorio. Iniciar sesión ya es
// anónimo, así que la puerta nunca lo ve.
[ApiController]
[Route("api/auth")]
[PermiteCredencialPendiente]
public sealed class AuthController : ControllerBase
{
    private readonly AuthenticationService authenticationService;
    private readonly AccessTokenService accessTokenService;
    private readonly LoginAttemptLimiter loginAttemptLimiter;
    private readonly SessionService sessionService;
    private readonly SessionCookieService sessionCookieService;
    private readonly SessionOriginValidator sessionOriginValidator;

    public AuthController(
        AuthenticationService authenticationService,
        AccessTokenService accessTokenService,
        LoginAttemptLimiter loginAttemptLimiter,
        SessionService sessionService,
        SessionCookieService sessionCookieService,
        SessionOriginValidator sessionOriginValidator)
    {
        this.authenticationService = authenticationService;
        this.accessTokenService = accessTokenService;
        this.loginAttemptLimiter = loginAttemptLimiter;
        this.sessionService = sessionService;
        this.sessionCookieService = sessionCookieService;
        this.sessionOriginValidator = sessionOriginValidator;
    }

    [AllowAnonymous]
    [HttpPost("login")]
    [ProducesResponseType(typeof(LoginResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<LoginResponse>> Login(
        LoginRequest request,
        CancellationToken cancellationToken)
    {
        if (!sessionOriginValidator.IsAllowed(Request))
        {
            return ForbiddenProblem();
        }

        if (!ModelState.IsValid || request.Identifier is null || request.Password is null)
        {
            return ValidationProblem(ModelState);
        }

        var remoteIp = HttpContext.Connection.RemoteIpAddress?.ToString();
        if (!loginAttemptLimiter.TryAcquire(remoteIp, request.Identifier))
        {
            return StatusCode(StatusCodes.Status429TooManyRequests, new ProblemDetails
            {
                Status = StatusCodes.Status429TooManyRequests,
                Title = "Too many login attempts."
            });
        }

        var user = await authenticationService.AuthenticateAsync(
            request.Identifier,
            request.Password,
            cancellationToken);
        if (user is null)
        {
            return Unauthorized(new ProblemDetails
            {
                Status = StatusCodes.Status401Unauthorized,
                Title = "Invalid credentials."
            });
        }

        var session = await sessionService.StartAsync(user, cancellationToken);
        var accessToken = accessTokenService.Create(user);
        sessionCookieService.Append(HttpContext, session.RefreshToken, session.RefreshExpiresAt);
        return Ok(new LoginResponse(
            accessToken.Token,
            "Bearer",
            accessToken.ExpiresIn,
            new LoginUserSummary(
                user.IdUsuario,
                user.NombreUsuario,
                user.Email,
                user.CodigoRol)));
    }

    [AllowAnonymous]
    [HttpPost("refresh")]
    [ProducesResponseType(typeof(LoginResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<LoginResponse>> Refresh(CancellationToken cancellationToken)
    {
        if (!sessionOriginValidator.IsAllowed(Request))
        {
            return ForbiddenProblem();
        }

        var result = await sessionService.RefreshAsync(
            sessionCookieService.Read(Request),
            cancellationToken);
        if (result.Status != SessionRotationStatus.Rotated || result.User is null)
        {
            sessionCookieService.Delete(HttpContext);
            return InvalidSessionProblem();
        }

        var accessToken = accessTokenService.Create(result.User);
        sessionCookieService.Append(
            HttpContext,
            result.RefreshToken!,
            result.RefreshExpiresAt!.Value);
        return Ok(new LoginResponse(
            accessToken.Token,
            "Bearer",
            accessToken.ExpiresIn,
            new LoginUserSummary(
                result.User.IdUsuario,
                result.User.NombreUsuario,
                result.User.Email,
                result.User.CodigoRol)));
    }

    [AllowAnonymous]
    [HttpPost("logout")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Logout(CancellationToken cancellationToken)
    {
        if (!sessionOriginValidator.IsAllowed(Request))
        {
            return ForbiddenProblem();
        }

        await sessionService.LogoutAsync(
            sessionCookieService.Read(Request),
            cancellationToken);
        sessionCookieService.Delete(HttpContext);
        return NoContent();
    }

    [Authorize]
    [HttpPost("logout-all")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> LogoutAll(CancellationToken cancellationToken)
    {
        if (!sessionOriginValidator.IsAllowed(Request))
        {
            return ForbiddenProblem();
        }

        var identifier = User.FindFirstValue(JwtRegisteredClaimNames.Sub);
        if (!int.TryParse(identifier, out var idUsuario) || idUsuario <= 0)
        {
            return Unauthorized(new ProblemDetails
            {
                Status = StatusCodes.Status401Unauthorized,
                Title = "The access token does not contain a valid user identity."
            });
        }

        await sessionService.RevokeAllForUserAsync(idUsuario, cancellationToken);
        sessionCookieService.Delete(HttpContext);
        return NoContent();
    }

    [Authorize]
    [HttpGet("me")]
    [ProducesResponseType(typeof(LoginUserSummary), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public ActionResult<LoginUserSummary> Me()
    {
        var identifier = User.FindFirstValue(JwtRegisteredClaimNames.Sub);
        var name = User.FindFirstValue("name");
        var email = User.FindFirstValue(JwtRegisteredClaimNames.Email);
        var role = User.FindFirstValue("role");

        if (!int.TryParse(identifier, out var idUsuario)
            || idUsuario <= 0
            || string.IsNullOrWhiteSpace(name)
            || string.IsNullOrWhiteSpace(email)
            || string.IsNullOrWhiteSpace(role))
        {
            return Unauthorized(new ProblemDetails
            {
                Status = StatusCodes.Status401Unauthorized,
                Title = "The access token does not contain a valid user identity."
            });
        }

        if (!RoleCodes.IsKnown(role))
        {
            return Forbid();
        }

        return Ok(new LoginUserSummary(idUsuario, name, email, role));
    }

    private static ObjectResult InvalidSessionProblem()
    {
        return new ObjectResult(new ProblemDetails
        {
            Status = StatusCodes.Status401Unauthorized,
            Title = "Invalid session."
        })
        {
            StatusCode = StatusCodes.Status401Unauthorized
        };
    }

    private static ObjectResult ForbiddenProblem()
    {
        return new ObjectResult(new ProblemDetails
        {
            Status = StatusCodes.Status403Forbidden,
            Title = "The request origin is not allowed."
        })
        {
            StatusCode = StatusCodes.Status403Forbidden
        };
    }
}