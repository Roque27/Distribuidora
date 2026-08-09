using Distribuidora.Backend.Clientes;

namespace Distribuidora.Backend.Extensions;

public static class ClientesServiceCollectionExtensions
{
    public static IServiceCollection AddDistribuidoraClientes(this IServiceCollection services)
    {
        services.AddSingleton<IClienteRepository, NpgsqlClienteRepository>();
        services.AddSingleton<IAsignacionComercialRepository, NpgsqlAsignacionComercialRepository>();
        services.AddSingleton<IAccesoRepository, NpgsqlAccesoRepository>();

        services.AddSingleton<ClienteService>();
        services.AddSingleton<AsignacionComercialService>();
        services.AddSingleton<AccesoService>();

        return services;
    }
}
