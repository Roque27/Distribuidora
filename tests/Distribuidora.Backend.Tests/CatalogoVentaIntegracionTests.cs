using System.Globalization;
using Distribuidora.Backend.Catalogo;
using Distribuidora.Backend.Clientes;
using Distribuidora.Backend.Identity;
using Distribuidora.Backend.Identity.Administracion;
using Distribuidora.Backend.Inventario;
using Distribuidora.Backend.Pedidos;
using Distribuidora.Backend.Precios;
using Npgsql;
using Xunit;

namespace Distribuidora.Backend.Tests;

/// <summary>
/// Catálogo cotizable y aislamiento del portal, contra PostgreSQL real.
///
/// Son dos cosas que se prueban juntas porque son la misma pregunta vista de dos
/// lados: qué se le puede ofrecer a un comercio y qué puede tocar su cuenta. La
/// consulta del catálogo vive casi entera en SQL -- vigencias, exclusiones,
/// existencias y ventana paginada -- así que un doble de prueba no probaría nada.
/// </summary>
public sealed class CatalogoVentaIntegracionTests : IAsyncLifetime
{
    private const string VariableConexion = "DISTRIBUIDORA_TEST_CONNECTION";

    private readonly string prefijo = $"CV{Guid.NewGuid():N}"[..10].ToUpperInvariant();
    private NpgsqlDataSource? dataSource;

    private CatalogoVentaService catalogo = null!;
    private PedidoService pedidos = null!;
    private ClienteService clientes = null!;
    private PrecioService precios = null!;

    private int idAdministracion;
    private int idVendedor;
    private int idCuentaComercio;
    private int idCuentaComercioAjeno;

    private int idSucursal;
    private int idSucursalAjena;
    private int idDeposito;
    private int idLista;
    private int idListaAlterna;
    private int idCategoria;

    private int idCliente;
    private int idClienteAjeno;

    private int idBebida;
    private int idBebidaUnidad;
    private int idBebidaPack;
    private int idGranel;
    private int idSinPrecio;

    private bool HayBase => dataSource is not null;

