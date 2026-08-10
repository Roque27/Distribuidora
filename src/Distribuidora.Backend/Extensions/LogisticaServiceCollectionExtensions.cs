using Distribuidora.Backend.Logistica;

namespace Distribuidora.Backend.Extensions;

public static class LogisticaServiceCollectionExtensions
{
    public static IServiceCollection AddDistribuidoraLogistica(this IServiceCollection services)
    {
        services.AddSingleton<IReservaRepository, NpgsqlReservaRepository>();
        services.AddSingleton<IPropuestaRepository, NpgsqlPropuestaRepository>();
        services.AddSingleton<LogisticaService>();

        return services;
    }
}
