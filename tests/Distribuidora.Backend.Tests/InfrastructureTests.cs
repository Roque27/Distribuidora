using System.ComponentModel.DataAnnotations;
using Distribuidora.Backend.Configuration;
using Distribuidora.Backend.Extensions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;
using Xunit;

namespace Distribuidora.Backend.Tests;

public sealed class InfrastructureTests
{
    [Fact]
    public void DatabaseOptionsRejectsMissingConnectionString()
    {
        var options = new DatabaseOptions();

        var errors = Validate(options);

        Assert.Contains(errors, error => error.ErrorMessage!.Contains(
            "ConnectionStrings:DefaultConnection",
            StringComparison.Ordinal));
    }

    [Fact]
    public void DatabaseOptionsRejectsInvalidConnectionString()
    {
        var options = new DatabaseOptions
        {
            DefaultConnection = "Host=localhost;Port=not-a-port"
        };

        var errors = Validate(options);

        Assert.Contains(errors, error => error.ErrorMessage!.Contains(
            "ConnectionStrings:DefaultConnection",
            StringComparison.Ordinal));
    }

    [Fact]
    public void InfrastructureRegistersOneDataSourceInstance()
    {
        using var provider = BuildProvider();

        var first = provider.GetRequiredService<NpgsqlDataSource>();
        var second = provider.GetRequiredService<NpgsqlDataSource>();

        Assert.Same(first, second);
    }

    [Fact]
    public async Task LiveHealthCheckDoesNotRequirePostgreSql()
    {
        using var provider = BuildProvider();
        var healthChecks = provider.GetRequiredService<HealthCheckService>();

        var report = await healthChecks.CheckHealthAsync(
            registration => registration.Tags.Contains("live"));

        Assert.Equal(HealthStatus.Healthy, report.Status);
        Assert.Contains("live", report.Entries.Keys);
    }

    private static ServiceProvider BuildProvider()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] =
                    "Host=localhost;Port=5432;Database=distribuidora;Username=app;Password=placeholder",
                ["Authentication:PasswordHashing:Algorithm"] = "PBKDF2-HMAC-SHA256",
                ["Authentication:PasswordHashing:Iterations"] = "100000",
                ["Authentication:PasswordHashing:Pepper"] = "test-only-pepper"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDistribuidoraInfrastructure(configuration);

        return services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateOnBuild = true,
            ValidateScopes = true
        });
    }

    private static List<ValidationResult> Validate(DatabaseOptions options)
    {
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(
            options,
            new ValidationContext(options),
            results,
            validateAllProperties: true);
        results.AddRange(options.Validate(new ValidationContext(options)));
        return results;
    }
}