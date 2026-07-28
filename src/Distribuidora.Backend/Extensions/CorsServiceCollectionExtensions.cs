using Distribuidora.Backend.Configuration;

namespace Distribuidora.Backend.Extensions;

public static class CorsPolicyNames
{
    public const string ClientApplications = "DistribuidoraClientApplications";
}

public static class CorsServiceCollectionExtensions
{
    public static IServiceCollection AddDistribuidoraCors(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services
            .AddOptions<CorsOptions>()
            .Bind(configuration.GetSection(CorsOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        var configuredOrigins = configuration
            .GetSection($"{CorsOptions.SectionName}:AllowedOrigins")
            .Get<string[]>() ?? Array.Empty<string>();
        var normalizedOrigins = configuredOrigins
            .Select(origin => origin.Trim().TrimEnd('/'))
            .Where(origin => origin.Length > 0)
            .ToArray();

        services.AddCors(options =>
        {
            options.AddPolicy(CorsPolicyNames.ClientApplications, policy =>
            {
                if (normalizedOrigins.Length > 0)
                {
                    policy
                        .WithOrigins(normalizedOrigins)
                        .AllowCredentials()
                        .AllowAnyHeader()
                        .AllowAnyMethod();
                }
            });
        });

        return services;
    }
}