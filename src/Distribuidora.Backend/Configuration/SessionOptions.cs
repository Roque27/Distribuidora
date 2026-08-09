using System.ComponentModel.DataAnnotations;

namespace Distribuidora.Backend.Configuration;

public sealed class SessionOptions : IValidatableObject
{
    public const string SectionName = "Authentication:Sessions";
    public const int MaximumRefreshInactivityDays = 30;
    public const int MaximumRefreshAbsoluteDays = 90;
    public const int MaximumCleanupIntervalMinutes = 1_440;
    public const int MaximumSessionRetentionDays = 365;
    public const int MaximumTemporaryPasswordDays = 30;

    public int RefreshInactivityDays { get; set; } = 7;

    public int RefreshAbsoluteDays { get; set; } = 30;

    public int CleanupIntervalMinutes { get; set; } = 60;

    public int SessionRetentionDays { get; set; } = 30;

    /// <summary>
    /// Días que vive un password temporal antes de vencer. Una semana es cómodo
    /// para un alta planificada y es mucho tiempo para una credencial que viajó
    /// por chat: es el primer número a bajar si el ambiente lo pide.
    /// </summary>
    public int TemporaryPasswordDays { get; set; } = 7;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (RefreshInactivityDays is < 1 or > MaximumRefreshInactivityDays)
        {
            yield return new ValidationResult(
                $"The configuration key 'Authentication:Sessions:RefreshInactivityDays' must be between 1 and {MaximumRefreshInactivityDays}.",
                new[] { nameof(RefreshInactivityDays) });
        }

        if (RefreshAbsoluteDays is < 1 or > MaximumRefreshAbsoluteDays)
        {
            yield return new ValidationResult(
                $"The configuration key 'Authentication:Sessions:RefreshAbsoluteDays' must be between 1 and {MaximumRefreshAbsoluteDays}.",
                new[] { nameof(RefreshAbsoluteDays) });
        }

        if (RefreshInactivityDays > RefreshAbsoluteDays)
        {
            yield return new ValidationResult(
                "Refresh inactivity lifetime cannot exceed refresh absolute lifetime.",
                new[] { nameof(RefreshInactivityDays), nameof(RefreshAbsoluteDays) });
        }

        if (CleanupIntervalMinutes is < 1 or > MaximumCleanupIntervalMinutes)
        {
            yield return new ValidationResult(
                $"The configuration key 'Authentication:Sessions:CleanupIntervalMinutes' must be between 1 and {MaximumCleanupIntervalMinutes}.",
                new[] { nameof(CleanupIntervalMinutes) });
        }

        if (SessionRetentionDays is < 1 or > MaximumSessionRetentionDays)
        {
            yield return new ValidationResult(
                $"The configuration key 'Authentication:Sessions:SessionRetentionDays' must be between 1 and {MaximumSessionRetentionDays}.",
                new[] { nameof(SessionRetentionDays) });
        }

        if (TemporaryPasswordDays is < 1 or > MaximumTemporaryPasswordDays)
        {
            yield return new ValidationResult(
                $"The configuration key 'Authentication:Sessions:TemporaryPasswordDays' must be between 1 and {MaximumTemporaryPasswordDays}.",
                new[] { nameof(TemporaryPasswordDays) });
        }
    }
}