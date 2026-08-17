using System.Globalization;
using Distribuidora.Backend.Catalogo;
using Distribuidora.Backend.Produccion;
using Npgsql;
using Xunit;

namespace Distribuidora.Backend.Tests;

/// <summary>
/// Recetas versionadas contra PostgreSQL real.
///
/// Lo que importa vive en el motor: la única parcial que impide dos versiones
/// activas, la vigencia que se abre y se cierra en la misma transacción, y sobre
/// todo la detección de ciclos, que es una consulta recursiva sobre la red de
/// recetas y no se puede probar con un doble.
/// </summary>
public sealed class RecetasIntegracionTests : IAsyncLifetime
{
    private const string VariableConexion = "DISTRIBUIDORA_TEST_CONNECTION";

    private readonly string prefijo = $"RC{Guid.NewGuid():N}"[..10].ToUpperInvariant();
    private NpgsqlDataSource? dataSource;

    private RecetaService recetas = null!;
    private NpgsqlRecetaRepository repositorio = null!;

    private int idUsuario;
    private int idCategoria;

    /// <summary>Elaborable, en unidades: las facturas del ejemplo de la historia.</summary>
    private int idFacturas;

    /// <summary>Elaborable, en kilogramos: una mezcla de frutos secos.</summary>
    private int idMezcla;

    private int idHarina;
    private int idManteca;
    private int idAlmendras;

    /// <summary>Comprable pero no elaborable: no puede tener receta.</summary>
    private int idEnvase;

    private bool HayBase => dataSource is not null;

    public async Task InitializeAsync()
    {
        var cadena = Environment.GetEnvironmentVariable(VariableConexion);
        if (string.IsNullOrWhiteSpace(cadena))
        {
            return;
        }

        dataSource = NpgsqlDataSource.Create(cadena);

        repositorio = new NpgsqlRecetaRepository(dataSource);
        recetas = new RecetaService(
            repositorio,
            new NpgsqlProductoRepository(dataSource),
            new NpgsqlUnidadRepository(dataSource));

        idUsuario = await EscalarAsync<int>($"""
            WITH rol AS (
                INSERT INTO roles (codigo, nombre) VALUES ('{prefijo}R', 'Rol') RETURNING id_rol)
            INSERT INTO usuarios (id_rol, email, nombre_usuario, password_hash)
            SELECT rol.id_rol, '{prefijo.ToLowerInvariant()}@prueba.local', '{prefijo}U', 'x'
            FROM rol
            RETURNING id_usuario;
            """);

        idCategoria = await EscalarAsync<int>(
            $"INSERT INTO categoria (codigo, nombre) VALUES ('{prefijo}C', 'Categoria') RETURNING id_categoria;");

        idFacturas = await CrearProductoAsync("FAC", "UNIDAD", elaborable: true);
        idMezcla = await CrearProductoAsync("MEZ", "KILOGRAMO", elaborable: true);
        idHarina = await CrearProductoAsync("HAR", "KILOGRAMO", elaborable: false);
        idManteca = await CrearProductoAsync("MAN", "KILOGRAMO", elaborable: false);
        idAlmendras = await CrearProductoAsync("ALM", "KILOGRAMO", elaborable: false);
        idEnvase = await CrearProductoAsync("ENV", "UNIDAD", elaborable: false);
    }

    public async Task DisposeAsync()
    {
        if (dataSource is null)
        {
            return;
        }

        await EjecutarAsync($"""
            DELETE FROM receta_insumo WHERE id_receta_version IN (
                SELECT v.id_receta_version FROM receta_version v
                JOIN receta r ON r.id_receta = v.id_receta
                JOIN producto p ON p.id_producto = r.id_producto
                WHERE p.codigo LIKE '{prefijo}%');
            DELETE FROM receta_version WHERE id_receta IN (
                SELECT r.id_receta FROM receta r
                JOIN producto p ON p.id_producto = r.id_producto
                WHERE p.codigo LIKE '{prefijo}%');
            DELETE FROM receta WHERE id_producto IN (
                SELECT id_producto FROM producto WHERE codigo LIKE '{prefijo}%');
            DELETE FROM producto WHERE codigo LIKE '{prefijo}%';
            DELETE FROM categoria WHERE codigo LIKE '{prefijo}%';
            DELETE FROM usuarios WHERE nombre_usuario LIKE '{prefijo}%';
            DELETE FROM roles WHERE codigo LIKE '{prefijo}%';
            """);

        await dataSource.DisposeAsync();
    }

