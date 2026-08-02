using Distribuidora.Backend.Catalogo;
using Distribuidora.Backend.Inventario;
using Npgsql;
using Xunit;

namespace Distribuidora.Backend.Tests;

/// <summary>
/// Composición física del stock. La invariante que verifican casi todas estas
/// pruebas es la misma: la suma del desglose físico tiene que coincidir con la
/// cantidad base. No son dos stocks, son dos vistas de la misma mercadería.
/// </summary>
public sealed class ComposicionFisicaTests : IAsyncLifetime
{
    private const string VariableConexion = "DISTRIBUIDORA_TEST_CONNECTION";

    private readonly string prefijo = $"CF{Guid.NewGuid():N}"[..10].ToUpperInvariant();
    private NpgsqlDataSource? dataSource;

    private int idUsuario;
    private int idDeposito;
    private int idCategoria;

    private bool HayBase => dataSource is not null;

    public async Task InitializeAsync()
    {
        var cadena = Environment.GetEnvironmentVariable(VariableConexion);
        if (string.IsNullOrWhiteSpace(cadena))
        {
            return;
        }

        dataSource = NpgsqlDataSource.Create(cadena);

        idUsuario = await EscalarAsync<int>($"""
            WITH rol AS (
                INSERT INTO roles (codigo, nombre) VALUES ('{prefijo}R', 'Rol') RETURNING id_rol)
            INSERT INTO usuarios (id_rol, email, nombre_usuario, password_hash)
            SELECT rol.id_rol, '{prefijo.ToLowerInvariant()}@prueba.local', '{prefijo}U', 'x' FROM rol
            RETURNING id_usuario;
            """);

        var idSucursal = await EscalarAsync<int>(
            $"INSERT INTO sucursal (codigo, nombre) VALUES ('{prefijo}S', 'Sucursal') RETURNING id_sucursal;");
        idDeposito = await EscalarAsync<int>(
            $"INSERT INTO deposito (id_sucursal, codigo, nombre) VALUES ({idSucursal}, '{prefijo}D', 'Deposito') RETURNING id_deposito;");
        await EjecutarAsync(
            $"INSERT INTO usuario_sucursal (id_usuario, id_sucursal, es_predeterminada) VALUES ({idUsuario}, {idSucursal}, TRUE);");

        idCategoria = await EscalarAsync<int>(
            $"INSERT INTO categoria (codigo, nombre) VALUES ('{prefijo}C', 'Categoria') RETURNING id_categoria;");
    }

    public async Task DisposeAsync()
    {
        if (dataSource is null)
        {
            return;
        }

        await EjecutarAsync($"""
            DELETE FROM contenedor_granel WHERE id_producto IN (
                SELECT id_producto FROM producto WHERE codigo LIKE '{prefijo}%');
            DELETE FROM existencia_empaque WHERE id_producto IN (
                SELECT id_producto FROM producto WHERE codigo LIKE '{prefijo}%');
            DELETE FROM movimiento_inventario WHERE id_producto IN (
                SELECT id_producto FROM producto WHERE codigo LIKE '{prefijo}%');
            DELETE FROM existencia WHERE id_producto IN (
                SELECT id_producto FROM producto WHERE codigo LIKE '{prefijo}%');
            DELETE FROM composicion_presentacion WHERE id_presentacion_padre IN (
                SELECT id_presentacion FROM presentacion WHERE sku LIKE '{prefijo}%');
            DELETE FROM presentacion WHERE sku LIKE '{prefijo}%';
            DELETE FROM producto WHERE codigo LIKE '{prefijo}%';
            DELETE FROM categoria WHERE codigo LIKE '{prefijo}%';
            DELETE FROM usuario_sucursal WHERE id_usuario = {idUsuario};
            DELETE FROM deposito WHERE codigo LIKE '{prefijo}%';
            DELETE FROM sucursal WHERE codigo LIKE '{prefijo}%';
            DELETE FROM usuarios WHERE nombre_usuario LIKE '{prefijo}%';
            DELETE FROM roles WHERE codigo LIKE '{prefijo}%';
            """);

        await dataSource.DisposeAsync();
    }

    private async Task<T> EscalarAsync<T>(string sql)
    {
        await using var comando = dataSource!.CreateCommand(sql);
        return (T)(await comando.ExecuteScalarAsync())!;
    }