    public async Task InitializeAsync()
    {
        var cadena = Environment.GetEnvironmentVariable(VariableConexion);
        if (string.IsNullOrWhiteSpace(cadena))
        {
            return;
        }

        dataSource = NpgsqlDataSource.Create(cadena);

        var repositorioClientes = new NpgsqlClienteRepository(dataSource);
        var repositorioAsignaciones = new NpgsqlAsignacionComercialRepository(dataSource);
        var repositorioPrecios = new NpgsqlPrecioRepository(dataSource);
        var repositorioAccesos = new NpgsqlAccesoRepository(dataSource);
        var listas = new NpgsqlListaPreciosRepository(dataSource);
        var administracion = new NpgsqlAdministracionRepository(dataSource);
        var productos = new NpgsqlProductoRepository(dataSource);
        var presentaciones = new NpgsqlPresentacionRepository(dataSource);

        clientes = new ClienteService(repositorioClientes, listas);
        precios = new PrecioService(repositorioPrecios, listas, productos, presentaciones);

        pedidos = new PedidoService(
            new NpgsqlPedidoRepository(dataSource),
            repositorioClientes,
            repositorioAsignaciones,
            new AsignacionComercialService(
                repositorioAsignaciones,
                repositorioClientes,
                new NpgsqlUsuarioAdministracionRepository(dataSource),
                administracion),
            new CotizacionService(
                repositorioPrecios, listas, productos, new NpgsqlUnidadRepository(dataSource)),
            administracion,
            repositorioAccesos);

        catalogo = new CatalogoVentaService(
            new NpgsqlCatalogoVentaRepository(dataSource), listas, pedidos);

        idAdministracion = await CrearUsuarioAsync("ADM", RoleCodes.Administracion);
        idVendedor = await CrearUsuarioAsync("VEN", RoleCodes.Vendedor);
        idCuentaComercio = await CrearUsuarioAsync("B2B", RoleCodes.Cliente);
        idCuentaComercioAjeno = await CrearUsuarioAsync("B2X", RoleCodes.Cliente);

        idSucursal = await EscalarAsync<int>(
            $"INSERT INTO sucursal (codigo, nombre) VALUES ('{prefijo}S1', 'Central') RETURNING id_sucursal;");
        idSucursalAjena = await EscalarAsync<int>(
            $"INSERT INTO sucursal (codigo, nombre) VALUES ('{prefijo}S2', 'Ajena') RETURNING id_sucursal;");

        // Las cuentas de comercio no llevan alcance interno: no son empleados.
        // Que puedan pedir igual es justamente lo que hay que comprobar.
        await EjecutarAsync($"""
            INSERT INTO usuario_sucursal (id_usuario, id_sucursal, es_predeterminada) VALUES
                ({idAdministracion}, {idSucursal}, TRUE),
                ({idVendedor}, {idSucursal}, TRUE);
            """);

        idDeposito = await EscalarAsync<int>($"""
            INSERT INTO deposito (id_sucursal, codigo, nombre, es_predeterminado, activo)
            VALUES ({idSucursal}, '{prefijo}D1', 'Central', TRUE, TRUE)
            RETURNING id_deposito;
            """);

        idLista = await EscalarAsync<int>(
            $"INSERT INTO lista_precios (codigo, nombre, activo) VALUES ('{prefijo}L1', 'Lista', TRUE) RETURNING id_lista;");
        idListaAlterna = await EscalarAsync<int>(
            $"INSERT INTO lista_precios (codigo, nombre, activo) VALUES ('{prefijo}L2', 'Alterna', TRUE) RETURNING id_lista;");

        idCategoria = await EscalarAsync<int>(
            $"INSERT INTO categoria (codigo, nombre) VALUES ('{prefijo}C', 'Categoria') RETURNING id_categoria;");

        // Los nombres van con prefijo alfabético para que el orden de la ventana
        // sea el mismo en cada corrida: la paginación se prueba por posición.
        idBebida = await CrearProductoAsync("PB", "A Bebida", granel: false);
        idBebidaUnidad = await CrearPresentacionAsync(idBebida, "UN", "Unidad", 1m, "UNIDAD", esBase: true);
        idBebidaPack = await CrearPresentacionAsync(idBebida, "P6", "Pack x6", 6m, "UNIDAD");

        idGranel = await CrearProductoAsync("PG", "B Almendras", granel: true);
        idSinPrecio = await CrearProductoAsync("PS", "C Sin precio", granel: false);
        await CrearPresentacionAsync(idSinPrecio, "SP", "Unidad", 1m, "UNIDAD", esBase: true);

        await RegistrarPrecioAsync(idBebida, idBebidaUnidad, 1000m);
        await RegistrarPrecioAsync(idBebida, idBebidaPack, 5400m);
        await RegistrarPrecioAsync(idGranel, null, 12000m);

        idCliente = (await clientes.CrearAsync(SolicitudCliente("C1", idLista), idAdministracion))
            .Valor!.IdCliente;
        idClienteAjeno = (await clientes.CrearAsync(SolicitudCliente("C2", idLista), idAdministracion))
            .Valor!.IdCliente;

        await EjecutarAsync($"""
            INSERT INTO cliente_vendedor (id_cliente, id_usuario, vigencia, id_usuario_asigna)
            VALUES ({idCliente}, {idVendedor},
                    tstzrange(NOW() - INTERVAL '1 day', 'infinity', '[)'), {idAdministracion});
            INSERT INTO cliente_usuario (id_cliente, id_usuario, estado, id_usuario_reviso) VALUES
                ({idCliente}, {idCuentaComercio}, 'APROBADA', {idAdministracion}),
                ({idClienteAjeno}, {idCuentaComercioAjeno}, 'APROBADA', {idAdministracion});
            """);
    }

    public async Task DisposeAsync()
    {
        if (dataSource is null)
        {
            return;
        }

        await EjecutarAsync($"""
            DELETE FROM pedido_renglon WHERE id_pedido IN (
                SELECT id_pedido FROM pedido WHERE id_cliente IN (
                    SELECT id_cliente FROM cliente WHERE codigo LIKE '{prefijo}%'));
            DELETE FROM pedido WHERE id_cliente IN (
                SELECT id_cliente FROM cliente WHERE codigo LIKE '{prefijo}%');
            DELETE FROM cliente_usuario WHERE id_cliente IN (
                SELECT id_cliente FROM cliente WHERE codigo LIKE '{prefijo}%');
            DELETE FROM cliente_vendedor WHERE id_cliente IN (
                SELECT id_cliente FROM cliente WHERE codigo LIKE '{prefijo}%');
            DELETE FROM cliente_sucursal WHERE id_cliente IN (
                SELECT id_cliente FROM cliente WHERE codigo LIKE '{prefijo}%');
            DELETE FROM domicilio_cliente WHERE id_cliente IN (
                SELECT id_cliente FROM cliente WHERE codigo LIKE '{prefijo}%');
            DELETE FROM cliente WHERE codigo LIKE '{prefijo}%';
            DELETE FROM precio_lista_sucursal WHERE id_lista IN (
                SELECT id_lista FROM lista_precios WHERE codigo LIKE '{prefijo}%');
            DELETE FROM precio_lista WHERE id_lista IN (
                SELECT id_lista FROM lista_precios WHERE codigo LIKE '{prefijo}%');
            DELETE FROM exclusion_surtido_sucursal WHERE id_sucursal IN (
                SELECT id_sucursal FROM sucursal WHERE codigo LIKE '{prefijo}%');
            DELETE FROM lista_precios WHERE codigo LIKE '{prefijo}%';
            DELETE FROM existencia WHERE id_deposito IN (
                SELECT id_deposito FROM deposito WHERE codigo LIKE '{prefijo}%');
            DELETE FROM deposito WHERE codigo LIKE '{prefijo}%';
            DELETE FROM presentacion WHERE sku LIKE '{prefijo}%';
            DELETE FROM producto WHERE codigo LIKE '{prefijo}%';
            DELETE FROM categoria WHERE codigo LIKE '{prefijo}%';
            DELETE FROM usuario_sucursal WHERE id_sucursal IN (
                SELECT id_sucursal FROM sucursal WHERE codigo LIKE '{prefijo}%');
            DELETE FROM sucursal WHERE codigo LIKE '{prefijo}%';
            DELETE FROM usuarios WHERE nombre_usuario LIKE '{prefijo}%';
            """);

        await dataSource.DisposeAsync();
    }

