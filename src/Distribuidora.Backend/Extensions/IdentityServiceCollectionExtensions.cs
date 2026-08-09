using System.Text;
using Distribuidora.Backend.Configuration;
using Distribuidora.Backend.Identity;
using Distribuidora.Backend.Identity.Administracion;
using Distribuidora.Backend.Identity.Sessions;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc;
using Microsoft.IdentityModel.Tokens;
using SessionConfiguration = Distribuidora.Backend.Configuration.SessionOptions;

namespace Distribuidora.Backend.Extensions;

public static class IdentityServiceCollectionExtensions
{
    public static IServiceCollection AddDistribuidoraIdentity(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services
            .AddOptions<JwtOptions>()
            .Bind(configuration.GetSection(JwtOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services
            .AddOptions<LoginRateLimitOptions>()
            .Bind(configuration.GetSection(LoginRateLimitOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services
            .AddOptions<SessionConfiguration>()
            .Bind(configuration.GetSection(SessionConfiguration.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddSingleton<IUserAuthenticationRepository, NpgsqlUserAuthenticationRepository>();
        services.AddSingleton<IUserSessionRepository, NpgsqlUserSessionRepository>();
        services.AddSingleton<PasswordHashVerifier>();
        services.AddSingleton<AuthenticationService>();
        services.AddSingleton<ISystemClock, SystemClock>();
        services.AddSingleton<AccessTokenService>();
        services.AddSingleton<LoginAttemptLimiter>();
        services.AddSingleton<IRefreshTokenGenerator, CryptographicRefreshTokenGenerator>();
        services.AddSingleton<IRefreshTokenHasher, Sha256RefreshTokenHasher>();
        services.AddSingleton<SessionService>();
        services.AddSingleton<SessionCookieService>();
        services.AddSingleton<SessionOriginValidator>();
        services.AddSingleton<IUsuarioAdministracionRepository, NpgsqlUsuarioAdministracionRepository>();
        services.AddSingleton<UsuarioAdministracionService>();
        services.AddHostedService<SessionCleanupBackgroundService>();

        var jwtSection = configuration.GetSection(JwtOptions.SectionName);
        var signingKey = jwtSection["SigningKey"];
        var signingKeyBytes = string.IsNullOrWhiteSpace(signingKey)
            ? new byte[32]
            : Encoding.UTF8.GetBytes(signingKey);

        services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                options.MapInboundClaims = false;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = jwtSection["Issuer"],
                    ValidateAudience = true,
                    ValidAudience = jwtSection["Audience"],
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(signingKeyBytes),
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.Zero,
                    NameClaimType = "name",
                    RoleClaimType = "role"
                };
                options.Events = new JwtBearerEvents
                {
                    OnChallenge = async context =>
                    {
                        context.HandleResponse();
                        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                        context.Response.ContentType = "application/problem+json";
                        await context.Response.WriteAsJsonAsync(new ProblemDetails
                        {
                            Status = StatusCodes.Status401Unauthorized,
                            Title = "Authentication is required."
                        });
                    },
                    OnForbidden = async context =>
                    {
                        context.Response.StatusCode = StatusCodes.Status403Forbidden;
                        context.Response.ContentType = "application/problem+json";
                        await context.Response.WriteAsJsonAsync(new ProblemDetails
                        {
                            Status = StatusCodes.Status403Forbidden,
                            Title = "You are not authorized to perform this operation."
                        });
                    }
                };
            });

        services.AddDistribuidoraAuthorization();
        services.AddDistribuidoraCors(configuration);
        return services;
    }
}