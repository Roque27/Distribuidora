using Distribuidora.DatabaseMigrator;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

return await MigratorApplication.RunAsync(args);

internal static class MigratorApplication
{
    public static async Task<int> RunAsync(string[] args)
    {
        var command = args.FirstOrDefault(argument =>
                argument.Equals("run", StringComparison.OrdinalIgnoreCase)
                || argument.Equals("status", StringComparison.OrdinalIgnoreCase)
                || argument.Equals("validate", StringComparison.OrdinalIgnoreCase))
            ?.ToLowerInvariant()
            ?? (args.Any(argument => argument.Equals("--status", StringComparison.OrdinalIgnoreCase))
                ? "status"
                : args.Any(argument => argument.Equals("--validate", StringComparison.OrdinalIgnoreCase))
                    ? "validate"
                    : "run");

        if (args.Any(argument => argument.StartsWith("--", StringComparison.Ordinal)
            && !argument.Equals("--scripts-dir", StringComparison.OrdinalIgnoreCase)
            && !argument.Equals("--run", StringComparison.OrdinalIgnoreCase)
            && !argument.Equals("--status", StringComparison.OrdinalIgnoreCase)
            && !argument.Equals("--validate", StringComparison.OrdinalIgnoreCase)))
        {
            Console.Error.WriteLine("Opcion no soportada. Use --scripts-dir <directorio>.");
            return 2;
        }

        try
        {
            var scriptsDirectory = ResolveScriptsDirectory(args);
            var scripts = ScriptCatalog.Discover(scriptsDirectory);
            var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
            {
                Args = Array.Empty<string>()
            });

            if (string.Equals(command, "validate", StringComparison.Ordinal))
            {
                PrintScripts(scripts);
                var configuredConnection = builder.Configuration.GetConnectionString("DefaultConnection");
                if (!string.IsNullOrWhiteSpace(configuredConnection))
                {
                    await using var configuredDataSource = Npgsql.NpgsqlDataSource.Create(configuredConnection);
                    await new MigrationRunner(configuredDataSource, scripts).ValidateAsync();
                    Console.WriteLine("Journal validado correctamente.");
                }
                else
                {
                    Console.WriteLine("Catalogo validado; no se configuro una base para validar el journal.");
                }

                return 0;
            }

            var options = MigrationOptions.FromConfiguration(builder.Configuration);
            await using var dataSource = Npgsql.NpgsqlDataSource.Create(options.ConnectionString);
            var runner = new MigrationRunner(dataSource, scripts);
            if (string.Equals(command, "status", StringComparison.Ordinal))
            {
                var status = await runner.GetStatusAsync();
                PrintStatus(status);
                return 0;
            }

            var result = await runner.RunAsync();
            Console.WriteLine($"Aplicadas: {result.Applied.Count}; omitidas: {result.Skipped.Count}.");
            return 0;
        }
        catch (MigrationConfigurationException exception)
        {
            Console.Error.WriteLine($"Configuracion invalida: {exception.Message}");
            return 2;
        }
        catch (MigrationValidationException exception)
        {
            Console.Error.WriteLine($"Validacion fallida: {exception.Message}");
            return 2;
        }
        catch (MigrationLockException exception)
        {
            Console.Error.WriteLine($"Bloqueo de migracion: {exception.Message}");
            return 3;
        }
        catch (MigrationExecutionException exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 4;
        }
        catch (Npgsql.NpgsqlException exception)
        {
            Console.Error.WriteLine($"No se pudo completar la migracion PostgreSQL: {exception.Message}");
            return 4;
        }
        catch (IOException exception)
        {
            Console.Error.WriteLine($"No se pudieron leer los scripts: {exception.Message}");
            return 2;
        }
    }

    private static void PrintScripts(IReadOnlyList<ScriptDefinition> scripts)
    {
        foreach (var script in scripts)
        {
            Console.WriteLine($"V{script.Version:000} {script.FileName} {script.ChecksumSha256}");
        }

        Console.WriteLine($"Validacion correcta: {scripts.Count} script(s).");
    }

    private static void PrintStatus(MigrationStatus status)
    {
        Console.WriteLine($"Journal: {(status.JournalExists ? "presente" : "ausente")}");
        Console.WriteLine("Aplicadas:");
        foreach (var script in status.Applied)
        {
            Console.WriteLine($"- V{script.Version:000} {script.FileName}");
        }

        Console.WriteLine("Pendientes:");
        foreach (var script in status.Pending)
        {
            Console.WriteLine($"- V{script.Version:000} {script.FileName}");
        }
    }

    private static string ResolveScriptsDirectory(string[] args)
    {
        var optionIndex = Array.FindIndex(
            args,
            argument => string.Equals(argument, "--scripts-dir", StringComparison.OrdinalIgnoreCase));
        if (optionIndex >= 0)
        {
            if (optionIndex + 1 >= args.Length || string.IsNullOrWhiteSpace(args[optionIndex + 1]))
            {
                throw new MigrationValidationException("La opcion --scripts-dir requiere un directorio.");
            }

            return Path.GetFullPath(args[optionIndex + 1]);
        }

        return Path.Combine(AppContext.BaseDirectory, "Database", "Scripts");
    }
}
