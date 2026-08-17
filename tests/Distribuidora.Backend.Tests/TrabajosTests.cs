using System.ComponentModel.DataAnnotations;
using Distribuidora.Backend.Configuration;
using Distribuidora.Backend.Extensions;
using Distribuidora.Backend.Trabajos;
using Hangfire;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Distribuidora.Backend.Tests;

/// <summary>
/// Trabajos programados de D010. Lo que se prueba acá es el cableado: que la
/// configuración se valide antes de arrancar y que apagar los trabajos no
/// desarme el registro del trabajo en sí. El barrido tiene sus propias pruebas
/// contra PostgreSQL en <see cref="AprobacionIntegracionTests"/>.
/// </summary>
public sealed class TrabajosTests
{
    [Fact]
    public void LaConfiguracionPorOmisionEsHoraria()
    {
        var opciones = new TrabajosOptions();

        Assert.Empty(Validar(opciones));
        Assert.Equal("0 * * * *", opciones.VencimientoPropuestasCron);
        Assert.True(opciones.Habilitados);

        // D010: el tablero no se expone salvo que alguien lo pida.
        Assert.False(opciones.DashboardHabilitado);
    }

    [Fact]
    public void UnaExpresionCronInvalidaSeRechaza()
    {
        var opciones = new TrabajosOptions { VencimientoPropuestasCron = "cada hora" };

        Assert.Contains(Validar(opciones), error => error.ErrorMessage!.Contains(
            "Trabajos:VencimientoPropuestasCron",
            StringComparison.Ordinal));
    }

    [Fact]
    public void UnEsquemaVacioSeRechaza()
    {
        var opciones = new TrabajosOptions { EsquemaHangfire = "  " };

        Assert.Contains(Validar(opciones), error => error.ErrorMessage!.Contains(
            "Trabajos:EsquemaHangfire",
            StringComparison.Ordinal));
    }

    [Fact]
    public void UnaRutaDeTableroSinBarraSeRechazaSoloSiElTableroSeExpone()
    {
        var apagado = new TrabajosOptions { DashboardRuta = "hangfire" };
        Assert.Empty(Validar(apagado));

        var expuesto = new TrabajosOptions
        {
            DashboardHabilitado = true,
            DashboardRuta = "hangfire"
        };

        Assert.Contains(Validar(expuesto), error => error.ErrorMessage!.Contains(
            "Trabajos:DashboardRuta",
            StringComparison.Ordinal));
    }

    [Fact]
    public void ConLosTrabajosApagadosNoSeLevantaElServidorPeroElTrabajoExiste()
    {
        var services = Construir(habilitados: false);

        // Se puede invocar a mano: apagar el servidor no borra la capacidad.
        Assert.Contains(services, s => s.ServiceType == typeof(VencimientoPropuestasJob));

        // Y nadie va a intentar preparar el esquema de Hangfire al arrancar.
        Assert.DoesNotContain(services, s => s.ServiceType == typeof(JobStorage));
        Assert.DoesNotContain(services, s => s.ServiceType == typeof(IRecurringJobManager));
    }

    [Fact]
    public void ConLosTrabajosEncendidosSeRegistraElProgramador()
    {
        var services = Construir(habilitados: true);

        Assert.Contains(services, s => s.ServiceType == typeof(VencimientoPropuestasJob));
        Assert.Contains(services, s => s.ServiceType == typeof(JobStorage));
        Assert.Contains(services, s => s.ServiceType == typeof(IRecurringJobManager));
    }

    private static IServiceCollection Construir(bool habilitados)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] =
                    "Host=localhost;Port=5432;Database=distribuidora;Username=app;Password=placeholder",
                ["Trabajos:Habilitados"] = habilitados ? "true" : "false"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDistribuidoraTrabajos(configuration);

        return services;
    }

    private static List<ValidationResult> Validar(TrabajosOptions opciones)
    {
        var contexto = new ValidationContext(opciones);
        var resultados = new List<ValidationResult>();
        Validator.TryValidateObject(opciones, contexto, resultados, validateAllProperties: true);
        resultados.AddRange(opciones.Validate(contexto));
        return resultados;
    }
}
