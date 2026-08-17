using Distribuidora.Backend.Configuration;
using Distribuidora.Backend.Trabajos;
using Hangfire;
using Hangfire.PostgreSql;
using Microsoft.Extensions.Options;

namespace Distribuidora.Backend.Extensions;

public static class TrabajosServiceCollectionExtensions
{
    /// <summary>
    /// Trabajos programados de D010. Hangfire sobre el mismo PostgreSQL, en un
    /// esquema propio que él mismo prepara: el migrador de US007 gobierna el
    /// esquema de negocio y no este.
    /// </summary>
    public static IServiceCollection AddDistribuidoraTrabajos(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services
            .AddOptions<TrabajosOptions>()
            .Bind(configuration.GetSection(TrabajosOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        // El trabajo se registra siempre, aunque el servidor esté apagado: así
        // se puede invocar a mano desde una prueba o desde un endpoint sin que
        // la configuración del ambiente cambie qué existe en el contenedor.
        services.AddSingleton<VencimientoPropuestasJob>();

        var opciones = configuration
            .GetSection(TrabajosOptions.SectionName)
            .Get<TrabajosOptions>() ?? new TrabajosOptions();

        if (!opciones.Habilitados)
        {
            return services;
        }

        var cadena = configuration.GetSection(DatabaseOptions.SectionName)
            .Get<DatabaseOptions>()?.DefaultConnection;

        if (string.IsNullOrWhiteSpace(cadena))
        {
            // Sin cadena de conexión la validación de DatabaseOptions ya va a
            // frenar el arranque con un mensaje que nombra la clave. Levantar
            // acá una excepción de Hangfire taparía ese mensaje con otro peor.
            return services;
        }

        services.AddHangfire((_, configuracion) => configuracion
            .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
            .UseSimpleAssemblyNameTypeSerializer()
            .UseRecommendedSerializerSettings()
            .UsePostgreSqlStorage(
                conexion => conexion.UseNpgsqlConnection(cadena),
                new PostgreSqlStorageOptions
                {
                    SchemaName = opciones.EsquemaHangfire,
                    PrepareSchemaIfNecessary = true,
                }));

        services.AddHangfireServer(servidor =>
        {
            // Un barrido horario no necesita paralelismo. Con más trabajadores
            // solo se abrirían conexiones que van a estar ociosas.
            servidor.WorkerCount = 1;
        });

        return services;
    }

    /// <summary>
    /// Deja programado el barrido y, si el ambiente lo pidió, expone el tablero
    /// detrás de la política de administración interna.
    /// </summary>
    public static WebApplication UseDistribuidoraTrabajos(this WebApplication app)
    {
        var opciones = app.Services.GetRequiredService<IOptions<TrabajosOptions>>().Value;
        if (!opciones.Habilitados)
        {
            return app;
        }

        var programador = app.Services.GetRequiredService<IRecurringJobManager>();

        // AddOrUpdate y no Add: el identificador es estable, así que un cambio
        // de expresión en la configuración reescribe el trabajo existente en
        // lugar de dejar dos programaciones compitiendo.
        programador.AddOrUpdate<VencimientoPropuestasJob>(
            VencimientoPropuestasJob.Identificador,
            trabajo => trabajo.EjecutarAsync(CancellationToken.None),
            opciones.VencimientoPropuestasCron);

        if (opciones.DashboardHabilitado)
        {
            app.UseHangfireDashboard(opciones.DashboardRuta, new DashboardOptions
            {
                Authorization = new[] { new DashboardAutorizacion() },
            });
        }

        return app;
    }
}