    // ---------------------------------------------------------- qué se ofrece

    [Fact]
    public async Task ElCatalogoTraeUnaFilaPorModalidadYNoPorProducto()
    {
        if (!HayBase)
        {
            return;
        }

        var pagina = await ConsultarAsync();

        var bebida = Assert.Single(pagina.Productos, p => p.IdProducto == idBebida);
        Assert.Equal(2, bebida.Modalidades.Count);
        Assert.Contains(bebida.Modalidades, m => m.IdPresentacion == idBebidaUnidad && m.Precio == 1000m);
        Assert.Contains(bebida.Modalidades, m => m.IdPresentacion == idBebidaPack && m.Precio == 5400m);
    }

    [Fact]
    public async Task UnProductoSinPrecioNoLlegaAlCatalogo()
    {
        if (!HayBase)
        {
            return;
        }

        var pagina = await ConsultarAsync();

        Assert.DoesNotContain(pagina.Productos, p => p.IdProducto == idSinPrecio);
    }

    [Fact]
    public async Task ElGranelLlegaComoModalidadConMinimoEIncremento()
    {
        if (!HayBase)
        {
            return;
        }

        var pagina = await ConsultarAsync();

        var producto = Assert.Single(pagina.Productos, p => p.IdProducto == idGranel);
        var modalidad = Assert.Single(producto.Modalidades);

        Assert.True(modalidad.EsGranel);
        Assert.Null(modalidad.IdPresentacion);
        Assert.Equal(0.25m, modalidad.CantidadMinima);
        Assert.Equal(0.25m, modalidad.Incremento);
        Assert.Equal("KILOGRAMO", modalidad.Unidad);
    }

    [Fact]
    public async Task UnaPresentacionNoLlevaMinimoNiIncrementoDelGranel()
    {
        if (!HayBase)
        {
            return;
        }

        var pagina = await ConsultarAsync();
        var bebida = Assert.Single(pagina.Productos, p => p.IdProducto == idBebida);

        Assert.All(bebida.Modalidades, modalidad =>
        {
            Assert.False(modalidad.EsGranel);
            Assert.Null(modalidad.CantidadMinima);
            Assert.Null(modalidad.Incremento);
        });
    }

    [Fact]
    public async Task UnPrecioVencidoDejaDeCotizar()
    {
        if (!HayBase)
        {
            return;
        }

        // Se cierra la vigencia del pack en el pasado: la bebida sigue en el
        // catálogo por su unidad, pero el pack ya no.
        await EjecutarAsync($"""
            UPDATE precio_lista
            SET vigencia = tstzrange(lower(vigencia), NOW() - INTERVAL '1 hour', '[)')
            WHERE id_lista = {idLista} AND id_presentacion = {idBebidaPack};
            """);

        var pagina = await ConsultarAsync();
        var bebida = Assert.Single(pagina.Productos, p => p.IdProducto == idBebida);

        Assert.Equal(idBebidaUnidad, Assert.Single(bebida.Modalidades).IdPresentacion);
    }

    [Fact]
    public async Task UnaPresentacionDeshabilitadaNoAparece()
    {
        if (!HayBase)
        {
            return;
        }

        await EjecutarAsync(
            $"UPDATE presentacion SET habilitada_venta = FALSE WHERE id_presentacion = {idBebidaPack};");

        var pagina = await ConsultarAsync();
        var bebida = Assert.Single(pagina.Productos, p => p.IdProducto == idBebida);

        Assert.Equal(idBebidaUnidad, Assert.Single(bebida.Modalidades).IdPresentacion);
    }

