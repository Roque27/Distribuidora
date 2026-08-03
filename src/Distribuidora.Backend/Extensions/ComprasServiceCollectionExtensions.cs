using Distribuidora.Backend.Compras;

namespace Distribuidora.Backend.Extensions;

public static class ComprasServiceCollectionExtensions
{
    public static IServiceCollection AddDistribuidoraCompras(this IServiceCollection services)
    {
        services.AddSingleton<IProveedorRepository, NpgsqlProveedorRepository>();
        services.AddSingleton<IOrdenCompraRepository, NpgsqlOrdenCompraRepository>();
        services.AddSingleton<IRecepcionRepository, NpgsqlRecepcionRepository>();

        services.AddSingleton<ProveedorService>();
        services.AddSingleton<OrdenCompraService>();
        services.AddSingleton<RecepcionService>();

        return services;
    }
}
