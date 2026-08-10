using System.Globalization;
using Distribuidora.Backend.Catalogo;
using Distribuidora.Backend.Clientes;
using Distribuidora.Backend.Identity.Administracion;
using Distribuidora.Backend.Inventario;
using Distribuidora.Backend.Pedidos;
using Distribuidora.Backend.Precios;
using Npgsql;
using Xunit;

namespace Distribuidora.Backend.Tests;

/// <summary>
/// Pedidos contra PostgreSQL real.
///
/// Lo que importa vive en el motor y en la composición con US014: la instantánea
/// se congela al confirmar, el número sale de una secuencia dentro de la misma
/// sentencia que cambia el estado, y el precio lo pone la cotización y nunca el
/// request.
/// </summary>
public sealed class PedidosIntegracionTests : IAsyncLifetime
{
    private const string VariableConexion = "DISTRIBUIDORA_TEST_CONNECTION";

    private readonly string prefijo = $"PD{Guid.NewGuid():N}"[..10].ToUpperInvariant();
    private NpgsqlDataSource? dataSource;

    private PedidoService pedidos = null!;
    private NpgsqlPedidoRepository repositorio = null!;
    private ClienteService clientes = null!;
    private PrecioService precios = null!;

    private int idAdministracion;
    private int idVendedor;
    private int idSucursal;
    private int idSucursalAjena;
    private int idLista;
    private int idCliente;
    private int idClienteAjeno;
    private int idDomicilio;

    private int idProductoSimple;
    private int idUnidad;
    private int idPack;
    private int idProductoGranel;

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
        var listas = new NpgsqlListaPreciosRepository(dataSource);
        var administracion = new NpgsqlAdministracionRepository(dataSource);
        var productos = new NpgsqlProductoRepository(dataSource);
        var presentaciones = new NpgsqlPresentacionRepository(dataSource);

        repositorio = new NpgsqlPedidoRepository(dataSource);
        clientes = new ClienteService(repositorioClientes, listas);
        precios = new PrecioService(repositorioPrecios, listas, productos, presentaciones);

        var comercial = new AsignacionComercialService(
            repositorioAsignaciones,
            repositorioClientes,
            new NpgsqlUsuarioAdministracionRepository(dataSource),
            administracion);

        pedidos = new PedidoService(
            repositorio,
            repositorioClientes,
            repositorioAsignaciones,
            comercial,
            new CotizacionService(
                repositorioPrecios, listas, productos, new NpgsqlUnidadRepository(dataSource)),
            administracion,
            new NpgsqlAccesoRepository(dataSource));

        idAdministracion = await CrearUsuarioAsync("ADM", "ADMINISTRACION");
        idVendedor = await CrearUsuarioAsync("VEN", "VENDEDOR");

        idSucursal = await EscalarAsync<int>(
            $"INSERT INTO sucursal (codigo, nombre) VALUES ('{prefijo}S1', 'Central') RETURNING id_sucursal;");
        idSucursalAjena = await EscalarAsync<int>(
            $"INSERT INTO sucursal (codigo, nombre) VALUES ('{prefijo}S2', 'Ajena') RETURNING id_sucursal;");

        // Los dos usuarios operan en la sucursal principal; la ajena queda fuera
        // del alcance de los dos, para poder probar el rechazo.
        await EjecutarAsync($"""
            INSERT INTO usuario_sucursal (id_usuario, id_sucursal, es_predeterminada) VALUES
                ({idAdministracion}, {idSucursal}, TRUE),
                ({idVendedor}, {idSucursal}, TRUE);
            """);

        idLista = await EscalarAsync<int>(
            $"INSERT INTO lista_precios (codigo, nombre, activo) VALUES ('{prefijo}L', 'Lista', TRUE) RETURNING id_lista;");

        var idCategoria = await EscalarAsync<int>(
            $"INSERT INTO categoria (codigo, nombre) VALUES ('{prefijo}C', 'Categoria') RETURNING id_categoria;");

        idProductoSimple = await EscalarAsync<int>($"""
            INSERT INTO producto (codigo, nombre, id_categoria, id_unidad_base, tipo_fisico, vendible, estado)
            SELECT '{prefijo}PS', 'Bebida', {idCategoria}, u.id_unidad, 'UNITARIO_EMPAQUETADO', TRUE, 'ACTIVO'
            FROM unidad_medida u WHERE u.codigo = 'UNIDAD'
            RETURNING id_producto;
            """);