    /// <summary>
    /// La ventana pagina productos y tiene que exigir modalidad **vendible** con
    /// precio, no solo precio. Con la condición laxa el producto entraba a la
    /// página y salía después al no aportar ninguna modalidad, y cada página
    /// volvía corta: sobre la medición de 5.000 productos eran 167 de 3.750.
    /// </summary>
    [Fact]
    public async Task UnProductoConPrecioPeroSinModalidadVendibleNoOcupaLugarEnLaPagina()
    {
        if (!HayBase)
        {
            return;
        }

        await EjecutarAsync($"""
            UPDATE presentacion SET habilitada_venta = FALSE WHERE id_producto = {idBebida};
            """);

        var pagina = await ConsultarAsync(tamano: 1);

        // Con la bebida fuera, el primer producto de la ventana es el granel y no
        // una página vacía seguida del granel en la segunda.
        Assert.Equal(idGranel, Assert.Single(pagina.Productos).IdProducto);
    }

    // ------------------------------------------------------------- surtido

    [Fact]
    public async Task LaExclusionDeSurtidoSacaAlProductoEntero()
    {
        if (!HayBase)
        {
            return;
        }

        await ExcluirAsync(idBebida, null);

        var pagina = await ConsultarAsync();

        Assert.DoesNotContain(pagina.Productos, p => p.IdProducto == idBebida);
    }

    [Fact]
    public async Task LaExclusionDeUnaModalidadDejaEnPieALasOtras()
    {
        if (!HayBase)
        {
            return;
        }

        await ExcluirAsync(idBebida, idBebidaPack);

        var pagina = await ConsultarAsync();
        var bebida = Assert.Single(pagina.Productos, p => p.IdProducto == idBebida);

        Assert.Equal(idBebidaUnidad, Assert.Single(bebida.Modalidades).IdPresentacion);
    }

    [Fact]
    public async Task LaExclusionDeUnaSucursalNoAfectaALaOtra()
    {
        if (!HayBase)
        {
            return;
        }

        await ExcluirAsync(idBebida, null, idSucursalAjena);

        var pagina = await ConsultarAsync();

        Assert.Contains(pagina.Productos, p => p.IdProducto == idBebida);
    }

    // -------------------------------------------------------------- precio

    [Fact]
    public async Task ElOverrideDeLaSucursalPisaAlImporteGlobalYLoDice()
    {
        if (!HayBase)
        {
            return;
        }

        var registrado = await precios.RegistrarOverrideAsync(
            new SolicitudPrecioSucursal(
                idLista, idSucursal, idBebida, idBebidaUnidad, 1500m,
                DateTimeOffset.UtcNow.AddDays(-1), null),
            idAdministracion);
        Assert.True(registrado.EsExito, registrado.Mensaje);

        var pagina = await ConsultarAsync();
        var bebida = Assert.Single(pagina.Productos, p => p.IdProducto == idBebida);

        var unidad = Assert.Single(bebida.Modalidades, m => m.IdPresentacion == idBebidaUnidad);
        Assert.Equal(1500m, unidad.Precio);
        Assert.Equal(OrigenPrecio.Sucursal, unidad.Origen);

        // El pack no tiene override y sigue viniendo del importe global.
        var pack = Assert.Single(bebida.Modalidades, m => m.IdPresentacion == idBebidaPack);
        Assert.Equal(5400m, pack.Precio);
        Assert.Equal(OrigenPrecio.Global, pack.Origen);
    }

    /// <summary>
    /// La lista sale del cliente y no de la petición. Se comprueba moviendo al
    /// cliente a una lista donde solo la unidad tiene precio: si el catálogo
    /// mirara la predeterminada, el pack seguiría apareciendo.
    /// </summary>
    [Fact]
    public async Task ElCatalogoCotizaConLaListaDelClienteYNoConOtra()
    {
        if (!HayBase)
        {
            return;
        }

        var registrado = await precios.RegistrarAsync(
            new SolicitudPrecio(
                idListaAlterna, idBebida, idBebidaUnidad, 777m,
                DateTimeOffset.UtcNow.AddDays(-1), null),
            idAdministracion);
        Assert.True(registrado.EsExito, registrado.Mensaje);

        await EjecutarAsync(
            $"UPDATE cliente SET id_lista = {idListaAlterna} WHERE id_cliente = {idCliente};");

        var pagina = await ConsultarAsync();
        var bebida = Assert.Single(pagina.Productos, p => p.IdProducto == idBebida);

        Assert.Equal(777m, Assert.Single(bebida.Modalidades).Precio);
        Assert.DoesNotContain(pagina.Productos, p => p.IdProducto == idGranel);
    }

    [Fact]
    public async Task UnaListaInactivaNoDevuelveUnCatalogoDeOtraLista()
    {
        if (!HayBase)
        {
            return;
        }

        await EjecutarAsync($"UPDATE lista_precios SET activo = FALSE WHERE id_lista = {idLista};");

        var resultado = await catalogo.ConsultarAsync(Filtro(), Administracion());

        Assert.False(resultado.EsExito);
        Assert.Equal(ErroresPedidos.DatosInvalidos, resultado.Codigo);
    }

    // --------------------------------------------------------------- stock