    [Fact]
    public async Task UnaRecetaNuevaArrancaEnBorradorConSuVersionUno()
    {
        if (!HayBase)
        {
            return;
        }

        var creacion = await CrearFacturasAsync();

        Assert.True(creacion.EsExito, creacion.Mensaje);

        var receta = (await recetas.ObtenerPorProductoAsync(idFacturas)).Valor!;
        var version = Assert.Single(receta.Versiones);

        Assert.Equal(1, version.Version);
        Assert.Equal(EstadosReceta.Borrador, version.Estado);
        Assert.Null(version.VigenciaDesde);
        Assert.Equal(2, version.Insumos.Count);

        // Un borrador no rige: la receta todavía no tiene versión activa.
        Assert.Null(receta.Activa);
    }

    [Fact]
    public async Task UnProductoNoElaborableNoRecibeReceta()
    {
        if (!HayBase)
        {
            return;
        }

        var creacion = await recetas.CrearVersionAsync(
            idEnvase,
            new SolicitudVersion(1m, 1m, 1m, new[] { new SolicitudInsumo(idHarina, 1m) }),
            idUsuario);

        Assert.False(creacion.EsExito);
        Assert.Equal(ErroresProduccion.ProductoNoElaborable, creacion.Codigo);
    }

    [Fact]
    public async Task ElProductoTerminadoNoEsInsumoDeSuPropiaReceta()
    {
        if (!HayBase)
        {
            return;
        }

        var creacion = await recetas.CrearVersionAsync(
            idFacturas,
            new SolicitudVersion(12m, 12m, 6m, new[]
            {
                new SolicitudInsumo(idHarina, 1m),
                new SolicitudInsumo(idFacturas, 1m),
            }),
            idUsuario);

        Assert.False(creacion.EsExito);
        Assert.Equal(ErroresProduccion.CicloDeRecetas, creacion.Codigo);
    }

    [Fact]
    public async Task UnInsumoRepetidoSeRechaza()
    {
        if (!HayBase)
        {
            return;
        }

        var creacion = await recetas.CrearVersionAsync(
            idFacturas,
            new SolicitudVersion(12m, 12m, 6m, new[]
            {
                new SolicitudInsumo(idHarina, 1m),
                new SolicitudInsumo(idHarina, 2m),
            }),
            idUsuario);

        Assert.False(creacion.EsExito);
        Assert.Equal(ErroresProduccion.Duplicado, creacion.Codigo);
    }

    /// <summary>
    /// La cantidad de un insumo se valida contra la precisión de **su** unidad
    /// base, no contra una global: cuatro decimales de harina no entran en un
    /// kilogramo de tres.
    /// </summary>
    [Fact]
    public async Task UnaCantidadFueraDePrecisionSeRechaza()
    {
        if (!HayBase)
        {
            return;
        }

        var creacion = await recetas.CrearVersionAsync(
            idFacturas,
            new SolicitudVersion(12m, 12m, 6m, new[] { new SolicitudInsumo(idHarina, 1.00005m) }),
            idUsuario);

        Assert.False(creacion.EsExito);
        Assert.Equal(ErroresProduccion.PrecisionInvalida, creacion.Codigo);
    }

    [Fact]
    public async Task ActivarAbreLaVigenciaYDejaLaVersionEnPie()
    {
        if (!HayBase)
        {
            return;
        }

        var idVersion = (await CrearFacturasAsync()).Valor;

        var activacion = await recetas.ActivarAsync(idVersion);

        Assert.True(activacion.EsExito, activacion.Mensaje);

        var version = (await recetas.ObtenerPorProductoAsync(idFacturas)).Valor!.Activa!;
        Assert.Equal(idVersion, version.IdRecetaVersion);
        Assert.NotNull(version.VigenciaDesde);
        Assert.Null(version.VigenciaHasta);
    }

    [Fact]
    public async Task UnaVersionSinInsumosNoSeActiva()
    {
        if (!HayBase)
        {
            return;
        }

        var idVersion = (await CrearFacturasAsync()).Valor;
        await EjecutarAsync($"DELETE FROM receta_insumo WHERE id_receta_version = {idVersion};");

        var activacion = await recetas.ActivarAsync(idVersion);

        Assert.False(activacion.EsExito);
        Assert.Equal(ErroresProduccion.SinInsumos, activacion.Codigo);
    }

