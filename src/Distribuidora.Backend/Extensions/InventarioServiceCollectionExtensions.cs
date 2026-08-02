using Distribuidora.Backend.Inventario;

namespace Distribuidora.Backend.Extensions;

public static class InventarioServiceCollectionExtensions
{
    public static IServiceCollection AddDistribuidoraInventario(this IServiceCollection services)
    {
        services.AddSingleton<IIdempotenciaRepository, NpgsqlIdempotenciaRepository>();
        services.AddSingleton<IAdministracionRepository, NpgsqlAdministracionRepository>();
        services.AddSingleton<IInventarioRepository, NpgsqlInventarioRepository>();

        services.AddSingleton<IdempotenciaService>();
        services.AddSingleton<InventarioService>();

        return services;
    }
}