    [Fact]
    public async Task LaSenalDeStockEsPorModalidadYNoPorProducto()
    {
        if (!HayBase)
        {
            return;
        }

        // Tres unidades base alcanzan para la unidad pero no para el pack de seis.
        await EjecutarAsync($"""
            INSERT INTO existencia (id_producto, id_deposito, cantidad)
            VALUES ({idBebida}, {idDeposito}, 3);
            """);

        var pagina = await ConsultarAsync();
        var bebida = Assert.Single(pagina.Productos, p => p.IdProducto == idBebida);

        Assert.True(Assert.Single(bebida.Modalidades, m => m.IdPresentacion == idBebidaUnidad).HayStock);
        Assert.False(Assert.Single(bebida.Modalidades, m => m.IdPresentacion == idBebidaPack).HayStock);
    }

    [Fact]
    public async Task ElStockDeOtraSucursalNoEnciendeLaSenal()
    {
        if (!HayBase)
        {
            return;
        }

        var idDepositoAjeno = await EscalarAsync<int>($"""
            INSERT INTO deposito (id_sucursal, codigo, nombre, es_predeterminado, activo)
            VALUES ({idSucursalAjena}, '{prefijo}D2', 'Ajeno', TRUE, TRUE)
            RETURNING id_deposito;
            """);

        await EjecutarAsync($"""
            INSERT INTO existencia (id_producto, id_deposito, cantidad)
            VALUES ({idBebida}, {idDepositoAjeno}, 500);
            """);

        var pagina = await ConsultarAsync();
        var bebida = Assert.Single(pagina.Productos, p => p.IdProducto == idBebida);

        Assert.All(bebida.Modalidades, modalidad => Assert.False(modalidad.HayStock));
    }

    [Fact]
    public async Task UnDepositoInactivoNoSumaAlStock()
    {
        if (!HayBase)
        {
            return;
        }

        await EjecutarAsync($"""
            INSERT INTO existencia (id_producto, id_deposito, cantidad)
            VALUES ({idBebida}, {idDeposito}, 500);
            UPDATE deposito SET activo = FALSE WHERE id_deposito = {idDeposito};
            """);

        var pagina = await ConsultarAsync();
        var bebida = Assert.Single(pagina.Productos, p => p.IdProducto == idBebida);

        Assert.All(bebida.Modalidades, modalidad => Assert.False(modalidad.HayStock));
    }

    [Fact]
    public async Task SoloConStockDescartaLasModalidadesQueNoAlcanzan()
    {
        if (!HayBase)
        {
            return;
        }

        await EjecutarAsync($"""
            INSERT INTO existencia (id_producto, id_deposito, cantidad)
            VALUES ({idBebida}, {idDeposito}, 3);
            """);

        var pagina = await ConsultarAsync(soloConStock: true);
        var bebida = Assert.Single(pagina.Productos, p => p.IdProducto == idBebida);

        Assert.Equal(idBebidaUnidad, Assert.Single(bebida.Modalidades).IdPresentacion);

        // El granel no tiene existencia: se va entero, no queda con cero
        // modalidades.
        Assert.DoesNotContain(pagina.Productos, p => p.IdProducto == idGranel);
    }

    // ---------------------------------------------------------- paginación

    [Fact]
    public async Task LaPaginaCuentaProductosYNoModalidades()
    {
        if (!HayBase)
        {
            return;
        }

        var pagina = await ConsultarAsync(tamano: 1);

        var unico = Assert.Single(pagina.Productos);
        Assert.Equal(idBebida, unico.IdProducto);

        // Un producto en la página, pero sus dos modalidades enteras: cortar por
        // filas perdería la segunda.
        Assert.Equal(2, unico.Modalidades.Count);
        Assert.True(pagina.HayMas);
    }

    [Fact]
    public async Task LaSegundaPaginaSigueDondeTerminoLaPrimera()
    {
        if (!HayBase)
        {
            return;
        }

        var segunda = await ConsultarAsync(numero: 2, tamano: 1);

        Assert.Equal(idGranel, Assert.Single(segunda.Productos).IdProducto);
        Assert.False(segunda.HayMas);
    }

    /// <summary>
    /// El salto de la página siguiente se calcula sobre la ventana de productos,
    /// así que <c>HayMas</c> tiene que contestar por la ventana. Si contestara por
    /// lo que sobrevivió al filtro de stock, una página donde el filtro se llevó
    /// todo diría que el catálogo se terminó cuando todavía faltan páginas.
    /// </summary>
    [Fact]
    public async Task HayMasContestaPorLaVentanaAunqueElFiltroDeStockVacieLaPagina()
    {
        if (!HayBase)
        {
            return;
        }

        var pagina = await ConsultarAsync(tamano: 1, soloConStock: true);

        Assert.Empty(pagina.Productos);
        Assert.True(pagina.HayMas);
    }

