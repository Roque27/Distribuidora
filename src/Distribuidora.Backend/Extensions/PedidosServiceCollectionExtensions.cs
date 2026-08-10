using Distribuidora.Backend.Pedidos;

namespace Distribuidora.Backend.Extensions;

public static class PedidosServiceCollectionExtensions
{
    public static IServiceCollection AddDistribuidoraPedidos(this IServiceCollection services)
    {
        services.AddSingleton<IPedidoRepository, NpgsqlPedidoRepository>();
        services.AddSingleton<PedidoService>();
        services.AddSingleton<ICatalogoVentaRepository, NpgsqlCatalogoVentaRepository>();
        services.AddSingleton<CatalogoVentaService>();

        return services;
    }
}