    private async Task EjecutarAsync(string sql)
    {
        await using var comando = dataSource!.CreateCommand(sql);
        await comando.ExecuteNonQueryAsync();
    }

    private InventarioService CrearServicio()
    {
        return new InventarioService(
            new NpgsqlInventarioRepository(dataSource!),
            new NpgsqlAdministracionRepository(dataSource!),
            new NpgsqlProductoRepository(dataSource!),
            new NpgsqlPresentacionRepository(dataSource!),
            new NpgsqlUnidadRepository(dataSource!));
    }

    private async Task<int> CrearProductoAsync(string sufijo, string tipoFisico, string codigoUnidad)
    {
        return await EscalarAsync<int>($"""
            INSERT INTO producto (codigo, nombre, id_categoria, id_unidad_base, tipo_fisico, vendible, estado)
            SELECT '{prefijo}{sufijo}', 'Producto {sufijo}', {idCategoria}, u.id_unidad, '{tipoFisico}', TRUE, 'ACTIVO'
            FROM unidad_medida u WHERE u.codigo = '{codigoUnidad}'
            RETURNING id_producto;
            """);
    }

    private async Task<int> CrearPresentacionAsync(
        int idProducto,
        string sufijo,
        decimal cantidad,
        decimal factor,
        string codigoUnidad,
        string? nivel = null,
        bool esBase = false,
        bool contenedor = false,
        bool permiteApertura = false)
    {
        return await EscalarAsync<int>($"""
            INSERT INTO presentacion (id_producto, sku, nombre, nivel, cantidad_contenida,
                id_unidad_contenida, factor_base, habilitada_compra, es_base,
                contenedor_reposicion, controla_cerrada, permite_apertura)
            SELECT {idProducto}, '{prefijo}{sufijo}', 'Presentacion {sufijo}',
                   {(nivel is null ? "NULL" : $"'{nivel}'")}, {cantidad.ToString(System.Globalization.CultureInfo.InvariantCulture)},
                   u.id_unidad, {factor.ToString(System.Globalization.CultureInfo.InvariantCulture)}, TRUE, {esBase.ToString().ToUpperInvariant()},
                   {contenedor.ToString().ToUpperInvariant()}, {permiteApertura.ToString().ToUpperInvariant()},
                   {permiteApertura.ToString().ToUpperInvariant()}
            FROM unidad_medida u WHERE u.codigo = '{codigoUnidad}'
            RETURNING id_presentacion;
            """);
    }

    [Fact]
    public async Task UnProductoSimpleConcilaSinDesglosePorqueNoLoTiene()
    {
        if (!HayBase)
        {
            return;
        }

        var servicio = CrearServicio();
        var idProducto = await CrearProductoAsync("S1", TiposFisicos.Simple, "UNIDAD");
        var idUnidadPres = await CrearPresentacionAsync(idProducto, "S1U", 1, 1, "UNIDAD", esBase: true);

        await servicio.IngresarAsync(
            new SolicitudOperacion(idProducto, idDeposito, 240m, idUnidadPres, null, null, null), idUsuario);

        var composicion = await servicio.ObtenerComposicionAsync(idProducto, idDeposito);

        Assert.Equal(240m, composicion!.CantidadBase);
        Assert.Empty(composicion.Contenedores);
        Assert.True(
            composicion.Concilia,
            "Un producto simple no lleva desglose físico: informar que no concilia haría parecer inconsistente a todo el catálogo simple.");
    }

