using Npgsql;
using Xunit;

namespace Distribuidora.DatabaseMigrator.Tests;

/// <summary>
/// Comportamiento del migrador contra PostgreSQL real. Cada caso trabaja sobre
/// una base propia y descartable. Sin
/// <c>DISTRIBUIDORA_TEST_CONNECTION</c> no hay nada que verificar y las pruebas
/// terminan sin afirmar.
/// </summary>
public sealed class MigradorPostgresTests
{
    private static IReadOnlyList<ScriptDefinition> Cadena(string directorio)
    {
        return ScriptCatalog.Discover(directorio);
    }

    private static string DirectorioDeScripts()
    {
        var directorio = new DirectoryInfo(AppContext.BaseDirectory);
        while (directorio is not null)
        {
            var candidato = Path.Combine(directorio.FullName, "src", "Distribuidora.Database");
            if (Directory.Exists(candidato))
            {
                return candidato;
            }

            directorio = directorio.Parent;
        }

        throw new DirectoryNotFoundException("No se encontró src/Distribuidora.Database.");
    }

    [Fact]
    public async Task AplicaLaCadenaCompletaSobreUnaBaseVaciaYNoLaRepite()
    {
        await using var baseDatos = await BaseEfimera.CrearAsync();
        if (baseDatos is null)
        {
            return;
        }

        var scripts = Cadena(DirectorioDeScripts());
        await using var origen = baseDatos.CrearDataSource();

        var primera = await new MigrationRunner(origen, scripts).RunAsync();
        Assert.Equal(scripts.Count, primera.Applied.Count);
        Assert.Empty(primera.Skipped);

        var segunda = await new MigrationRunner(origen, scripts).RunAsync();
        Assert.Empty(segunda.Applied);
        Assert.Equal(scripts.Count, segunda.Skipped.Count);

        Assert.Equal(
            (long)scripts.Count,
            Convert.ToInt64(await baseDatos.EscalarAsync("SELECT count(*) FROM schema_versions;")));
    }

    [Fact]
    public async Task UnScriptQueFallaNoDejaEstadoParcialNiRegistroEnElJournal()
    {
        await using var baseDatos = await BaseEfimera.CrearAsync();
        if (baseDatos is null)
        {
            return;
        }

        using var directorio = TemporarySqlDirectory.Create();
        directorio.Escribir("V001__crear_control.sql", """
            CREATE TABLE IF NOT EXISTS schema_versions (
                id          SERIAL       PRIMARY KEY,
                script_name VARCHAR(255) NOT NULL UNIQUE,
                applied_on  TIMESTAMP    NOT NULL DEFAULT NOW()
            );
            """);
        directorio.Escribir("V002__crear_tabla_buena.sql", "CREATE TABLE buena (id INTEGER PRIMARY KEY);");
        // La primera sentencia es válida y la segunda no: si el runner no
        // envolviera el script en una transacción, `mitad` quedaría creada.
        directorio.Escribir("V003__falla_a_mitad.sql", """
            CREATE TABLE mitad (id INTEGER PRIMARY KEY);
            ESTO NO ES SQL VALIDO;
            """);
        directorio.Escribir("V004__nunca_se_aplica.sql", "CREATE TABLE posterior (id INTEGER PRIMARY KEY);");

        await using var origen = baseDatos.CrearDataSource();
        var scripts = Cadena(directorio.Path);

        var excepcion = await Assert.ThrowsAsync<MigrationExecutionException>(
            () => new MigrationRunner(origen, scripts).RunAsync());
        Assert.Contains("V003", excepcion.Message, StringComparison.Ordinal);

        Assert.True((bool)(await baseDatos.EscalarAsync("SELECT to_regclass('public.buena') IS NOT NULL;"))!);
        Assert.False((bool)(await baseDatos.EscalarAsync("SELECT to_regclass('public.mitad') IS NOT NULL;"))!);
        Assert.False((bool)(await baseDatos.EscalarAsync("SELECT to_regclass('public.posterior') IS NOT NULL;"))!);

        var registrados = Convert.ToInt64(
            await baseDatos.EscalarAsync("SELECT count(*) FROM schema_versions;"));
        Assert.Equal(2L, registrados);

        // Corregido el script, la cadena retoma desde donde quedó.
        directorio.Escribir("V003__falla_a_mitad.sql", "CREATE TABLE mitad (id INTEGER PRIMARY KEY);");
        var reintento = await new MigrationRunner(origen, Cadena(directorio.Path)).RunAsync();
        Assert.Equal(2, reintento.Applied.Count);
        Assert.Equal(2, reintento.Skipped.Count);
    }

