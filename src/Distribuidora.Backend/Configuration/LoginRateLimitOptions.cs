using System.ComponentModel.DataAnnotations;

namespace Distribuidora.Backend.Configuration;

public sealed class LoginRateLimitOptions : IValidatableObject
{
    public const string SectionName = "Authentication:RateLimiting";

    public int MaxAttemptsPerIdentifier { get; set; } = 5;

    public int GlobalMaxAttemptsPerIp { get; set; } = 100;

    public int WindowSeconds { get; set; } = 60;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (MaxAttemptsPerIdentifier <= 0)
        {
            yield return new ValidationResult(
                "The configuration key 'Authentication:RateLimiting:MaxAttemptsPerIdentifier' must be greater than zero.",
                new[] { nameof(MaxAttemptsPerIdentifier) });
        }

        if (GlobalMaxAttemptsPerIp <= 0)
        {
            yield return new ValidationResult(
                "The configuration key 'Authentication:RateLimiting:GlobalMaxAttemptsPerIp' must be greater than zero.",
                new[] { nameof(GlobalMaxAttemptsPerIp) });
        }

        if (WindowSeconds <= 0)
        {
            yield return new ValidationResult(
                "The configuration key 'Authentication:RateLimiting:WindowSeconds' must be greater than zero.",
                new[] { nameof(WindowSeconds) });
        }
    }
}