    [Fact]
    public async Task ElIngresoDeUnEmpaquetadoRegistraSusCajasCerradas()
    {
        if (!HayBase)
        {
            return;
        }

        var servicio = CrearServicio();
        var idProducto = await CrearProductoAsync("E1", TiposFisicos.UnitarioEmpaquetado, "UNIDAD");
        var idUnidadPres = await CrearPresentacionAsync(idProducto, "E1U", 1, 1, "UNIDAD", NivelesPresentacion.Unidad, esBase: true);
        var idCaja = await CrearPresentacionAsync(idProducto, "E1C", 200, 200, "UNIDAD", NivelesPresentacion.Caja, permiteApertura: true);
        await EjecutarAsync($"""
            INSERT INTO composicion_presentacion (id_presentacion_padre, id_presentacion_hija, cantidad)
            VALUES ({idCaja}, {idUnidadPres}, 200);
            """);

        var ingreso = await servicio.IngresarAsync(
            new SolicitudOperacion(idProducto, idDeposito, 3m, idCaja, null, null, null), idUsuario);
        Assert.True(ingreso.EsExito);

        var composicion = await servicio.ObtenerComposicionAsync(idProducto, idDeposito);

        Assert.Equal(600m, composicion!.CantidadBase);
        Assert.True(composicion.Concilia, $"base {composicion.CantidadBase} vs compuesta {composicion.CantidadCompuesta}");
        var caja = Assert.Single(composicion.Empaques);
        Assert.Equal(EstadosEmpaque.Cerrado, caja.Estado);
        Assert.Equal(3m, caja.Cantidad);
    }

    [Fact]
    public async Task AbrirUnaCajaConservaLaCantidadBaseYCambiaSuForma()
    {
        if (!HayBase)
        {
            return;
        }

        var servicio = CrearServicio();
        var idProducto = await CrearProductoAsync("E2", TiposFisicos.UnitarioEmpaquetado, "UNIDAD");
        var idUnidadPres = await CrearPresentacionAsync(idProducto, "E2U", 1, 1, "UNIDAD", NivelesPresentacion.Unidad, esBase: true);
        var idCaja = await CrearPresentacionAsync(idProducto, "E2C", 200, 200, "UNIDAD", NivelesPresentacion.Caja, permiteApertura: true);
        await EjecutarAsync($"""
            INSERT INTO composicion_presentacion (id_presentacion_padre, id_presentacion_hija, cantidad)
            VALUES ({idCaja}, {idUnidadPres}, 200);
            """);

        await servicio.IngresarAsync(
            new SolicitudOperacion(idProducto, idDeposito, 2m, idCaja, null, null, null), idUsuario);

        var apertura = await servicio.AbrirEmpaqueAsync(
            new SolicitudApertura(idProducto, idDeposito, idCaja, 1m, null, "Apertura de prueba"), idUsuario);
        Assert.True(apertura.EsExito, $"apertura rechazada: {apertura.Codigo} {apertura.Mensaje}");

        var composicion = await servicio.ObtenerComposicionAsync(idProducto, idDeposito);

        // Abrir no crea ni destruye mercadería.
        Assert.Equal(400m, composicion!.CantidadBase);
        Assert.True(composicion.Concilia, $"base {composicion.CantidadBase} vs compuesta {composicion.CantidadCompuesta}");
        Assert.Equal(1m, composicion.Empaques.Single(e => e.IdPresentacion == idCaja).Cantidad);
        Assert.Equal(200m, composicion.Empaques.Single(e => e.IdPresentacion == idUnidadPres).Cantidad);
        Assert.Equal(EstadosEmpaque.Suelto, composicion.Empaques.Single(e => e.IdPresentacion == idUnidadPres).Estado);
    }

    [Fact]
    public async Task NoPuedenAbrirseMasCajasDeLasQueHay()
    {
        if (!HayBase)
        {
            return;
        }

        var servicio = CrearServicio();
        var idProducto = await CrearProductoAsync("E3", TiposFisicos.UnitarioEmpaquetado, "UNIDAD");
        var idUnidadPres = await CrearPresentacionAsync(idProducto, "E3U", 1, 1, "UNIDAD", NivelesPresentacion.Unidad, esBase: true);
        var idCaja = await CrearPresentacionAsync(idProducto, "E3C", 10, 10, "UNIDAD", NivelesPresentacion.Caja, permiteApertura: true);
        await EjecutarAsync($"""
            INSERT INTO composicion_presentacion (id_presentacion_padre, id_presentacion_hija, cantidad)
            VALUES ({idCaja}, {idUnidadPres}, 10);
            """);

        await servicio.IngresarAsync(
            new SolicitudOperacion(idProducto, idDeposito, 1m, idCaja, null, null, null), idUsuario);

        var apertura = await servicio.AbrirEmpaqueAsync(
            new SolicitudApertura(idProducto, idDeposito, idCaja, 5m, null, null), idUsuario);

        Assert.False(apertura.EsExito);
        Assert.Equal(ErroresInventario.ComposicionInsuficiente, apertura.Codigo);

        // El rechazo no dejó rastro: ni movimiento de apertura ni composición alterada.
        var composicion = await servicio.ObtenerComposicionAsync(idProducto, idDeposito);
        Assert.Equal(1m, composicion!.Empaques.Single().Cantidad);
        Assert.True(composicion.Concilia);
    }