    /// <summary>
    /// Activar la versión nueva cierra la vigencia de la anterior en la misma
    /// transacción. Entre las dos no hay un instante con dos activas ni con
    /// ninguna.
    /// </summary>
    [Fact]
    public async Task UnaVersionNuevaDesplazaALaAnteriorYConservaSuHistoria()
    {
        if (!HayBase)
        {
            return;
        }

        var primera = (await CrearFacturasAsync()).Valor;
        Assert.True((await recetas.ActivarAsync(primera)).EsExito);

        var segunda = (await recetas.CrearVersionAsync(
            idFacturas,
            new SolicitudVersion(12m, 12m, 6m, new[]
            {
                new SolicitudInsumo(idHarina, 1.200m),
                new SolicitudInsumo(idManteca, 0.300m),
            }),
            idUsuario)).Valor;

        Assert.True((await recetas.ActivarAsync(segunda)).EsExito);

        var receta = (await recetas.ObtenerPorProductoAsync(idFacturas)).Valor!;

        Assert.Equal(segunda, receta.Activa!.IdRecetaVersion);
        Assert.Equal(2, receta.Activa.Version);

        var anterior = receta.Versiones.Single(v => v.IdRecetaVersion == primera);
        Assert.Equal(EstadosReceta.Inactiva, anterior.Estado);
        Assert.NotNull(anterior.VigenciaHasta);

        // La versión desplazada conserva sus insumos: una orden que la usó tiene
        // que poder decir con qué se fabricó.
        Assert.Equal(1.000m, anterior.Insumos.Single(i => i.IdProducto == idHarina).CantidadBase);
    }

    [Fact]
    public async Task NoHayDosVersionesActivasALaVez()
    {
        if (!HayBase)
        {
            return;
        }

        var primera = (await CrearFacturasAsync()).Valor;
        Assert.True((await recetas.ActivarAsync(primera)).EsExito);

        var segunda = (await CrearFacturasAsync()).Valor;
        Assert.True((await recetas.ActivarAsync(segunda)).EsExito);

        var activas = await EscalarAsync<long>($"""
            SELECT COUNT(*) FROM receta_version v
            JOIN receta r ON r.id_receta = v.id_receta
            WHERE r.id_producto = {idFacturas} AND v.estado = 'ACTIVA';
            """);

        Assert.Equal(1, activas);
    }

    [Fact]
    public async Task UnaVersionYaActivaNoSeVuelveAActivar()
    {
        if (!HayBase)
        {
            return;
        }

        var idVersion = (await CrearFacturasAsync()).Valor;
        Assert.True((await recetas.ActivarAsync(idVersion)).EsExito);

        var repetida = await recetas.ActivarAsync(idVersion);

        Assert.False(repetida.EsExito);
        Assert.Equal(ErroresProduccion.TransicionInvalida, repetida.Codigo);
    }

    /// <summary>
    /// El ciclo indirecto: la mezcla usa facturas y las facturas pasan a usar
    /// mezcla. Ninguna de las dos recetas es incorrecta por sí misma, y la red que
    /// forman sí lo es.
    /// </summary>
    [Fact]
    public async Task UnCicloIndirectoEntreRecetasSeRechazaAlActivar()
    {
        if (!HayBase)
        {
            return;
        }

        // La mezcla lleva facturas, y se activa sin problema.
        var mezcla = (await recetas.CrearVersionAsync(
            idMezcla,
            new SolicitudVersion(5.000m, 2.500m, 0.500m, new[]
            {
                new SolicitudInsumo(idAlmendras, 3.000m),
                new SolicitudInsumo(idFacturas, 2m),
            }),
            idUsuario)).Valor;

        Assert.True((await recetas.ActivarAsync(mezcla)).EsExito);

        // Ahora las facturas quieren llevar mezcla: eso cierra el círculo.
        var facturas = (await recetas.CrearVersionAsync(
            idFacturas,
            new SolicitudVersion(12m, 12m, 6m, new[]
            {
                new SolicitudInsumo(idHarina, 1.000m),
                new SolicitudInsumo(idMezcla, 0.100m),
            }),
            idUsuario)).Valor;

        var activacion = await recetas.ActivarAsync(facturas);

        Assert.False(activacion.EsExito);
        Assert.Equal(ErroresProduccion.CicloDeRecetas, activacion.Codigo);

        // Y la que ya estaba activa no se tocó.
        Assert.Equal(
            mezcla,
            (await recetas.ObtenerPorProductoAsync(idMezcla)).Valor!.Activa!.IdRecetaVersion);
    }