    [Fact]
    public async Task LaBusquedaPorTextoFiltraPorNombreYPorCodigo()
    {
        if (!HayBase)
        {
            return;
        }

        var porNombre = await ConsultarAsync(texto: "almendras");
        Assert.Equal(idGranel, Assert.Single(porNombre.Productos).IdProducto);

        var porCodigo = await ConsultarAsync(texto: $"{prefijo}PB");
        Assert.Equal(idBebida, Assert.Single(porCodigo.Productos).IdProducto);
    }

    // ------------------------------------------------------------- alcance

    [Fact]
    public async Task UnVendedorNoVeElCatalogoDeUnClienteFueraDeSuCartera()
    {
        if (!HayBase)
        {
            return;
        }

        var propio = await catalogo.ConsultarAsync(Filtro(), Vendedor());
        Assert.True(propio.EsExito, propio.Mensaje);

        var ajeno = await catalogo.ConsultarAsync(Filtro(idClienteAjeno), Vendedor());

        Assert.False(ajeno.EsExito);
        Assert.Equal(ErroresPedidos.FueraDeCartera, ajeno.Codigo);
    }

    [Fact]
    public async Task NadieVeElCatalogoDeUnaSucursalDondeElClienteNoCompra()
    {
        if (!HayBase)
        {
            return;
        }

        var resultado = await catalogo.ConsultarAsync(
            Filtro(idCliente, idSucursalAjena), Administracion());

        Assert.False(resultado.EsExito);
        Assert.Equal(ErroresPedidos.SucursalNoHabilitada, resultado.Codigo);
    }

    [Fact]
    public async Task UnClienteInactivoNoTieneCatalogo()
    {
        if (!HayBase)
        {
            return;
        }

        await EjecutarAsync($"UPDATE cliente SET activo = FALSE WHERE id_cliente = {idCliente};");

        var resultado = await catalogo.ConsultarAsync(Filtro(), Administracion());

        Assert.False(resultado.EsExito);
        Assert.Equal(ErroresPedidos.ClienteInactivo, resultado.Codigo);
    }

    // ------------------------------------------------- aislamiento del portal

    [Fact]
    public async Task LaCuentaDeComercioOperaSuPropioCatalogoSinAlcanceInterno()
    {
        if (!HayBase)
        {
            return;
        }

        // No tiene ninguna fila en usuario_sucursal: si el catálogo le exigiera
        // alcance interno, un comercio no podría comprar nunca.
        var resultado = await catalogo.ConsultarAsync(Filtro(), CuentaComercio());

        Assert.True(resultado.EsExito, resultado.Mensaje);
        Assert.NotEmpty(resultado.Valor!.Productos);
    }

    [Fact]
    public async Task LaCuentaDeComercioNoVeElCatalogoDeOtroComercio()
    {
        if (!HayBase)
        {
            return;
        }

        var resultado = await catalogo.ConsultarAsync(Filtro(idClienteAjeno), CuentaComercio());

        Assert.False(resultado.EsExito);
        Assert.Equal(ErroresPedidos.FueraDeAlcance, resultado.Codigo);
    }

    [Fact]
    public async Task LaCuentaDeComercioNoAbreUnPedidoParaOtroComercio()
    {
        if (!HayBase)
        {
            return;
        }

        var resultado = await pedidos.AbrirBorradorAsync(
            new SolicitudPedido(
                idClienteAjeno, idSucursal, CanalPedido.WebB2B, null, null, null),
            CuentaComercio());

        Assert.False(resultado.EsExito);
        Assert.Equal(ErroresPedidos.FueraDeAlcance, resultado.Codigo);
    }

    [Fact]
    public async Task LaCuentaDeComercioNoLeeElPedidoDeOtroComercio()
    {
        if (!HayBase)
        {
            return;
        }

        var ajeno = await pedidos.AbrirBorradorAsync(
            new SolicitudPedido(
                idClienteAjeno, idSucursal, CanalPedido.WebB2B, null, null, null),
            CuentaComercioAjena());
        Assert.True(ajeno.EsExito, ajeno.Mensaje);

        var lectura = await pedidos.ObtenerAsync(ajeno.Valor!.IdPedido, CuentaComercio());

        Assert.False(lectura.EsExito);
        Assert.Equal(ErroresPedidos.FueraDeAlcance, lectura.Codigo);
    }

    [Fact]
    public async Task LaCuentaDeComercioNoAgregaRenglonesAlPedidoDeOtro()
    {
        if (!HayBase)
        {
            return;
        }

        var ajeno = await pedidos.AbrirBorradorAsync(
            new SolicitudPedido(
                idClienteAjeno, idSucursal, CanalPedido.WebB2B, null, null, null),
            CuentaComercioAjena());
        Assert.True(ajeno.EsExito, ajeno.Mensaje);

        var intento = await pedidos.GuardarRenglonAsync(
            ajeno.Valor!.IdPedido,
            new SolicitudRenglon(idBebida, idBebidaUnidad, 1),
            CuentaComercio());

        Assert.False(intento.EsExito);
        Assert.Equal(ErroresPedidos.FueraDeAlcance, intento.Codigo);
    }

