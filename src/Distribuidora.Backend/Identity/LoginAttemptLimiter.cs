using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Distribuidora.Backend.Configuration;
using Microsoft.Extensions.Options;

namespace Distribuidora.Backend.Identity;

public sealed class LoginAttemptLimiter
{
    private readonly ConcurrentDictionary<string, AttemptWindow> windows = new(StringComparer.Ordinal);
    private readonly LoginRateLimitOptions options;

    public LoginAttemptLimiter(IOptions<LoginRateLimitOptions> options)
    {
        this.options = options.Value;
    }

    public bool TryAcquire(string? remoteIp, string identifier)
    {
        var normalizedIp = string.IsNullOrWhiteSpace(remoteIp) ? "unknown" : remoteIp.Trim();
        var normalizedIdentifier = identifier.Trim().ToUpperInvariant();
        var identifierHash = Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(normalizedIdentifier)));
        var now = DateTimeOffset.UtcNow;
        var identifierAllowed = TryAcquireWindow(
            $"identifier:{normalizedIp}:{identifierHash}",
            options.MaxAttemptsPerIdentifier,
            now);
        var globalAllowed = TryAcquireWindow(
            $"ip:{normalizedIp}",
            options.GlobalMaxAttemptsPerIp,
            now);
        return identifierAllowed && globalAllowed;
    }

    private bool TryAcquireWindow(string key, int maximum, DateTimeOffset now)
    {
        var window = windows.GetOrAdd(key, _ => new AttemptWindow(now));
        lock (window)
        {
            if (now - window.StartedAt >= TimeSpan.FromSeconds(options.WindowSeconds))
            {
                window.StartedAt = now;
                window.Count = 0;
            }

            if (window.Count >= maximum)
            {
                return false;
            }

            window.Count++;
            return true;
        }
    }

    private sealed class AttemptWindow
    {
        public AttemptWindow(DateTimeOffset startedAt)
        {
            StartedAt = startedAt;
        }

        public DateTimeOffset StartedAt { get; set; }

        public int Count { get; set; }
    }
}