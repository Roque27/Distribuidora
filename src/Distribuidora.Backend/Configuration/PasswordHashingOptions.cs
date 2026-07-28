using System.ComponentModel.DataAnnotations;

namespace Distribuidora.Backend.Configuration;

public sealed class PasswordHashingOptions : IValidatableObject
{
    public const string SectionName = "Authentication:PasswordHashing";

    [Required]
    public string? Algorithm { get; set; }

    public int Iterations { get; set; }

    public string? Pepper { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (string.IsNullOrWhiteSpace(Algorithm))
        {
            yield return new ValidationResult(
                "The required configuration key 'Authentication:PasswordHashing:Algorithm' is missing or empty.",
                new[] { nameof(Algorithm) });
        }

        if (Iterations <= 0)
        {
            yield return new ValidationResult(
                "The configuration key 'Authentication:PasswordHashing:Iterations' must be greater than zero.",
                new[] { nameof(Iterations) });
        }

        if (string.IsNullOrWhiteSpace(Pepper))
        {
            yield return new ValidationResult(
                "The required configuration key 'Authentication:PasswordHashing:Pepper' is missing or empty.",
                new[] { nameof(Pepper) });
        }
    }
}