    [Fact]
    public async Task ElGranelIngresaComoContenedoresIndividualesConSuRemanente()
    {
        if (!HayBase)
        {
            return;
        }

        var servicio = CrearServicio();
        var idProducto = await CrearProductoAsync("G1", TiposFisicos.Granel, "KILOGRAMO");
        var idBolsa = await CrearPresentacionAsync(
            idProducto, "G1B", 25, 25, "KILOGRAMO", contenedor: true, permiteApertura: true);

        await servicio.IngresarAsync(
            new SolicitudOperacion(idProducto, idDeposito, 2m, idBolsa, null, null, null), idUsuario);

        var composicion = await servicio.ObtenerComposicionAsync(idProducto, idDeposito);

        Assert.Equal(50m, composicion!.CantidadBase);
        Assert.True(composicion.Concilia);
        Assert.Equal(2, composicion.Contenedores.Count);
        Assert.All(composicion.Contenedores, c =>
        {
            Assert.Equal(EstadosContenedor.Cerrado, c.Estado);
            Assert.Equal(25m, c.Remanente);
        });
    }

    [Fact]
    public async Task VariosContenedoresAbiertosCoexistenYConservanSuRemanente()
    {
        if (!HayBase)
        {
            return;
        }

        var servicio = CrearServicio();
        var idProducto = await CrearProductoAsync("G2", TiposFisicos.Granel, "KILOGRAMO");
        var idBolsa = await CrearPresentacionAsync(
            idProducto, "G2B", 25, 25, "KILOGRAMO", contenedor: true, permiteApertura: true);

        await servicio.IngresarAsync(
            new SolicitudOperacion(idProducto, idDeposito, 2m, idBolsa, null, null, null), idUsuario);

        var composicionInicial = await servicio.ObtenerComposicionAsync(idProducto, idDeposito);
        foreach (var contenedor in composicionInicial!.Contenedores)
        {
            var apertura = await servicio.AbrirContenedorAsync(
                new SolicitudApertura(idProducto, idDeposito, 0, 0m, contenedor.IdContenedor, null), idUsuario);
            Assert.True(apertura.EsExito, $"apertura rechazada: {apertura.Codigo} {apertura.Mensaje}");
        }

        // El egreso consume del más antiguo: vacía el primero y muerde el segundo.
        var egreso = await servicio.EgresarAsync(
            new SolicitudOperacion(idProducto, idDeposito, 30m, null, null, null, null), idUsuario);
        Assert.True(egreso.EsExito);

        var composicion = await servicio.ObtenerComposicionAsync(idProducto, idDeposito);

        Assert.Equal(20m, composicion!.CantidadBase);
        Assert.True(composicion.Concilia, $"base {composicion.CantidadBase} vs compuesta {composicion.CantidadCompuesta}");
        var restante = Assert.Single(composicion.Contenedores);
        Assert.Equal(20m, restante.Remanente);
        Assert.Equal(EstadosContenedor.Abierto, restante.Estado);
    }

    [Fact]
    public async Task NoSePuedeConsumirGranelQueSigueEnContenedoresCerrados()
    {
        if (!HayBase)
        {
            return;
        }

        var servicio = CrearServicio();
        var idProducto = await CrearProductoAsync("G3", TiposFisicos.Granel, "KILOGRAMO");
        var idBolsa = await CrearPresentacionAsync(
            idProducto, "G3B", 25, 25, "KILOGRAMO", contenedor: true, permiteApertura: true);

        await servicio.IngresarAsync(
            new SolicitudOperacion(idProducto, idDeposito, 1m, idBolsa, null, null, null), idUsuario);

        // Hay 25 kg de cantidad base, pero están cerrados: no son consumibles
        // hasta abrir. La apertura automática es US017.
        var egreso = await servicio.EgresarAsync(
            new SolicitudOperacion(idProducto, idDeposito, 5m, null, null, null, null), idUsuario);

        Assert.False(egreso.EsExito);
        Assert.Equal(ErroresInventario.ComposicionInsuficiente, egreso.Codigo);

        var composicion = await servicio.ObtenerComposicionAsync(idProducto, idDeposito);
        Assert.Equal(25m, composicion!.CantidadBase);
        Assert.True(composicion.Concilia);
    }

