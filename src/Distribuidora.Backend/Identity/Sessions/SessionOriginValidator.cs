using Distribuidora.Backend.Configuration;
using Microsoft.Extensions.Options;

namespace Distribuidora.Backend.Identity.Sessions;

public sealed class SessionOriginValidator
{
    private readonly HashSet<string> allowedOrigins;

    public SessionOriginValidator(IOptions<CorsOptions> options)
    {
        allowedOrigins = (options.Value.AllowedOrigins ?? Array.Empty<string>())
            .Select(Normalize)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    public bool IsAllowed(HttpRequest request)
    {
        var origin = request.Headers.Origin.ToString();
        return string.IsNullOrWhiteSpace(origin)
            || allowedOrigins.Contains(Normalize(origin));
    }

    private static string Normalize(string origin)
    {
        return origin.Trim().TrimEnd('/');
    }
}