        idUnidad = await CrearPresentacionAsync(idProductoSimple, "UN", "Unidad", 1m, "UNIDAD", esBase: true);
        idPack = await CrearPresentacionAsync(idProductoSimple, "P6", "Pack x6", 6m, "UNIDAD");

        idProductoGranel = await EscalarAsync<int>($"""
            INSERT INTO producto (
                codigo, nombre, id_categoria, id_unidad_base, tipo_fisico, vendible, estado,
                venta_granel, cantidad_minima_venta, incremento_venta)
            SELECT '{prefijo}PG', 'Almendras', {idCategoria}, u.id_unidad, 'GRANEL', TRUE, 'ACTIVO',
                   TRUE, 0.25, 0.25
            FROM unidad_medida u WHERE u.codigo = 'KILOGRAMO'
            RETURNING id_producto;
            """);

        await RegistrarPrecioAsync(idProductoSimple, idUnidad, 1000m);
        await RegistrarPrecioAsync(idProductoSimple, idPack, 5400m);
        await RegistrarPrecioAsync(idProductoGranel, null, 12000m);

        idCliente = (await clientes.CrearAsync(SolicitudCliente("C1"), idAdministracion)).Valor!.IdCliente;
        idClienteAjeno = (await clientes.CrearAsync(SolicitudCliente("C2"), idAdministracion)).Valor!.IdCliente;

        idDomicilio = (await clientes.GuardarDomicilioAsync(
            idCliente,
            0,
            new SolicitudDomicilio(
                "Av. Siempreviva", "742", null, null, "Springfield", null, null, null,
                true, false, true, true))).Valor!.IdDomicilio;