    [Fact]
    public async Task DosEjecucionesSimultaneasNoAplicanLaCadenaDosVeces()
    {
        await using var baseDatos = await BaseEfimera.CrearAsync();
        if (baseDatos is null)
        {
            return;
        }

        var scripts = Cadena(DirectorioDeScripts());
        await using var primerOrigen = baseDatos.CrearDataSource();
        await using var segundoOrigen = baseDatos.CrearDataSource();

        var resultados = await Task.WhenAll(
            new MigrationRunner(primerOrigen, scripts).RunAsync(),
            new MigrationRunner(segundoOrigen, scripts).RunAsync());

        Assert.Equal(scripts.Count, resultados.Sum(r => r.Applied.Count));
        Assert.Equal(
            (long)scripts.Count,
            Convert.ToInt64(await baseDatos.EscalarAsync("SELECT count(*) FROM schema_versions;")));
    }

    [Fact]
    public async Task ElBloqueoDeMigracionesRechazaUnaSegundaEjecucionMientrasEstaTomado()
    {
        await using var baseDatos = await BaseEfimera.CrearAsync();
        if (baseDatos is null)
        {
            return;
        }

        await using var origen = baseDatos.CrearDataSource();
        await using var primeraConexion = await origen.OpenConnectionAsync();
        await using var bloqueo = await AdvisoryMigrationLock.AcquireAsync(
            primeraConexion,
            TimeSpan.FromSeconds(5));

        await using var segundaConexion = await origen.OpenConnectionAsync();
        await Assert.ThrowsAsync<MigrationLockException>(
            () => AdvisoryMigrationLock.AcquireAsync(segundaConexion, TimeSpan.FromSeconds(1)));

        // Liberado el bloqueo, la siguiente ejecución lo obtiene.
        await bloqueo.DisposeAsync();
        await using var tercero = await AdvisoryMigrationLock.AcquireAsync(
            segundaConexion,
            TimeSpan.FromSeconds(5));
        Assert.NotNull(tercero);
    }

    [Fact]
    public async Task UnChecksumDivergenteDetieneLaValidacion()
    {
        await using var baseDatos = await BaseEfimera.CrearAsync();
        if (baseDatos is null)
        {
            return;
        }

        var scripts = Cadena(DirectorioDeScripts());
        await using var origen = baseDatos.CrearDataSource();
        await new MigrationRunner(origen, scripts).RunAsync();

        await new MigrationRunner(origen, scripts).ValidateAsync();

        // Simula un script versionado modificado después de aplicarse.
        await baseDatos.EjecutarAsync("""
            UPDATE schema_versions
            SET checksum_sha256 = repeat('0', 64)
            WHERE script_name = 'V008__create_catalogo_productos.sql';
            """);

        var excepcion = await Assert.ThrowsAsync<MigrationValidationException>(
            () => new MigrationRunner(origen, scripts).ValidateAsync());
        Assert.Contains("checksum", excepcion.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task UnScriptRegistradoQueYaNoEstaEnElCatalogoDetieneLaEjecucion()
    {
        await using var baseDatos = await BaseEfimera.CrearAsync();
        if (baseDatos is null)
        {
            return;
        }

        var scripts = Cadena(DirectorioDeScripts());
        await using var origen = baseDatos.CrearDataSource();
        await new MigrationRunner(origen, scripts).RunAsync();

        // Es exactamente el caso de V004 al retirarse hacia la carpeta de
        // desarrollo: el journal recuerda un script que el catálogo ya no tiene.
        await baseDatos.EjecutarAsync("""
            INSERT INTO schema_versions (script_name, checksum_sha256, execution_ms, success)
            VALUES ('V004__seed_default_usuarios.sql', repeat('a', 64), 1, TRUE);
            """);

        var excepcion = await Assert.ThrowsAsync<MigrationValidationException>(
            () => new MigrationRunner(origen, scripts).ValidateAsync());
        Assert.Contains("V004__seed_default_usuarios.sql", excepcion.Message, StringComparison.Ordinal);

        // Y la solución documentada en el README de la carpeta lo resuelve.
        await baseDatos.EjecutarAsync("""
            DELETE FROM schema_versions
            WHERE script_name = 'V004__seed_default_usuarios.sql';
            """);
        await new MigrationRunner(origen, scripts).ValidateAsync();
    }

    private sealed class TemporarySqlDirectory : IDisposable
    {
        private TemporarySqlDirectory(string path)
        {
            Path = path;
        }

        public string Path { get; }

        public static TemporarySqlDirectory Create()
        {
            var path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                $"distribuidora-migrador-{Guid.NewGuid():N}");
            Directory.CreateDirectory(path);
            return new TemporarySqlDirectory(path);
        }

        public void Escribir(string nombre, string contenido)
        {
            File.WriteAllText(System.IO.Path.Combine(Path, nombre), contenido);
        }

        public void Dispose()
        {
            Directory.Delete(Path, recursive: true);
        }
    }
}
