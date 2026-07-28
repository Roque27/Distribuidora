namespace Distribuidora.Backend.Identity.Sessions;

public sealed class SessionCookieService
{
    public const string ProductionCookieName = "__Host-distribuidora-refresh";
    public const string DevelopmentCookieName = "distribuidora-refresh";

    private readonly IHostEnvironment environment;

    public SessionCookieService(IHostEnvironment environment)
    {
        this.environment = environment;
    }

    public string? Read(HttpRequest request)
    {
        if (request.Cookies.TryGetValue(ProductionCookieName, out var productionToken))
        {
            return productionToken;
        }

        return request.Cookies.TryGetValue(DevelopmentCookieName, out var developmentToken)
            ? developmentToken
            : null;
    }

    public void Append(HttpContext context, string refreshToken, DateTimeOffset expires)
    {
        var secure = IsSecure(context.Request);
        context.Response.Cookies.Append(
            secure ? ProductionCookieName : DevelopmentCookieName,
            refreshToken,
            CreateOptions(secure, expires));
    }

    public void Delete(HttpContext context)
    {
        var secure = IsSecure(context.Request);
        context.Response.Cookies.Delete(ProductionCookieName, CreateOptions(true, null));
        context.Response.Cookies.Delete(DevelopmentCookieName, CreateOptions(secure, null));
    }

    private bool IsSecure(HttpRequest request)
    {
        return !environment.IsDevelopment() || request.IsHttps;
    }

    private static CookieOptions CreateOptions(bool secure, DateTimeOffset? expires)
    {
        return new CookieOptions
        {
            HttpOnly = true,
            Secure = secure,
            SameSite = SameSiteMode.Strict,
            Path = "/",
            Expires = expires
        };
    }
}