        // El vendedor lleva a este cliente en su cartera; el otro queda afuera.
        await EjecutarAsync($"""
            INSERT INTO cliente_vendedor (id_cliente, id_usuario, vigencia, id_usuario_asigna)
            VALUES ({idCliente}, {idVendedor},
                    tstzrange(NOW() - INTERVAL '1 day', 'infinity', '[)'), {idAdministracion});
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

    // ------------------------------------------------------------ borrador

    [Fact]
    public async Task AbrirDosVecesDevuelveElMismoBorrador()
    {
        if (!HayBase)
        {
            return;
        }

        var primero = await pedidos.AbrirBorradorAsync(Solicitud(), Administracion());
        var segundo = await pedidos.AbrirBorradorAsync(Solicitud(), Administracion());

        Assert.True(primero.EsExito, primero.Mensaje);
        Assert.Equal(primero.Valor!.IdPedido, segundo.Valor!.IdPedido);
        Assert.Null(primero.Valor.Numero);
    }

    [Fact]
    public async Task ElPrecioLoPoneLaCotizacionYNoElRequest()
    {
        if (!HayBase)
        {
            return;
        }

        var pedido = await AbrirAsync();

        // La solicitud de renglón solo lleva qué y cuánto: no hay dónde poner un
        // importe, así que no hay importe que manipular.
        var conRenglon = await pedidos.GuardarRenglonAsync(
            pedido.IdPedido, new SolicitudRenglon(idProductoSimple, idUnidad, 3), Administracion());

        Assert.True(conRenglon.EsExito, conRenglon.Mensaje);

        var renglon = Assert.Single(conRenglon.Valor!.Renglones);
        Assert.Equal(1000m, renglon.PrecioUnitario);
        Assert.Equal(3000m, renglon.Subtotal);
        Assert.Equal(3000m, conRenglon.Valor.Total);
    }

    [Fact]
    public async Task CadaModalidadLlevaSuPrecioYUnMismoProductoEntraDosVeces()
    {
        if (!HayBase)
        {
            return;
        }

        var pedido = await AbrirAsync();
        await AgregarAsync(pedido.IdPedido, idProductoSimple, idUnidad, 2);
        var conPack = await AgregarAsync(pedido.IdPedido, idProductoSimple, idPack, 1);

        // Unidad y pack son dos modalidades del mismo producto: dos renglones,
        // con precios que no se deducen uno del otro.
        Assert.Equal(2, conPack.Renglones.Count);
        Assert.Equal(2000m + 5400m, conPack.Total);
    }

    [Fact]
    public async Task AgregarLaMismaModalidadCorrigeLaCantidadEnLugarDeDuplicarla()
    {
        if (!HayBase)
        {
            return;
        }

        var pedido = await AbrirAsync();
        await AgregarAsync(pedido.IdPedido, idProductoSimple, idUnidad, 2);
        var corregido = await AgregarAsync(pedido.IdPedido, idProductoSimple, idUnidad, 5);

        Assert.Single(corregido.Renglones);
        Assert.Equal(5m, corregido.Renglones[0].Cantidad);
        Assert.Equal(5000m, corregido.Total);
    }

    [Fact]
    public async Task LasCantidadesInvalidasSeRechazanSinRedondear()
    {
        if (!HayBase)
        {
            return;
        }

        var pedido = await AbrirAsync();

        var granelFueraDelIncremento = await pedidos.GuardarRenglonAsync(
            pedido.IdPedido, new SolicitudRenglon(idProductoGranel, null, 0.35m), Administracion());
        var presentacionFraccionada = await pedidos.GuardarRenglonAsync(
            pedido.IdPedido, new SolicitudRenglon(idProductoSimple, idUnidad, 2.5m), Administracion());

        Assert.Equal(ErroresPedidos.RenglonInvalido, granelFueraDelIncremento.Codigo);
        Assert.Equal(ErroresPedidos.RenglonInvalido, presentacionFraccionada.Codigo);

        var granelValido = await pedidos.GuardarRenglonAsync(
            pedido.IdPedido, new SolicitudRenglon(idProductoGranel, null, 0.75m), Administracion());

        Assert.True(granelValido.EsExito, granelValido.Mensaje);
        Assert.Equal(9000m, granelValido.Valor!.Total);
    }

    [Fact]
    public async Task UnaModalidadExcluidaDelSurtidoNoSePuedeAgregar()
    {
        if (!HayBase)
        {
            return;
        }

        var pedido = await AbrirAsync();
        await EjecutarAsync($"""
            INSERT INTO exclusion_surtido_sucursal (id_sucursal, id_producto, id_usuario)
            VALUES ({idSucursal}, {idProductoSimple}, {idAdministracion});
            """);

        var excluido = await pedidos.GuardarRenglonAsync(
            pedido.IdPedido, new SolicitudRenglon(idProductoSimple, idUnidad, 1), Administracion());

        Assert.Equal(ErroresPedidos.RenglonInvalido, excluido.Codigo);
    }

    // ------------------------------------------------------------ confirmación

    [Fact]
    public async Task ConfirmarNumeraCongelaLaInstantaneaYNoTocaInventario()
    {
        if (!HayBase)
        {
            return;
        }

        var pedido = await AbrirAsync();
        var conRenglon = await AgregarAsync(pedido.IdPedido, idProductoSimple, idUnidad, 2);

        var confirmado = await pedidos.ConfirmarAsync(
            pedido.IdPedido, conRenglon.Total, Administracion());

        Assert.True(confirmado.EsExito, confirmado.Mensaje);
        Assert.Equal(EstadosPedido.Ingresado, confirmado.Valor!.Estado);
        Assert.StartsWith("PED-", confirmado.Valor.Numero);
        Assert.Equal("Comercio C1", confirmado.Valor.RazonSocialCliente);
        Assert.Contains("Av. Siempreviva", confirmado.Valor.DomicilioEntrega);

        var renglon = Assert.Single(confirmado.Valor.Renglones);
        Assert.Equal($"{prefijo}PS", renglon.CodigoProducto);
        Assert.Equal("Bebida", renglon.NombreProducto);
        Assert.Equal($"{prefijo}UN", renglon.SkuPresentacion);
        Assert.Equal(OrigenPrecio.Global, renglon.OrigenPrecio);

        // Confirmar no mueve inventario: esta historia no reserva ni descuenta.
        Assert.Equal(0, await EscalarAsync<long>($"""
            SELECT count(*)::bigint FROM movimiento_inventario WHERE id_producto = {idProductoSimple};
            """));
    }

    [Fact]
    public async Task LaInstantaneaNoSeAlteraCuandoCambianLosMaestros()
    {
        if (!HayBase)
        {
            return;
        }

        var pedido = await AbrirAsync();
        var conRenglon = await AgregarAsync(pedido.IdPedido, idProductoSimple, idUnidad, 2);
        await pedidos.ConfirmarAsync(pedido.IdPedido, conRenglon.Total, Administracion());

        await EjecutarAsync($"""
            UPDATE producto SET nombre = 'Otro nombre' WHERE id_producto = {idProductoSimple};
            UPDATE cliente SET razon_social = 'Otra razon social' WHERE id_cliente = {idCliente};
            UPDATE domicilio_cliente SET calle = 'Otra calle' WHERE id_domicilio = {idDomicilio};
            UPDATE precio_lista SET importe = 9999.00
            WHERE id_lista = {idLista} AND id_presentacion = {idUnidad};
            """);

        var releido = (await pedidos.ObtenerAsync(pedido.IdPedido))!;

        Assert.Equal("Comercio C1", releido.RazonSocialCliente);
        Assert.Contains("Av. Siempreviva", releido.DomicilioEntrega);
        Assert.Equal("Bebida", releido.Renglones[0].NombreProducto);
        Assert.Equal(1000m, releido.Renglones[0].PrecioUnitario);
        Assert.Equal(2000m, releido.Total);
    }

    [Fact]
    public async Task UnPrecioQueCambiaExigeAceptarElTotalNuevo()
    {
        if (!HayBase)
        {
            return;
        }

        var pedido = await AbrirAsync();
        var conRenglon = await AgregarAsync(pedido.IdPedido, idProductoSimple, idUnidad, 2);
        var totalQueVioElUsuario = conRenglon.Total;

        await RegistrarPrecioAsync(idProductoSimple, idUnidad, 1500m, DateTimeOffset.UtcNow);

        var conTotalViejo = await pedidos.ConfirmarAsync(
            pedido.IdPedido, totalQueVioElUsuario, Administracion());

        Assert.Equal(ErroresPedidos.TotalCambiado, conTotalViejo.Codigo);

        // El borrador ya muestra el total nuevo: recotizar al leerlo es lo que
        // hace que el usuario vea de qué se le está hablando.
        var recotizado = (await pedidos.ObtenerAsync(pedido.IdPedido))!;
        Assert.Equal(3000m, recotizado.Total);

        var aceptado = await pedidos.ConfirmarAsync(pedido.IdPedido, 3000m, Administracion());
        Assert.True(aceptado.EsExito, aceptado.Mensaje);
        Assert.Equal(3000m, aceptado.Valor!.Total);
    }

    [Fact]
    public async Task UnaPresentacionInactivadaImpideConfirmar()
    {
        if (!HayBase)
        {
            return;
        }

        var pedido = await AbrirAsync();
        var conRenglon = await AgregarAsync(pedido.IdPedido, idProductoSimple, idUnidad, 2);

        await EjecutarAsync($"UPDATE presentacion SET activo = FALSE WHERE id_presentacion = {idUnidad};");

        var releido = (await pedidos.ObtenerAsync(pedido.IdPedido))!;
        Assert.NotNull(releido.Renglones[0].Problema);
        Assert.True(releido.TieneProblemas);

        var rechazado = await pedidos.ConfirmarAsync(
            pedido.IdPedido, conRenglon.Total, Administracion());

        Assert.Equal(ErroresPedidos.RenglonInvalido, rechazado.Codigo);
    }

    [Fact]
    public async Task NoSeConfirmaSinRenglonesNiSinDomicilio()
    {
        if (!HayBase)
        {
            return;
        }

        var vacio = await pedidos.AbrirBorradorAsync(
            Solicitud() with { IdDomicilioEntrega = null }, Administracion());
        var sinRenglones = await pedidos.ConfirmarAsync(vacio.Valor!.IdPedido, 0m, Administracion());

        Assert.Equal(ErroresPedidos.SinRenglones, sinRenglones.Codigo);

        await AgregarAsync(vacio.Valor.IdPedido, idProductoSimple, idUnidad, 1);
        var sinDomicilio = await pedidos.ConfirmarAsync(vacio.Valor.IdPedido, 1000m, Administracion());

        Assert.Equal(ErroresPedidos.DomicilioInvalido, sinDomicilio.Codigo);
    }

    [Fact]
    public async Task DosConfirmacionesConcurrentesNumeranUnaSolaVez()
    {
        if (!HayBase)
        {
            return;
        }

        var pedido = await AbrirAsync();
        var conRenglon = await AgregarAsync(pedido.IdPedido, idProductoSimple, idUnidad, 2);
        var renglones = conRenglon.Renglones;

        // Las dos entran al repositorio a la vez. La condición sobre BORRADOR
        // viaja dentro del UPDATE que toma el número, así que solo una numera.
        var resultados = await Task.WhenAll(
            repositorio.ConfirmarAsync(pedido.IdPedido, conRenglon.Total, renglones),
            repositorio.ConfirmarAsync(pedido.IdPedido, conRenglon.Total, renglones));

        Assert.Equal(1, resultados.Count(r => r.Estado == AltaPedido.Confirmada));
        Assert.Equal(1, resultados.Count(r => r.Estado == AltaPedido.EstadoInvalido));
    }

    [Fact]
    public async Task UnPedidoConfirmadoYaNoSeConfirmaDeNuevo()
    {
        if (!HayBase)
        {
            return;
        }

        var pedido = await AbrirAsync();
        var conRenglon = await AgregarAsync(pedido.IdPedido, idProductoSimple, idUnidad, 1);
        await pedidos.ConfirmarAsync(pedido.IdPedido, conRenglon.Total, Administracion());

        var repetida = await pedidos.ConfirmarAsync(
            pedido.IdPedido, conRenglon.Total, Administracion());

        Assert.Equal(ErroresPedidos.TransicionInvalida, repetida.Codigo);
    }

    // ------------------------------------------------------------ cancelación

    [Fact]
    public async Task CancelarUnIngresadoLoDejaCanceladoConMotivo()
    {
        if (!HayBase)
        {
            return;
        }

        var pedido = await AbrirAsync();
        var conRenglon = await AgregarAsync(pedido.IdPedido, idProductoSimple, idUnidad, 1);
        var confirmado = await pedidos.ConfirmarAsync(
            pedido.IdPedido, conRenglon.Total, Administracion());

        Assert.True((await pedidos.CancelarAsync(
            pedido.IdPedido, "El cliente se arrepintió", Administracion())).EsExito);

        var releido = (await pedidos.ObtenerAsync(pedido.IdPedido))!;

        Assert.Equal(EstadosPedido.Cancelado, releido.Estado);
        Assert.Equal("El cliente se arrepintió", releido.MotivoCancelacion);
        // El número se conserva: el pedido existió y su historia también.
        Assert.Equal(confirmado.Valor!.Numero, releido.Numero);
    }

    [Fact]
    public async Task CancelarUnBorradorNoConsumeNumero()
    {
        if (!HayBase)
        {
            return;
        }

        var pedido = await AbrirAsync();

        Assert.True((await pedidos.CancelarAsync(
            pedido.IdPedido, "Cargado por error", Administracion())).EsExito);

        var releido = (await pedidos.ObtenerAsync(pedido.IdPedido))!;

        Assert.Equal(EstadosPedido.Cancelado, releido.Estado);
        Assert.Null(releido.Numero);
    }

    [Fact]
    public async Task UnPedidoCanceladoNoSeCancelaDeNuevo()
    {
        if (!HayBase)
        {
            return;
        }

        var pedido = await AbrirAsync();
        await pedidos.CancelarAsync(pedido.IdPedido, "Primera", Administracion());

        var segunda = await pedidos.CancelarAsync(pedido.IdPedido, "Segunda", Administracion());

        Assert.Equal(ErroresPedidos.TransicionInvalida, segunda.Codigo);
    }

    // ------------------------------------------------------------ alcance

    [Fact]
    public async Task ElVendedorSoloTomaPedidosDeSuCartera()
    {
        if (!HayBase)
        {
            return;
        }

        var propio = await pedidos.AbrirBorradorAsync(Solicitud(), Vendedor());
        var ajeno = await pedidos.AbrirBorradorAsync(
            Solicitud() with { IdCliente = idClienteAjeno, IdDomicilioEntrega = null }, Vendedor());

        Assert.True(propio.EsExito, propio.Mensaje);
        Assert.Equal(ErroresPedidos.FueraDeCartera, ajeno.Codigo);
    }

    [Fact]
    public async Task AdministracionTomaPedidosDeCualquierClienteActivo()
    {
        if (!HayBase)
        {
            return;
        }

        var ajeno = await pedidos.AbrirBorradorAsync(
            Solicitud() with { IdCliente = idClienteAjeno, IdDomicilioEntrega = null },
            Administracion());

        // La cartera limita al vendedor, no a administración.
        Assert.True(ajeno.EsExito, ajeno.Mensaje);
    }

    [Fact]
    public async Task NoSeTomaUnPedidoEnUnaSucursalFueraDelAlcanceOSinHabilitar()
    {
        if (!HayBase)
        {
            return;
        }

        // La sucursal ajena no está habilitada al cliente ni en el alcance del
        // usuario: la primera condición es la que responde.
        var sinHabilitar = await pedidos.AbrirBorradorAsync(
            Solicitud() with { IdSucursal = idSucursalAjena, IdDomicilioEntrega = null },
            Administracion());

        Assert.Equal(ErroresPedidos.SucursalNoHabilitada, sinHabilitar.Codigo);

        // Habilitada para el cliente pero fuera del alcance del usuario.
        await EjecutarAsync($"""
            INSERT INTO cliente_sucursal (id_cliente, id_sucursal, id_usuario)
            VALUES ({idCliente}, {idSucursalAjena}, {idAdministracion});
            """);

        var fueraDeAlcance = await pedidos.AbrirBorradorAsync(
            Solicitud() with { IdSucursal = idSucursalAjena, IdDomicilioEntrega = null },
            Administracion());

        Assert.Equal(ErroresPedidos.FueraDeAlcance, fueraDeAlcance.Codigo);
    }

    [Fact]
    public async Task UnClienteInactivoNoOriginaPedidosNuevos()
    {
        if (!HayBase)
        {
            return;
        }

        Assert.True((await clientes.CambiarEstadoAsync(idCliente, false)).EsExito);

        var inactivo = await pedidos.AbrirBorradorAsync(Solicitud(), Administracion());

        Assert.Equal(ErroresPedidos.ClienteInactivo, inactivo.Codigo);
    }

    [Fact]
    public async Task ElDomicilioTieneQueSerDeEntregaYDelMismoCliente()
    {
        if (!HayBase)
        {
            return;
        }

        var ajeno = (await clientes.GuardarDomicilioAsync(
            idClienteAjeno,
            0,
            new SolicitudDomicilio(
                "Otra calle", null, null, null, "Otra ciudad", null, null, null,
                true, false, true, true))).Valor!;

        var conDomicilioAjeno = await pedidos.AbrirBorradorAsync(
            Solicitud() with { IdDomicilioEntrega = ajeno.IdDomicilio }, Administracion());

        Assert.Equal(ErroresPedidos.DomicilioInvalido, conDomicilioAjeno.Codigo);
    }

    // ------------------------------------------------------------ auxiliares

    private TomadorDePedido Administracion()
    {
        return new TomadorDePedido(idAdministracion, "ADMINISTRACION");
    }

    private TomadorDePedido Vendedor()
    {
        return new TomadorDePedido(idVendedor, "VENDEDOR");
    }

    private SolicitudPedido Solicitud()
    {
        return new SolicitudPedido(
            idCliente, idSucursal, CanalPedido.WebCore, idDomicilio, null, null);
    }

    private async Task<Pedido> AbrirAsync()
    {
        var abierto = await pedidos.AbrirBorradorAsync(Solicitud(), Administracion());
        Assert.True(abierto.EsExito, abierto.Mensaje);
        return abierto.Valor!;
    }

    private async Task<Pedido> AgregarAsync(
        int idPedido,
        int idProducto,
        int? idPresentacion,
        decimal cantidad)
    {
        var resultado = await pedidos.GuardarRenglonAsync(
            idPedido, new SolicitudRenglon(idProducto, idPresentacion, cantidad), Administracion());

        Assert.True(resultado.EsExito, resultado.Mensaje);
        return resultado.Valor!;
    }

    private SolicitudCliente SolicitudCliente(string sufijo)
    {
        return new SolicitudCliente(
            $"{prefijo}{sufijo}", $"Comercio {sufijo}", null, null, null, idLista, idSucursal);
    }

    private async Task RegistrarPrecioAsync(
        int idProducto,
        int? idPresentacion,
        decimal importe,
        DateTimeOffset? desde = null)
    {
        var resultado = await precios.RegistrarAsync(
            new SolicitudPrecio(
                idLista,
                idProducto,
                idPresentacion,
                importe,
                desde ?? DateTimeOffset.UtcNow.AddDays(-30),
                null),
            idAdministracion);

        Assert.True(resultado.EsExito, resultado.Mensaje);
    }

    private async Task<int> CrearPresentacionAsync(
        int idProducto,
        string sufijo,
        string nombre,
        decimal factor,
        string unidad,
        bool esBase = false)
    {
        var texto = factor.ToString(CultureInfo.InvariantCulture);
        return await EscalarAsync<int>($"""
            INSERT INTO presentacion (
                id_producto, sku, nombre, cantidad_contenida, id_unidad_contenida,
                factor_base, habilitada_venta, es_base)
            SELECT {idProducto}, '{prefijo}{sufijo}', '{nombre}', {texto}, u.id_unidad, {texto}, TRUE,
                   {(esBase ? "TRUE" : "FALSE")}
            FROM unidad_medida u WHERE u.codigo = '{unidad}'
            RETURNING id_presentacion;
            """);
    }

    private async Task<int> CrearUsuarioAsync(string sufijo, string codigoRol)
    {
        return await EscalarAsync<int>($"""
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