    [Fact]
    public async Task LaCuentaDeComercioTomaYConfirmaSuPropioPedido()
    {
        if (!HayBase)
        {
            return;
        }

        var abierto = await pedidos.AbrirBorradorAsync(
            new SolicitudPedido(idCliente, idSucursal, CanalPedido.WebB2B, null, null, null),
            CuentaComercio());
        Assert.True(abierto.EsExito, abierto.Mensaje);

        var conRenglon = await pedidos.GuardarRenglonAsync(
            abierto.Valor!.IdPedido,
            new SolicitudRenglon(idBebida, idBebidaUnidad, 2),
            CuentaComercio());
        Assert.True(conRenglon.EsExito, conRenglon.Mensaje);

        var leido = await pedidos.ObtenerAsync(abierto.Valor.IdPedido, CuentaComercio());

        Assert.True(leido.EsExito, leido.Mensaje);
        Assert.Equal(CanalPedido.WebB2B, leido.Valor!.Canal);
        Assert.Equal(2000m, leido.Valor.Total);
    }

    // -------------------------------------------------- bandeja y su recorte

    /// <summary>
    /// La bandeja sin filtros es la pantalla inicial del vendedor, así que el
    /// recorte por cartera no puede depender de que la pantalla mande el filtro:
    /// pedir la misma URL a mano devolvería los pedidos de toda la instalación.
    /// </summary>
    [Fact]
    public async Task LaBandejaDeUnVendedorSoloTraeLosPedidosDeSuCartera()
    {
        if (!HayBase)
        {
            return;
        }

        var propio = await AbrirComoAdministracionAsync(idCliente);
        var ajeno = await AbrirComoAdministracionAsync(idClienteAjeno);

        var bandeja = await pedidos.BuscarAsync(Bandeja(), Vendedor());
        var identificadores = bandeja.Elementos.Select(p => p.IdPedido).ToArray();

        Assert.Contains(propio, identificadores);
        Assert.DoesNotContain(ajeno, identificadores);
    }

    [Fact]
    public async Task LaBandejaDeAdministracionNoSeRecorta()
    {
        if (!HayBase)
        {
            return;
        }

        var propio = await AbrirComoAdministracionAsync(idCliente);
        var ajeno = await AbrirComoAdministracionAsync(idClienteAjeno);

        var bandeja = await pedidos.BuscarAsync(Bandeja(), Administracion());
        var identificadores = bandeja.Elementos.Select(p => p.IdPedido).ToArray();

        Assert.Contains(propio, identificadores);
        Assert.Contains(ajeno, identificadores);
    }

    [Fact]
    public async Task LaBandejaDeUnaCuentaDeComercioSoloTraeSusPedidos()
    {
        if (!HayBase)
        {
            return;
        }

        var propio = await AbrirComoAdministracionAsync(idCliente);
        var ajeno = await AbrirComoAdministracionAsync(idClienteAjeno);

        var bandeja = await pedidos.BuscarAsync(Bandeja(), CuentaComercio());
        var identificadores = bandeja.Elementos.Select(p => p.IdPedido).ToArray();

        Assert.Contains(propio, identificadores);
        Assert.DoesNotContain(ajeno, identificadores);
    }

    /// <summary>
    /// Filtrar por un cliente ajeno no ensancha el recorte: la condición de la
    /// cartera y la del filtro se aplican las dos, no una en lugar de la otra.
    /// </summary>
    [Fact]
    public async Task ElFiltroPorClienteNoEsquivaLaCartera()
    {
        if (!HayBase)
        {
            return;
        }

        await AbrirComoAdministracionAsync(idClienteAjeno);

        var bandeja = await pedidos.BuscarAsync(
            Bandeja() with { IdCliente = idClienteAjeno }, Vendedor());

        Assert.Empty(bandeja.Elementos);
    }

    [Fact]
    public async Task UnVendedorNoLeeElPedidoDeUnClienteFueraDeSuCartera()
    {
        if (!HayBase)
        {
            return;
        }

        var ajeno = await AbrirComoAdministracionAsync(idClienteAjeno);

        var lectura = await pedidos.ObtenerAsync(ajeno, Vendedor());

        Assert.False(lectura.EsExito);
        Assert.Equal(ErroresPedidos.FueraDeCartera, lectura.Codigo);
    }

    // ------------------------------------------------------------ auxiliares

    private static FiltroPedidos Bandeja()
    {
        return new FiltroPedidos(null, null, null, null, null, null, null, null, 1, 100);
    }

