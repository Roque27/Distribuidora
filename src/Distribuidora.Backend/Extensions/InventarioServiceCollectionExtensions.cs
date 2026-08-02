using Distribuidora.Backend.Inventario;

namespace Distribuidora.Backend.Extensions;

public static class InventarioServiceCollectionExtensions
{
    public static IServiceCollection AddDistribuidoraInventario(this IServiceCollection services)
    {
        services.AddSingleton<IIdempotenciaRepository, NpgsqlIdempotenciaRepository>();
        services.AddSingleton<IAdministracionRepository, NpgsqlAdministracionRepository>();
        services.AddSingleton<NpgsqlInventarioRepository>();
        services.AddSingleton<IInventarioRepository>(s => s.GetRequiredService<NpgsqlInventarioRepository>());
        services.AddSingleton<IAplicadorMovimientos>(s => s.GetRequiredService<NpgsqlInventarioRepository>());

        services.AddSingleton<IdempotenciaService>();
        services.AddSingleton<InventarioService>();

        return services;
    }
}
