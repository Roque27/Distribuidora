using Distribuidora.Backend.Precios;

namespace Distribuidora.Backend.Extensions;

public static class PreciosServiceCollectionExtensions
{
    public static IServiceCollection AddDistribuidoraPrecios(this IServiceCollection services)
    {
        services.AddSingleton<IListaPreciosRepository, NpgsqlListaPreciosRepository>();
        services.AddSingleton<IPrecioRepository, NpgsqlPrecioRepository>();
        services.AddSingleton<IActualizacionMasivaRepository, NpgsqlActualizacionMasivaRepository>();

        services.AddSingleton<ListaPreciosService>();
        services.AddSingleton<PrecioService>();
        services.AddSingleton<CotizacionService>();
        services.AddSingleton<ActualizacionMasivaService>();

        return services;
    }
}
