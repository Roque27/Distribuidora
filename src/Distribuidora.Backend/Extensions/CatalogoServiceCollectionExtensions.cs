using Distribuidora.Backend.Catalogo;

namespace Distribuidora.Backend.Extensions;

public static class CatalogoServiceCollectionExtensions
{
    public static IServiceCollection AddDistribuidoraCatalogo(this IServiceCollection services)
    {
        services.AddSingleton<IUnidadRepository, NpgsqlUnidadRepository>();
        services.AddSingleton<ICategoriaRepository, NpgsqlCategoriaRepository>();
        services.AddSingleton<IMarcaRepository, NpgsqlMarcaRepository>();
        services.AddSingleton<IProductoRepository, NpgsqlProductoRepository>();
        services.AddSingleton<IPresentacionRepository, NpgsqlPresentacionRepository>();

        services.AddSingleton<CategoriaService>();
        services.AddSingleton<MarcaService>();
        services.AddSingleton<ProductoService>();
        services.AddSingleton<PresentacionService>();

        return services;
    }
}