    [Fact]
    public async Task UnGranelNoIngresaSinContenedorDeReposicion()
    {
        if (!HayBase)
        {
            return;
        }

        var servicio = CrearServicio();
        var idProducto = await CrearProductoAsync("G4", TiposFisicos.Granel, "KILOGRAMO");

        var ingreso = await servicio.IngresarAsync(
            new SolicitudOperacion(idProducto, idDeposito, 10m, null, null, null, null), idUsuario);

        Assert.False(ingreso.EsExito);
        Assert.Equal(ErroresInventario.DatosInvalidos, ingreso.Codigo);
    }

    [Fact]
    public async Task UnProductoConComposicionNoSeAjustaPorCantidadBase()
    {
        if (!HayBase)
        {
            return;
        }

        var servicio = CrearServicio();
        var idProducto = await CrearProductoAsync("E4", TiposFisicos.UnitarioEmpaquetado, "UNIDAD");
        var idUnidadPres = await CrearPresentacionAsync(idProducto, "E4U", 1, 1, "UNIDAD", NivelesPresentacion.Unidad, esBase: true);
        await servicio.IngresarAsync(
            new SolicitudOperacion(idProducto, idDeposito, 10m, idUnidadPres, null, null, null), idUsuario);

        var idMotivo = await EscalarAsync<int>("SELECT id_motivo FROM motivo_ajuste WHERE codigo = 'CONTEO_FISICO';");
        var ajuste = await servicio.AjustarAsync(
            new SolicitudOperacion(idProducto, idDeposito, 7m, null, idMotivo, null, null), idUsuario);

        Assert.False(ajuste.EsExito);
        Assert.Equal(ErroresInventario.DatosInvalidos, ajuste.Codigo);

        var composicion = await servicio.ObtenerComposicionAsync(idProducto, idDeposito);
        Assert.Equal(10m, composicion!.CantidadBase);
        Assert.True(composicion.Concilia);
    }

    [Fact]
    public async Task LaAperturaNoAlteraElSaldoAunqueQuedeRegistradaComoMovimiento()
    {
        if (!HayBase)
        {
            return;
        }

        var servicio = CrearServicio();
        var idProducto = await CrearProductoAsync("E5", TiposFisicos.UnitarioEmpaquetado, "UNIDAD");
        var idUnidadPres = await CrearPresentacionAsync(idProducto, "E5U", 1, 1, "UNIDAD", NivelesPresentacion.Unidad, esBase: true);
        var idCaja = await CrearPresentacionAsync(idProducto, "E5C", 12, 12, "UNIDAD", NivelesPresentacion.Caja, permiteApertura: true);
        await EjecutarAsync($"""
            INSERT INTO composicion_presentacion (id_presentacion_padre, id_presentacion_hija, cantidad)
            VALUES ({idCaja}, {idUnidadPres}, 12);
            """);

        await servicio.IngresarAsync(
            new SolicitudOperacion(idProducto, idDeposito, 1m, idCaja, null, null, null), idUsuario);
        var apertura = await servicio.AbrirEmpaqueAsync(
            new SolicitudApertura(idProducto, idDeposito, idCaja, 1m, null, null), idUsuario);

        Assert.True(apertura.EsExito, $"apertura rechazada: {apertura.Codigo} {apertura.Mensaje}");
        Assert.Equal(12m, apertura.Valor!.SaldoResultante);

        var movimientos = await servicio.ListarMovimientosAsync(idProducto, idDeposito, 10);
        var registroApertura = movimientos.Single(m => m.Tipo == TiposMovimiento.Apertura);
        Assert.Equal(12m, registroApertura.SaldoResultante);

        var existencias = await servicio.ListarExistenciasAsync(idDeposito, idProducto);
        Assert.Equal(12m, existencias.Single().Cantidad);
    }
}
