using System.ComponentModel.DataAnnotations;
using System.Text;

namespace Distribuidora.Backend.Configuration;

public sealed class JwtOptions : IValidatableObject
{
    public const string SectionName = "Authentication:Jwt";
    public const int MaximumAccessTokenMinutes = 60;

    [Required]
    public string? Issuer { get; set; }

    [Required]
    public string? Audience { get; set; }

    public string? SigningKey { get; set; }

    public int AccessTokenMinutes { get; set; } = 15;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (string.IsNullOrWhiteSpace(Issuer))
        {
            yield return new ValidationResult(
                "The required configuration key 'Authentication:Jwt:Issuer' is missing or empty.",
                new[] { nameof(Issuer) });
        }

        if (string.IsNullOrWhiteSpace(Audience))
        {
            yield return new ValidationResult(
                "The required configuration key 'Authentication:Jwt:Audience' is missing or empty.",
                new[] { nameof(Audience) });
        }

        if (string.IsNullOrWhiteSpace(SigningKey))
        {
            yield return new ValidationResult(
                "The required configuration key 'Authentication:Jwt:SigningKey' is missing or empty.",
                new[] { nameof(SigningKey) });
        }
        else if (Encoding.UTF8.GetByteCount(SigningKey) < 32)
        {
            yield return new ValidationResult(
                "The configuration key 'Authentication:Jwt:SigningKey' must contain at least 256 bits.",
                new[] { nameof(SigningKey) });
        }

        if (AccessTokenMinutes is < 1 or > MaximumAccessTokenMinutes)
        {
            yield return new ValidationResult(
                $"The configuration key 'Authentication:Jwt:AccessTokenMinutes' must be between 1 and {MaximumAccessTokenMinutes}.",
                new[] { nameof(AccessTokenMinutes) });
        }
    }
}