    private async Task<int> AbrirComoAdministracionAsync(int cliente)
    {
        var abierto = await pedidos.AbrirBorradorAsync(
            new SolicitudPedido(cliente, idSucursal, CanalPedido.WebCore, null, null, null),
            Administracion());

        Assert.True(abierto.EsExito, abierto.Mensaje);
        return abierto.Valor!.IdPedido;
    }

    private FiltroCatalogo Filtro(int? cliente = null, int? sucursal = null)
    {
        return new FiltroCatalogo(
            cliente ?? idCliente, sucursal ?? idSucursal, null, null, false, 1, 25);
    }

    private async Task<PaginaCatalogo> ConsultarAsync(
        string? texto = null,
        bool soloConStock = false,
        int numero = 1,
        int tamano = 25)
    {
        var resultado = await catalogo.ConsultarAsync(
            new FiltroCatalogo(idCliente, idSucursal, texto, null, soloConStock, numero, tamano),
            Administracion());

        Assert.True(resultado.EsExito, resultado.Mensaje);
        return resultado.Valor!;
    }

    private TomadorDePedido Administracion() =>
        new(idAdministracion, RoleCodes.Administracion);

    private TomadorDePedido Vendedor() => new(idVendedor, RoleCodes.Vendedor);

    private TomadorDePedido CuentaComercio() => new(idCuentaComercio, RoleCodes.Cliente);

    private TomadorDePedido CuentaComercioAjena() => new(idCuentaComercioAjeno, RoleCodes.Cliente);

    private Task ExcluirAsync(int idProducto, int? idPresentacion, int? sucursal = null)
    {
        return EjecutarAsync($"""
            INSERT INTO exclusion_surtido_sucursal (id_sucursal, id_producto, id_presentacion, id_usuario)
            VALUES ({sucursal ?? idSucursal}, {idProducto},
                    {(idPresentacion is null ? "NULL" : idPresentacion.Value.ToString(CultureInfo.InvariantCulture))},
                    {idAdministracion});
            """);
    }

    private SolicitudCliente SolicitudCliente(string sufijo, int lista)
    {
        return new SolicitudCliente(
            $"{prefijo}{sufijo}", $"Comercio {sufijo}", null, null, null, lista, idSucursal);
    }

    private async Task RegistrarPrecioAsync(int idProducto, int? idPresentacion, decimal importe)
    {
        var resultado = await precios.RegistrarAsync(
            new SolicitudPrecio(
                idLista, idProducto, idPresentacion, importe,
                DateTimeOffset.UtcNow.AddDays(-30), null),
            idAdministracion);

        Assert.True(resultado.EsExito, resultado.Mensaje);
    }

    private Task<int> CrearProductoAsync(string sufijo, string nombre, bool granel)
    {
        var unidad = granel ? "KILOGRAMO" : "UNIDAD";
        var columnas = granel
            ? "TRUE, 0.25, 0.25"
            : "FALSE, NULL, NULL";

        return EscalarAsync<int>($"""
            INSERT INTO producto (
                codigo, nombre, id_categoria, id_unidad_base, tipo_fisico, vendible, estado,
                venta_granel, cantidad_minima_venta, incremento_venta)
            SELECT '{prefijo}{sufijo}', '{nombre}', {idCategoria}, u.id_unidad,
                   '{(granel ? "GRANEL" : "UNITARIO_EMPAQUETADO")}', TRUE, 'ACTIVO', {columnas}
            FROM unidad_medida u WHERE u.codigo = '{unidad}'
            RETURNING id_producto;
            """);
    }

    private Task<int> CrearPresentacionAsync(
        int idProducto,
        string sufijo,
        string nombre,
        decimal factor,
        string unidad,
        bool esBase = false)
    {
        var texto = factor.ToString(CultureInfo.InvariantCulture);
        return EscalarAsync<int>($"""
            INSERT INTO presentacion (
                id_producto, sku, nombre, cantidad_contenida, id_unidad_contenida,
                factor_base, habilitada_venta, es_base)
            SELECT {idProducto}, '{prefijo}{sufijo}', '{nombre}', {texto}, u.id_unidad, {texto}, TRUE,
                   {(esBase ? "TRUE" : "FALSE")}
            FROM unidad_medida u WHERE u.codigo = '{unidad}'
            RETURNING id_presentacion;
            """);
    }

    private Task<int> CrearUsuarioAsync(string sufijo, string codigoRol)
    {
        return EscalarAsync<int>($"""
            INSERT INTO usuarios (id_rol, email, nombre_usuario, password_hash)
            SELECT r.id_rol, '{prefijo.ToLowerInvariant()}{sufijo.ToLowerInvariant()}@prueba.local',
                   '{prefijo}{sufijo}', NULL
            FROM roles r WHERE r.codigo = '{codigoRol}'
            RETURNING id_usuario;
            """);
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
}
