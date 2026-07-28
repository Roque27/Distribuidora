using System.ComponentModel.DataAnnotations;

namespace Distribuidora.Backend.Identity;

public sealed class LoginRequest
{
    [Required]
    [StringLength(255, MinimumLength = 1)]
    public string? Identifier { get; init; }

    [Required]
    [StringLength(1024, MinimumLength = 1)]
    public string? Password { get; init; }
}

public sealed record LoginUserSummary(
    int IdUsuario,
    string NombreUsuario,
    string Email,
    string CodigoRol);

public sealed record LoginResponse(
    string AccessToken,
    string TokenType,
    int ExpiresIn,
    LoginUserSummary User);