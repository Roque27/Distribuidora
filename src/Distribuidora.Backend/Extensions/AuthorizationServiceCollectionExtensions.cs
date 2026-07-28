using Distribuidora.Backend.Authorization;

namespace Distribuidora.Backend.Extensions;

public static class AuthorizationServiceCollectionExtensions
{
    public static IServiceCollection AddDistribuidoraAuthorization(this IServiceCollection services)
    {
        services.AddAuthorization(AuthorizationPolicies.Configure);
        return services;
    }
}