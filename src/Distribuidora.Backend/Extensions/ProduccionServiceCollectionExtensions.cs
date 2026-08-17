using Distribuidora.Backend.Produccion;

namespace Distribuidora.Backend.Extensions;

public static class ProduccionServiceCollectionExtensions
{
    public static IServiceCollection AddDistribuidoraProduccion(this IServiceCollection services)
    {
        services.AddSingleton<IRecetaRepository, NpgsqlRecetaRepository>();
        services.AddSingleton<IOrdenProduccionRepository, NpgsqlOrdenProduccionRepository>();
        services.AddSingleton<RecetaService>();
        services.AddSingleton<ProduccionService>();

        return services;
    }
}