    /// <summary>
    /// El borrador de otra receta no cuenta para el ciclo: todavía no rige. Si
    /// contara, se rechazarían activaciones por un ciclo que no existe.
    /// </summary>
    [Fact]
    public async Task UnBorradorAjenoNoFormaCiclo()
    {
        if (!HayBase)
        {
            return;
        }

        // La mezcla lleva facturas, pero queda en borrador.
        await recetas.CrearVersionAsync(
            idMezcla,
            new SolicitudVersion(5.000m, 2.500m, 0.500m, new[]
            {
                new SolicitudInsumo(idFacturas, 2m),
            }),
            idUsuario);

        var facturas = (await recetas.CrearVersionAsync(
            idFacturas,
            new SolicitudVersion(12m, 12m, 6m, new[]
            {
                new SolicitudInsumo(idHarina, 1.000m),
                new SolicitudInsumo(idMezcla, 0.100m),
            }),
            idUsuario)).Valor;

        var activacion = await recetas.ActivarAsync(facturas);

        Assert.True(activacion.EsExito, activacion.Mensaje);
    }

    [Fact]
    public async Task DesactivarCierraLaVigenciaYDejaAlProductoSinRecetaVigente()
    {
        if (!HayBase)
        {
            return;
        }

        var idVersion = (await CrearFacturasAsync()).Valor;
        Assert.True((await recetas.ActivarAsync(idVersion)).EsExito);

        Assert.True((await recetas.DesactivarAsync(idVersion)).EsExito);

        var receta = (await recetas.ObtenerPorProductoAsync(idFacturas)).Valor!;
        Assert.Null(receta.Activa);
        Assert.NotNull(receta.Versiones.Single().VigenciaHasta);
    }

    [Fact]
    public async Task LaSimulacionEscalaContraLaVersionActiva()
    {
        if (!HayBase)
        {
            return;
        }

        var idVersion = (await CrearFacturasAsync()).Valor;
        Assert.True((await recetas.ActivarAsync(idVersion)).EsExito);

        var simulacion = await recetas.SimularAsync(idFacturas, 24m);

        Assert.True(simulacion.EsExito, simulacion.Mensaje);
        Assert.Equal(idVersion, simulacion.Valor!.IdRecetaVersion);

        var harina = simulacion.Valor.Insumos.Single(i => i.IdProducto == idHarina);
        Assert.Equal(2.000m, harina.CantidadRequerida);
    }

    [Fact]
    public async Task LaSimulacionRechazaUnaCantidadFueraDelIncremento()
    {
        if (!HayBase)
        {
            return;
        }

        var idVersion = (await CrearFacturasAsync()).Valor;
        Assert.True((await recetas.ActivarAsync(idVersion)).EsExito);

        var simulacion = await recetas.SimularAsync(idFacturas, 15m);

        Assert.False(simulacion.EsExito);
        Assert.Equal(ErroresProduccion.EscalaInvalida, simulacion.Codigo);
    }

    [Fact]
    public async Task SinVersionActivaNoSeSimula()
    {
        if (!HayBase)
        {
            return;
        }

        await CrearFacturasAsync();

        var simulacion = await recetas.SimularAsync(idFacturas, 12m);

        Assert.False(simulacion.EsExito);
        Assert.Equal(ErroresProduccion.NoEncontrado, simulacion.Codigo);
    }

    // ------------------------------------------------------------ auxiliares

    private Task<Resultado<int>> CrearFacturasAsync()
    {
        return recetas.CrearVersionAsync(
            idFacturas,
            new SolicitudVersion(12m, 12m, 6m, new[]
            {
                new SolicitudInsumo(idHarina, 1.000m),
                new SolicitudInsumo(idManteca, 0.300m),
            }),
            idUsuario);
    }

    private Task<int> CrearProductoAsync(string sufijo, string unidad, bool elaborable)
    {
        return EscalarAsync<int>($"""
            INSERT INTO producto (
                codigo, nombre, id_categoria, id_unidad_base, tipo_fisico,
                comprable, elaborable, estado)
            SELECT '{prefijo}{sufijo}', 'Producto {sufijo}', {idCategoria}, u.id_unidad,
                   'SIMPLE', {(elaborable ? "FALSE" : "TRUE")},
                   {(elaborable ? "TRUE" : "FALSE")}, 'ACTIVO'
            FROM unidad_medida u WHERE u.codigo = '{unidad}'
            RETURNING id_producto;
            """);
    }

    private async Task<T> EscalarAsync<T>(string sql)
    {
        await using var command = dataSource!.CreateCommand(sql);
        return (T)(await command.ExecuteScalarAsync())!;
    }

    private async Task EjecutarAsync(string sql)
    {
        await using var command = dataSource!.CreateCommand(sql);
        await command.ExecuteNonQueryAsync();
    }
}
