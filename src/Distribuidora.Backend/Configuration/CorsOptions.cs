using System.ComponentModel.DataAnnotations;

namespace Distribuidora.Backend.Configuration;

public sealed class CorsOptions : IValidatableObject
{
    public const string SectionName = "Cors";

    public string[] AllowedOrigins { get; set; } = Array.Empty<string>();

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        foreach (var origin in AllowedOrigins ?? Array.Empty<string>())
        {
            if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
                || uri.AbsolutePath != "/"
                || !string.IsNullOrEmpty(uri.Query)
                || !string.IsNullOrEmpty(uri.Fragment))
            {
                yield return new ValidationResult(
                    $"The configured CORS origin '{origin}' must be an absolute HTTP or HTTPS origin without a path.",
                    new[] { nameof(AllowedOrigins) });
            }
        }
    }
}