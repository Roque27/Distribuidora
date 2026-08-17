using System.Globalization;
using System.Text.Json;
using Distribuidora.Backend.Catalogo;
using Distribuidora.Backend.Inventario;
using Distribuidora.Backend.Logistica;
using Distribuidora.Backend.Pedidos;
using Distribuidora.Backend.Trabajos;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Xunit;

namespace Distribuidora.Backend.Tests;

/// <summary>
/// Aprobación de pedidos con reserva, contra PostgreSQL real.
///
/// Lo que importa vive en el motor: la atomicidad de reservar todos los renglones
/// o ninguno, la condición de estado dentro de la sentencia y, sobre todo, el
/// bloqueo de existencias que impide que dos pedidos vendan la misma mercadería.
/// Nada de eso se puede probar con un doble.
/// </summary>
public sealed class AprobacionIntegracionTests : IAsyncLifetime
{
    private const string VariableConexion = "DISTRIBUIDORA_TEST_CONNECTION";

    private readonly string prefijo = $"AP{Guid.NewGuid():N}"[..10].ToUpperInvariant();
    private NpgsqlDataSource? dataSource;

    private LogisticaService logistica = null!;
    private NpgsqlReservaRepository repositorio = null!;
    private InventarioService inventario = null!;
    private NpgsqlPropuestaRepository propuestas = null!;

    private int idUsuario;
    private int idUsuarioAjeno;
    private int idSucursal;
    private int idSucursalAjena;
    private int idDeposito;
    private int idDepositoSecundario;
    private int idDepositoAjeno;
    private int idProducto;
    private int idOtroProducto;
    private int idCliente;
    private int idLista;
    private int idDomicilio;

    private bool HayBase => dataSource is not null;

    public async Task InitializeAsync()
    {
        var cadena = Environment.GetEnvironmentVariable(VariableConexion);
        if (string.IsNullOrWhiteSpace(cadena))
        {
            return;
        }

        dataSource = NpgsqlDataSource.Create(cadena);

        var inventarioRepositorio = new NpgsqlInventarioRepository(dataSource);
        var administracionRepositorio = new NpgsqlAdministracionRepository(dataSource);

        repositorio = new NpgsqlReservaRepository(dataSource, inventarioRepositorio);
        inventario = new InventarioService(
            inventarioRepositorio,
            administracionRepositorio,
            new NpgsqlProductoRepository(dataSource),
            new NpgsqlPresentacionRepository(dataSource),
            new NpgsqlUnidadRepository(dataSource));

        propuestas = new NpgsqlPropuestaRepository(dataSource);

        logistica = new LogisticaService(
            repositorio,
            new NpgsqlPedidoRepository(dataSource),
            administracionRepositorio,
            inventario,
            propuestas);

        idUsuario = await CrearUsuarioAsync("U1");
        idUsuarioAjeno = await CrearUsuarioAsync("U2");

        idSucursal = await EscalarAsync<int>(
            $"INSERT INTO sucursal (codigo, nombre) VALUES ('{prefijo}S1', 'Sucursal') RETURNING id_sucursal;");
        idSucursalAjena = await EscalarAsync<int>(
            $"INSERT INTO sucursal (codigo, nombre) VALUES ('{prefijo}S2', 'Ajena') RETURNING id_sucursal;");

        idDeposito = await CrearDepositoAsync("D1", idSucursal);
        idDepositoSecundario = await CrearDepositoAsync("D2", idSucursal);
        idDepositoAjeno = await CrearDepositoAsync("D3", idSucursalAjena);

        await EjecutarAsync($"""
            INSERT INTO usuario_sucursal (id_usuario, id_sucursal, es_predeterminada) VALUES
                ({idUsuario}, {idSucursal}, TRUE),
                ({idUsuarioAjeno}, {idSucursalAjena}, TRUE);
            """);

        var idCategoria = await EscalarAsync<int>(
            $"INSERT INTO categoria (codigo, nombre) VALUES ('{prefijo}C', 'Categoria') RETURNING id_categoria;");

        idProducto = await CrearProductoAsync("P1", idCategoria);
        idOtroProducto = await CrearProductoAsync("P2", idCategoria);

        idLista = await EscalarAsync<int>(
            $"INSERT INTO lista_precios (codigo, nombre, activo) VALUES ('{prefijo}L', 'Lista', TRUE) RETURNING id_lista;");

        idCliente = await EscalarAsync<int>($"""
            INSERT INTO cliente (codigo, razon_social, id_lista)
            VALUES ('{prefijo}CL', 'Comercio', {idLista})
            RETURNING id_cliente;
            """);

        idDomicilio = await EscalarAsync<int>($"""
            INSERT INTO domicilio_cliente (id_cliente, calle, numero, localidad, es_entrega)
            VALUES ({idCliente}, 'Calle', '1', 'Localidad', TRUE)
            RETURNING id_domicilio;
            """);
    }

    public async Task DisposeAsync()
    {
        if (dataSource is null)
        {
            return;
        }

        await EjecutarAsync($"""
            DELETE FROM propuesta_renglon WHERE id_propuesta IN (
                SELECT id_propuesta FROM propuesta WHERE id_pedido IN (
                    SELECT id_pedido FROM pedido WHERE numero LIKE '{prefijo}%'));
            DELETE FROM propuesta WHERE id_pedido IN (
                SELECT id_pedido FROM pedido WHERE numero LIKE '{prefijo}%');
            DELETE FROM preparacion_renglon WHERE id_pedido IN (
                SELECT id_pedido FROM pedido WHERE numero LIKE '{prefijo}%');
            DELETE FROM reserva WHERE id_pedido IN (
                SELECT id_pedido FROM pedido WHERE numero LIKE '{prefijo}%');
            DELETE FROM pedido_renglon WHERE id_pedido IN (
                SELECT id_pedido FROM pedido WHERE numero LIKE '{prefijo}%');
            DELETE FROM pedido WHERE numero LIKE '{prefijo}%';
            DELETE FROM domicilio_cliente WHERE id_cliente IN (
                SELECT id_cliente FROM cliente WHERE codigo LIKE '{prefijo}%');
            DELETE FROM cliente WHERE codigo LIKE '{prefijo}%';
            DELETE FROM lista_precios WHERE codigo LIKE '{prefijo}%';
            DELETE FROM movimiento_inventario WHERE id_producto IN (
                SELECT id_producto FROM producto WHERE codigo LIKE '{prefijo}%');
            DELETE FROM existencia_empaque WHERE id_producto IN (
                SELECT id_producto FROM producto WHERE codigo LIKE '{prefijo}%');
            DELETE FROM contenedor_granel WHERE id_producto IN (
                SELECT id_producto FROM producto WHERE codigo LIKE '{prefijo}%');
            DELETE FROM existencia WHERE id_producto IN (
                SELECT id_producto FROM producto WHERE codigo LIKE '{prefijo}%');
            DELETE FROM composicion_presentacion WHERE id_presentacion_padre IN (
                SELECT id_presentacion FROM presentacion WHERE sku LIKE '{prefijo}%');
            DELETE FROM existencia_empaque WHERE id_producto IN (
                SELECT id_producto FROM producto WHERE codigo LIKE '{prefijo}%');
            DELETE FROM presentacion WHERE sku LIKE '{prefijo}%';
            DELETE FROM producto WHERE codigo LIKE '{prefijo}%';
            DELETE FROM categoria WHERE codigo LIKE '{prefijo}%';
            DELETE FROM idempotencia WHERE id_usuario IN (
                SELECT id_usuario FROM usuarios WHERE nombre_usuario LIKE '{prefijo}%');
            DELETE FROM usuario_sucursal WHERE id_usuario IN (
                SELECT id_usuario FROM usuarios WHERE nombre_usuario LIKE '{prefijo}%');
            DELETE FROM deposito WHERE codigo LIKE '{prefijo}%';
            DELETE FROM sucursal WHERE codigo LIKE '{prefijo}%';
            DELETE FROM usuarios WHERE nombre_usuario LIKE '{prefijo}%';
            DELETE FROM roles WHERE codigo LIKE '{prefijo}%';
            """);

        await dataSource.DisposeAsync();
    }

    // ------------------------------------------------------------- aprobar

    [Fact]
    public async Task AprobarReservaTodosLosRenglonesYDejaElPedidoAprobado()
    {
        if (!HayBase)
        {
            return;
        }

        await ExistenciaAsync(idProducto, 100m);
        var idPedido = await CrearPedidoAsync((idProducto, 4m, 1m));

        var (resultado, _) = await logistica.AprobarAsync(
            idPedido, new SolicitudAprobacion(idDeposito), idUsuario);

        Assert.True(resultado.EsExito, resultado.Mensaje);
        Assert.Equal(EstadosLogisticos.Aprobado, await EstadoAsync(idPedido));

        var reserva = Assert.Single(resultado.Valor!.Reservas);
        Assert.Equal(4m, reserva.CantidadBase);
        Assert.Equal(EstadosReserva.Activa, reserva.Estado);
        Assert.Null(reserva.VenceEn);

        // Reservar no mueve mercadería: la existencia física queda igual.
        Assert.Equal(100m, await LeerExistenciaAsync(idProducto));
    }

    /// <summary>
    /// La cantidad reservada sale del factor congelado en la instantánea de
    /// US016. Un pack de seis reserva seis unidades base, no una.
    /// </summary>
    [Fact]
    public async Task LaReservaSeExpresaEnUnidadBaseUsandoElFactorDeLaInstantanea()
    {
        if (!HayBase)
        {
            return;
        }

        await ExistenciaAsync(idProducto, 100m);
        var idPedido = await CrearPedidoAsync((idProducto, 3m, 6m));

        var (resultado, _) = await logistica.AprobarAsync(
            idPedido, new SolicitudAprobacion(idDeposito), idUsuario);

        Assert.True(resultado.EsExito, resultado.Mensaje);
        Assert.Equal(18m, Assert.Single(resultado.Valor!.Reservas).CantidadBase);
    }

    /// <summary>
    /// Dos renglones del mismo producto en modalidades distintas compiten por la
    /// misma existencia. Comprobarlos por separado aprobaría un pedido que en
    /// total no entra.
    /// </summary>
    [Fact]
    public async Task DosRenglonesDelMismoProductoSeSumanContraLaMismaExistencia()
    {
        if (!HayBase)
        {
            return;
        }

        await ExistenciaAsync(idProducto, 10m);

        // Seis sueltas más un pack de seis son doce, y hay diez. Van como dos
        // modalidades distintas porque el índice de US016 no admite el mismo
        // producto dos veces en la misma: si fueran la misma, sería un renglón.
        var idPedido = await CrearPedidoAsync(
            (idProducto, 6m, 1m, null),
            (idProducto, 1m, 6m, await CrearPresentacionAsync(idProducto, "PACK", 6m)));

        var (resultado, faltantes) = await logistica.AprobarAsync(
            idPedido, new SolicitudAprobacion(idDeposito), idUsuario);

        Assert.False(resultado.EsExito);
        Assert.Equal(ErroresLogistica.StockInsuficiente, resultado.Codigo);

        var faltante = Assert.Single(faltantes);
        Assert.Equal(12m, faltante.Requerido);
        Assert.Equal(10m, faltante.Disponible);
    }

    [Fact]
    public async Task SiFaltaUnSoloProductoNoSeReservaNinguno()
    {
        if (!HayBase)
        {
            return;
        }

        await ExistenciaAsync(idProducto, 100m);
        await ExistenciaAsync(idOtroProducto, 1m);

        var idPedido = await CrearPedidoAsync((idProducto, 5m, 1m), (idOtroProducto, 5m, 1m));

        var (resultado, faltantes) = await logistica.AprobarAsync(
            idPedido, new SolicitudAprobacion(idDeposito), idUsuario);

        Assert.False(resultado.EsExito);
        Assert.Equal(idOtroProducto, Assert.Single(faltantes).IdProducto);

        // Ni siquiera el producto que sí alcanzaba quedó comprometido, y el
        // pedido sigue ingresado.
        Assert.Empty(await repositorio.ListarAsync(idPedido));
        Assert.Equal(EstadosPedido.Ingresado, await EstadoAsync(idPedido));
    }

    [Fact]
    public async Task LaReservaDescuentaLoDisponibleParaElPedidoSiguiente()
    {
        if (!HayBase)
        {
            return;
        }

        await ExistenciaAsync(idProducto, 10m);

        var primero = await CrearPedidoAsync((idProducto, 8m, 1m));
        var segundo = await CrearPedidoAsync((idProducto, 5m, 1m));

        Assert.True((await logistica.AprobarAsync(
            primero, new SolicitudAprobacion(idDeposito), idUsuario)).Resultado.EsExito);

        var (resultado, faltantes) = await logistica.AprobarAsync(
            segundo, new SolicitudAprobacion(idDeposito), idUsuario);

        Assert.False(resultado.EsExito);
        Assert.Equal(2m, Assert.Single(faltantes).Disponible);
    }

    // ------------------------------------------------------------ propuesta

    [Fact]
    public async Task LaPropuestaOfreceLoMaximoDisponibleYReservaTemporalmente()
    {
        if (!HayBase)
        {
            return;
        }

        await ExistenciaAsync(idProducto, 6m);
        var idPedido = await CrearPedidoAsync((idProducto, 10m, 1m));

        var resultado = await logistica.ProponerAsync(
            idPedido, new SolicitudAprobacion(idDeposito), idUsuario);

        Assert.True(resultado.EsExito, resultado.Mensaje);
        Assert.Equal(EstadosLogisticos.AjustePendiente, await EstadoAsync(idPedido));

        var propuesta = resultado.Valor!;
        Assert.Equal(1, propuesta.Version);
        var renglon = Assert.Single(propuesta.Renglones);
        Assert.Equal(10m, renglon.CantidadSolicitada);
        Assert.Equal(6m, renglon.CantidadPropuesta);

        // La reserva es temporal: tiene vencimiento.
        var reserva = Assert.Single(await repositorio.ListarAsync(idPedido));
        Assert.Equal(6m, reserva.CantidadBase);
        Assert.NotNull(reserva.VenceEn);

        // Y ya compromete: otro pedido no puede llevarse lo ofrecido.
        var otro = await CrearPedidoAsync((idProducto, 6m, 1m));
        Assert.False((await logistica.AprobarAsync(
            otro, new SolicitudAprobacion(idDeposito), idUsuario)).Resultado.EsExito);
    }

    /// <summary>
    /// El pedido no se toca hasta que alguien acepta: si se editara al proponer,
    /// se perdería qué se había pedido, que es lo que la historia manda conservar.
    /// </summary>
    [Fact]
    public async Task ProponerNoModificaElPedido()
    {
        if (!HayBase)
        {
            return;
        }

        await ExistenciaAsync(idProducto, 6m);
        var idPedido = await CrearPedidoAsync((idProducto, 10m, 1m));

        Assert.True((await logistica.ProponerAsync(
            idPedido, new SolicitudAprobacion(idDeposito), idUsuario)).EsExito);

        Assert.Equal(10m, await EscalarAsync<decimal>(
            $"SELECT cantidad FROM pedido_renglon WHERE id_pedido = {idPedido};"));
    }

    [Fact]
    public async Task AceptarLlevaElPedidoALaCantidadPropuestaYLoAprueba()
    {
        if (!HayBase)
        {
            return;
        }

        await ExistenciaAsync(idProducto, 6m);
        var idPedido = await CrearPedidoAsync((idProducto, 10m, 1m));

        Assert.True((await logistica.ProponerAsync(
            idPedido, new SolicitudAprobacion(idDeposito), idUsuario)).EsExito);

        var aceptacion = await logistica.AceptarPropuestaAsync(idPedido, idUsuario);

        Assert.True(aceptacion.EsExito, aceptacion.Mensaje);
        Assert.Equal(EstadosLogisticos.Aprobado, await EstadoAsync(idPedido));
        Assert.Equal(6m, await EscalarAsync<decimal>(
            $"SELECT cantidad FROM pedido_renglon WHERE id_pedido = {idPedido};"));

        // El precio unitario no cambió: reducir por falta de stock no es
        // renegociar el precio. El total se recalcula sobre el mismo precio.
        Assert.Equal(10m, await EscalarAsync<decimal>(
            $"SELECT precio_unitario FROM pedido_renglon WHERE id_pedido = {idPedido};"));
        Assert.Equal(60m, await EscalarAsync<decimal>(
            $"SELECT total FROM pedido WHERE id_pedido = {idPedido};"));

        // La reserva temporal se volvió definitiva: dejó de vencer.
        var reserva = Assert.Single(await repositorio.ListarAsync(idPedido));
        Assert.Equal(EstadosReserva.Activa, reserva.Estado);
        Assert.Null(reserva.VenceEn);
    }

    /// <summary>
    /// La bandeja de una etapa del ciclo junta varios estados: preparación quiere
    /// el aprobado que nadie tocó y el que ya está en curso. Sin filtro plural
    /// habría que pedirlos por separado y la paginación quedaría partida en dos
    /// listas que no se pueden recorrer juntas.
    /// </summary>
    [Fact]
    public async Task LaBandejaFiltraPorVariosEstadosALaVez()
    {
        if (!HayBase)
        {
            return;
        }

        await ExistenciaAsync(idProducto, 100m);

        var ingresado = await CrearPedidoAsync((idProducto, 1m, 1m));
        var aprobado = await CrearPedidoAsync((idProducto, 1m, 1m));
        var enPreparacion = await CrearPedidoAsync((idProducto, 1m, 1m));

        foreach (var idPedido in new[] { aprobado, enPreparacion })
        {
            Assert.True((await logistica.AprobarAsync(
                idPedido, new SolicitudAprobacion(idDeposito), idUsuario)).Resultado.EsExito);
        }

        Assert.True((await logistica.IniciarPreparacionAsync(enPreparacion, idUsuario)).EsExito);

        var bandeja = new NpgsqlPedidoRepository(dataSource!);
        var etapa = await bandeja.BuscarAsync(new FiltroPedidos(
            null,
            null,
            null,
            idSucursal,
            null,
            new[] { EstadosLogisticos.Aprobado, EstadosLogisticos.EnPreparacion },
            null,
            null,
            1,
            100));

        var encontrados = etapa.Elementos.Select(pedido => pedido.IdPedido).ToArray();
        Assert.Contains(aprobado, encontrados);
        Assert.Contains(enPreparacion, encontrados);
        Assert.DoesNotContain(ingresado, encontrados);

        // Vacío no es "ningún estado": es un formulario que no eligió nada.
        var sinFiltro = await bandeja.BuscarAsync(new FiltroPedidos(
            null, null, null, idSucursal, null, Array.Empty<string>(), null, null, 1, 100));

        Assert.Contains(ingresado, sinFiltro.Elementos.Select(pedido => pedido.IdPedido));
    }

    /// <summary>
    /// La garantía sobre la que se apoya la pantalla de Web B2B: el creador de un
    /// pedido del portal es la cuenta del comercio, y responder la propuesta es
    /// suyo. Un usuario de otra sucursal no responde por él ni para aceptar ni
    /// para rechazar.
    /// </summary>
    [Fact]
    public async Task UnUsuarioAjenoNoRespondeLaPropuestaDeOtro()
    {
        if (!HayBase)
        {
            return;
        }

        await ExistenciaAsync(idProducto, 6m);
        var idPedido = await CrearPedidoAsync((idProducto, 10m, 1m));

        Assert.True((await logistica.ProponerAsync(
            idPedido, new SolicitudAprobacion(idDeposito), idUsuario)).EsExito);

        var aceptacion = await logistica.AceptarPropuestaAsync(idPedido, idUsuarioAjeno);
        Assert.False(aceptacion.EsExito);
        Assert.Equal(ErroresLogistica.FueraDeAlcance, aceptacion.Codigo);

        var rechazo = await logistica.RechazarPropuestaAsync(
            idPedido, "No me sirve", idUsuarioAjeno);
        Assert.False(rechazo.EsExito);
        Assert.Equal(ErroresLogistica.FueraDeAlcance, rechazo.Codigo);

        // Y la propuesta sigue en pie para quien sí puede responderla.
        Assert.Equal(EstadosLogisticos.AjustePendiente, await EstadoAsync(idPedido));
        Assert.NotNull(await logistica.ObtenerPropuestaAsync(idPedido));
    }

    [Fact]
    public async Task RechazarCancelaPorAjusteYLiberaLoOfrecido()
    {
        if (!HayBase)
        {
            return;
        }

        await ExistenciaAsync(idProducto, 6m);
        var idPedido = await CrearPedidoAsync((idProducto, 10m, 1m));

        Assert.True((await logistica.ProponerAsync(
            idPedido, new SolicitudAprobacion(idDeposito), idUsuario)).EsExito);

        var rechazo = await logistica.RechazarPropuestaAsync(idPedido, "No me sirve", idUsuario);

        Assert.True(rechazo.EsExito, rechazo.Mensaje);
        Assert.Equal(EstadosLogisticos.CanceladoPorAjuste, await EstadoAsync(idPedido));
        Assert.Equal(EstadosReserva.Liberada, Assert.Single(
            await repositorio.ListarAsync(idPedido)).Estado);

        // Y lo liberado vuelve a estar disponible.
        var otro = await CrearPedidoAsync((idProducto, 6m, 1m));
        Assert.True((await logistica.AprobarAsync(
            otro, new SolicitudAprobacion(idDeposito), idUsuario)).Resultado.EsExito);
    }

    /// <summary>
    /// D010 es explícito: el barrido horario es el mecanismo, no la única
    /// defensa. Una propuesta vencida no se acepta aunque el job no haya pasado.
    /// </summary>
    [Fact]
    public async Task UnaPropuestaVencidaNoSeAceptaAunqueElJobNoHayaPasado()
    {
        if (!HayBase)
        {
            return;
        }

        await ExistenciaAsync(idProducto, 6m);
        var idPedido = await CrearPedidoAsync((idProducto, 10m, 1m));

        Assert.True((await logistica.ProponerAsync(
            idPedido, new SolicitudAprobacion(idDeposito), idUsuario)).EsExito);

        // Se la vence a mano, sin correr el barrido.
        await EjecutarAsync($"""
            UPDATE propuesta SET vence_en = NOW() - INTERVAL '1 minute'
            WHERE id_pedido = {idPedido};
            """);

        var aceptacion = await logistica.AceptarPropuestaAsync(idPedido, idUsuario);

        Assert.False(aceptacion.EsExito);
        Assert.Equal(ErroresLogistica.TransicionInvalida, aceptacion.Codigo);
        Assert.Equal(EstadosLogisticos.AjustePendiente, await EstadoAsync(idPedido));
    }

    [Fact]
    public async Task ElBarridoVenceLasPropuestasYLiberaSusReservas()
    {
        if (!HayBase)
        {
            return;
        }

        await ExistenciaAsync(idProducto, 6m);
        var idPedido = await CrearPedidoAsync((idProducto, 10m, 1m));

        Assert.True((await logistica.ProponerAsync(
            idPedido, new SolicitudAprobacion(idDeposito), idUsuario)).EsExito);

        await EjecutarAsync($"""
            UPDATE propuesta SET vence_en = NOW() - INTERVAL '1 minute'
            WHERE id_pedido = {idPedido};
            """);

        Assert.True(await propuestas.VencerAsync() >= 1);

        Assert.Equal(EstadosLogisticos.PropuestaVencida, await EstadoAsync(idPedido));
        Assert.Equal(EstadosReserva.Liberada, Assert.Single(
            await repositorio.ListarAsync(idPedido)).Estado);

        // Es idempotente: correrlo otra vez no vuelve a tocar nada.
        Assert.Equal(0, await propuestas.VencerAsync());
    }

    /// <summary>
    /// El trabajo programado de D010 sobre el barrido real. La expresión horaria
    /// y el registro en Hangfire se prueban aparte; lo que importa acá es que el
    /// disparador llegue al repositorio y produzca el mismo efecto.
    /// </summary>
    [Fact]
    public async Task ElTrabajoProgramadoCorreElBarrido()
    {
        if (!HayBase)
        {
            return;
        }

        await ExistenciaAsync(idProducto, 6m);
        var idPedido = await CrearPedidoAsync((idProducto, 10m, 1m));

        Assert.True((await logistica.ProponerAsync(
            idPedido, new SolicitudAprobacion(idDeposito), idUsuario)).EsExito);

        await EjecutarAsync($"""
            UPDATE propuesta SET vence_en = NOW() - INTERVAL '1 minute'
            WHERE id_pedido = {idPedido};
            """);

        var trabajo = new VencimientoPropuestasJob(
            propuestas, NullLogger<VencimientoPropuestasJob>.Instance);

        await trabajo.EjecutarAsync();

        Assert.Equal(EstadosLogisticos.PropuestaVencida, await EstadoAsync(idPedido));
        Assert.Equal(EstadosReserva.Liberada, Assert.Single(
            await repositorio.ListarAsync(idPedido)).Estado);

        // Dos ejecuciones superpuestas no vuelven a cerrar lo mismo.
        await trabajo.EjecutarAsync();
        Assert.Equal(EstadosLogisticos.PropuestaVencida, await EstadoAsync(idPedido));
    }

    [Fact]
    public async Task SobreUnaPropuestaVencidaSePuedeEmitirOtraVersion()
    {
        if (!HayBase)
        {
            return;
        }

        await ExistenciaAsync(idProducto, 6m);
        var idPedido = await CrearPedidoAsync((idProducto, 10m, 1m));

        Assert.True((await logistica.ProponerAsync(
            idPedido, new SolicitudAprobacion(idDeposito), idUsuario)).EsExito);
        await EjecutarAsync($"""
            UPDATE propuesta SET vence_en = NOW() - INTERVAL '1 minute'
            WHERE id_pedido = {idPedido};
            """);
        await propuestas.VencerAsync();

        var segunda = await logistica.ProponerAsync(
            idPedido, new SolicitudAprobacion(idDeposito), idUsuario);

        Assert.True(segunda.EsExito, segunda.Mensaje);
        Assert.Equal(2, segunda.Valor!.Version);

        // Se conserva el historial completo: la vencida sigue ahí.
        Assert.Equal(2, await EscalarAsync<long>(
            $"SELECT count(*) FROM propuesta WHERE id_pedido = {idPedido};"));
    }

    [Fact]
    public async Task SinNadaQueOfrecerNoHayPropuesta()
    {
        if (!HayBase)
        {
            return;
        }

        await ExistenciaAsync(idProducto, 0m);
        var idPedido = await CrearPedidoAsync((idProducto, 10m, 1m));

        var resultado = await logistica.ProponerAsync(
            idPedido, new SolicitudAprobacion(idDeposito), idUsuario);

        Assert.False(resultado.EsExito);
        Assert.Equal(ErroresLogistica.StockInsuficiente, resultado.Codigo);
        Assert.Equal(EstadosPedido.Ingresado, await EstadoAsync(idPedido));
    }

    /// <summary>
    /// Un renglón que no se puede cumplir se elimina de la propuesta, y al
    /// aceptar desaparece del pedido. La historia lo pide así en lugar de
    /// ofrecerlo en cero.
    /// </summary>
    [Fact]
    public async Task ElRenglonSinCantidadValidaSeCaeDeLaPropuesta()
    {
        if (!HayBase)
        {
            return;
        }

        await ExistenciaAsync(idProducto, 5m);
        await ExistenciaAsync(idOtroProducto, 0m);

        var idPedido = await CrearPedidoAsync(
            (idProducto, 10m, 1m), (idOtroProducto, 3m, 1m));

        var resultado = await logistica.ProponerAsync(
            idPedido, new SolicitudAprobacion(idDeposito), idUsuario);

        Assert.True(resultado.EsExito, resultado.Mensaje);
        Assert.Single(resultado.Valor!.Renglones);

        Assert.True((await logistica.AceptarPropuestaAsync(idPedido, idUsuario)).EsExito);
        Assert.Equal(1, await EscalarAsync<long>(
            $"SELECT count(*) FROM pedido_renglon WHERE id_pedido = {idPedido};"));
    }

    [Fact]
    public async Task AdministracionPuedeReducirTodaviaMasLoPropuesto()
    {
        if (!HayBase)
        {
            return;
        }

        await ExistenciaAsync(idProducto, 6m);
        var idPedido = await CrearPedidoAsync((idProducto, 10m, 1m));
        var idRenglon = await EscalarAsync<int>(
            $"SELECT id_renglon FROM pedido_renglon WHERE id_pedido = {idPedido};");

        var resultado = await logistica.ProponerAsync(
            idPedido,
            new SolicitudAprobacion(idDeposito),
            idUsuario,
            new Dictionary<int, decimal> { [idRenglon] = 4m });

        Assert.True(resultado.EsExito, resultado.Mensaje);
        Assert.Equal(4m, Assert.Single(resultado.Valor!.Renglones).CantidadPropuesta);
    }

    // -------------------------------------------------------- idempotencia

    /// <summary>
    /// El DoD pide que aprobar sea idempotente. La clave la maneja el controlador
    /// con el mecanismo de D005, así que la prueba arma el mismo envoltorio con el
    /// repositorio real: si solo se comprobara el servicio, no se estaría probando
    /// el camino que existe.
    ///
    /// Lo que importa no es que la segunda llamada devuelva algo, sino que **la
    /// aprobación no se ejecute dos veces**: un reintento por conexión inestable
    /// no puede reservar de nuevo.
    /// </summary>
    [Fact]
    public async Task ReintentarLaAprobacionConLaMismaClaveNoReservaDosVeces()
    {
        if (!HayBase)
        {
            return;
        }

        await ExistenciaAsync(idProducto, 100m);
        var idPedido = await CrearPedidoAsync((idProducto, 4m, 1m));

        var idempotencia = new IdempotenciaService(new NpgsqlIdempotenciaRepository(dataSource!));
        var solicitud = new SolicitudAprobacion(idDeposito);
        var clave = $"{prefijo}-apr";
        var ejecuciones = 0;

        async Task<(int Estado, string Respuesta)> Aprobar()
        {
            ejecuciones++;
            var (resultado, _) = await logistica.AprobarAsync(idPedido, solicitud, idUsuario);
            return resultado.EsExito
                ? (200, JsonSerializer.Serialize(resultado.Valor, IdempotenciaService.OpcionesRespuesta))
                : (409, JsonSerializer.Serialize(
                    new { error = resultado.Codigo }, IdempotenciaService.OpcionesRespuesta));
        }

        var primera = await idempotencia.EjecutarAsync(
            clave, idUsuario, $"logistica.aprobar:{idPedido}", solicitud, Aprobar);
        var segunda = await idempotencia.EjecutarAsync(
            clave, idUsuario, $"logistica.aprobar:{idPedido}", solicitud, Aprobar);

        // La acción corrió una sola vez: la segunda llamada devolvió lo guardado.
        Assert.Equal(1, ejecuciones);
        Assert.Equal(EstadoIdempotencia.Ejecutada, primera.Estado);
        Assert.Equal(EstadoIdempotencia.Repetida, segunda.Estado);
        Assert.Equal(200, primera.EstadoHttp);
        Assert.Equal(200, segunda.EstadoHttp);
        Assert.Equal(primera.Respuesta, segunda.Respuesta);

        // Y sobre todo: una sola reserva. Sin la clave, la segunda aprobación
        // habría rebotado por estado, pero el pedido igual podría haber quedado
        // con el compromiso duplicado si la reserva se insertara antes.
        Assert.Single(await repositorio.ListarAsync(idPedido));
        Assert.Equal(EstadosLogisticos.Aprobado, await EstadoAsync(idPedido));
    }

    /// <summary>
    /// La misma clave con otro cuerpo es un conflicto y no un reintento: si
    /// devolviera lo guardado, aprobar contra otro depósito respondería que salió
    /// bien sin haber reservado nada ahí.
    /// </summary>
    [Fact]
    public async Task LaMismaClaveConOtroDepositoEsUnConflicto()
    {
        if (!HayBase)
        {
            return;
        }

        await ExistenciaAsync(idProducto, 100m);
        var idPedido = await CrearPedidoAsync((idProducto, 4m, 1m));

        var idempotencia = new IdempotenciaService(new NpgsqlIdempotenciaRepository(dataSource!));
        var clave = $"{prefijo}-conf";

        Task<(int, string)> Aprobar(SolicitudAprobacion solicitud)
        {
            return Task.FromResult((200, JsonSerializer.Serialize(solicitud)));
        }

        var primera = await idempotencia.EjecutarAsync(
            clave, idUsuario, $"logistica.aprobar:{idPedido}",
            new SolicitudAprobacion(idDeposito),
            () => Aprobar(new SolicitudAprobacion(idDeposito)));

        var segunda = await idempotencia.EjecutarAsync(
            clave, idUsuario, $"logistica.aprobar:{idPedido}",
            new SolicitudAprobacion(idDepositoSecundario),
            () => Aprobar(new SolicitudAprobacion(idDepositoSecundario)));

        Assert.Equal(EstadoIdempotencia.Ejecutada, primera.Estado);
        Assert.Equal(EstadoIdempotencia.Conflicto, segunda.Estado);
    }

    // --------------------------------------------------------- concurrencia

    /// <summary>
    /// La razón de ser del bloqueo. Dos aprobaciones simultáneas sobre el último
    /// stock: una reserva y la otra recibe un conflicto, y las reservas
    /// confirmadas nunca superan la existencia física.
    ///
    /// Sin el <c>FOR UPDATE</c> sobre <c>existencia</c>, cada transacción vería la
    /// disponibilidad anterior a la otra y las dos pasarían.
    /// </summary>
    [Fact]
    public async Task DosAprobacionesSimultaneasSobreElUltimoStockNoSobrevenden()
    {
        if (!HayBase)
        {
            return;
        }

        await ExistenciaAsync(idProducto, 10m);

        var primero = await CrearPedidoAsync((idProducto, 8m, 1m));
        var segundo = await CrearPedidoAsync((idProducto, 8m, 1m));

        var resultados = await Task.WhenAll(
            logistica.AprobarAsync(primero, new SolicitudAprobacion(idDeposito), idUsuario),
            logistica.AprobarAsync(segundo, new SolicitudAprobacion(idDeposito), idUsuario));

        Assert.Equal(1, resultados.Count(r => r.Resultado.EsExito));
        Assert.Equal(1, resultados.Count(r => !r.Resultado.EsExito));

        var comprometido = await EscalarAsync<decimal>($"""
            SELECT COALESCE(SUM(cantidad_base), 0) FROM reserva
            WHERE id_producto = {idProducto} AND estado = 'ACTIVA';
            """);

        Assert.Equal(8m, comprometido);
        Assert.True(comprometido <= 10m);
    }

    [Fact]
    public async Task DosAprobacionesSimultaneasDelMismoPedidoAplicanUnaSola()
    {
        if (!HayBase)
        {
            return;
        }

        await ExistenciaAsync(idProducto, 100m);
        var idPedido = await CrearPedidoAsync((idProducto, 4m, 1m));

        var resultados = await Task.WhenAll(
            logistica.AprobarAsync(idPedido, new SolicitudAprobacion(idDeposito), idUsuario),
            logistica.AprobarAsync(idPedido, new SolicitudAprobacion(idDeposito), idUsuario));

        Assert.Equal(1, resultados.Count(r => r.Resultado.EsExito));

        // Una sola reserva: la condición de estado dentro del UPDATE impide que
        // la segunda aprobación duplique el compromiso.
        Assert.Single(await repositorio.ListarAsync(idPedido));
    }

    // ------------------------------------------------------------ rechazos

    [Fact]
    public async Task UnPedidoQueNoEstaIngresadoNoSeAprueba()
    {
        if (!HayBase)
        {
            return;
        }

        await ExistenciaAsync(idProducto, 100m);
        var idPedido = await CrearPedidoAsync((idProducto, 1m, 1m));

        Assert.True((await logistica.AprobarAsync(
            idPedido, new SolicitudAprobacion(idDeposito), idUsuario)).Resultado.EsExito);

        var (resultado, _) = await logistica.AprobarAsync(
            idPedido, new SolicitudAprobacion(idDeposito), idUsuario);

        Assert.False(resultado.EsExito);
        Assert.Equal(ErroresLogistica.TransicionInvalida, resultado.Codigo);
    }

    [Fact]
    public async Task UnDepositoDeOtraSucursalNoSirveParaPrepararElPedido()
    {
        if (!HayBase)
        {
            return;
        }

        await ExistenciaAsync(idProducto, 100m);
        var idPedido = await CrearPedidoAsync((idProducto, 1m, 1m));

        var (resultado, _) = await logistica.AprobarAsync(
            idPedido, new SolicitudAprobacion(idDepositoAjeno), idUsuario);

        Assert.False(resultado.EsExito);
        Assert.Equal(ErroresLogistica.DepositoInvalido, resultado.Codigo);
    }

    [Fact]
    public async Task UnDepositoInactivoNoAdmiteReservasNuevas()
    {
        if (!HayBase)
        {
            return;
        }

        await ExistenciaAsync(idProducto, 100m);
        var idPedido = await CrearPedidoAsync((idProducto, 1m, 1m));
        await EjecutarAsync($"UPDATE deposito SET activo = FALSE WHERE id_deposito = {idDeposito};");

        var (resultado, _) = await logistica.AprobarAsync(
            idPedido, new SolicitudAprobacion(idDeposito), idUsuario);

        Assert.False(resultado.EsExito);
        Assert.Equal(ErroresLogistica.DepositoInvalido, resultado.Codigo);
    }

    [Fact]
    public async Task UnUsuarioFueraDeLaSucursalDelPedidoNoAprueba()
    {
        if (!HayBase)
        {
            return;
        }

        await ExistenciaAsync(idProducto, 100m);
        var idPedido = await CrearPedidoAsync((idProducto, 1m, 1m));

        var (resultado, _) = await logistica.AprobarAsync(
            idPedido, new SolicitudAprobacion(idDeposito), idUsuarioAjeno);

        Assert.False(resultado.EsExito);
        Assert.Equal(ErroresLogistica.FueraDeAlcance, resultado.Codigo);
    }

    /// <summary>
    /// La reserva pertenece a un depósito concreto: lo que hay en el secundario
    /// no cubre un pedido que se prepara desde el principal. La historia lo dice
    /// al revés -- si el stock está repartido hay que consolidarlo antes.
    /// </summary>
    [Fact]
    public async Task ElStockDeOtroDepositoDeLaMismaSucursalNoAlcanzaParaAprobar()
    {
        if (!HayBase)
        {
            return;
        }

        await ExistenciaAsync(idProducto, 100m, idDepositoSecundario);
        var idPedido = await CrearPedidoAsync((idProducto, 5m, 1m));

        var (resultado, faltantes) = await logistica.AprobarAsync(
            idPedido, new SolicitudAprobacion(idDeposito), idUsuario);

        Assert.False(resultado.EsExito);
        Assert.Equal(0m, Assert.Single(faltantes).Disponible);
    }

    // ------------------------------------------------ preparar y despachar

    [Fact]
    public async Task ElCicloCompletoDescuentaLaExistenciaReciénAlDespachar()
    {
        if (!HayBase)
        {
            return;
        }

        await ExistenciaAsync(idProducto, 10m);
        var idPedido = await CrearPedidoAsync((idProducto, 4m, 1m));

        Assert.True((await logistica.AprobarAsync(
            idPedido, new SolicitudAprobacion(idDeposito), idUsuario)).Resultado.EsExito);

        // Aprobado: comprometido pero todavía en el depósito.
        Assert.Equal(10m, await LeerExistenciaAsync(idProducto));

        Assert.True((await logistica.IniciarPreparacionAsync(idPedido, idUsuario)).EsExito);
        Assert.Equal(EstadosLogisticos.EnPreparacion, await EstadoAsync(idPedido));

        Assert.True((await logistica.ConfirmarPreparacionAsync(idPedido, idUsuario)).EsExito);
        Assert.Equal(10m, await LeerExistenciaAsync(idProducto));

        var despacho = await logistica.DespacharAsync(idPedido, idUsuario);

        Assert.True(despacho.EsExito, despacho.Mensaje);
        Assert.Equal(EstadosLogisticos.Despachado, await EstadoAsync(idPedido));
        Assert.Single(despacho.Valor!.Movimientos);

        // El egreso recién ocurre acá.
        Assert.Equal(6m, await LeerExistenciaAsync(idProducto));

        // Y la reserva queda consumida, no borrada: el pedido despachado tiene
        // que poder explicar de qué depósito salió.
        var reserva = Assert.Single(await repositorio.ListarAsync(idPedido));
        Assert.Equal(EstadosReserva.Consumida, reserva.Estado);
    }

    [Fact]
    public async Task UnPedidoNoSePuedeDespacharDosVeces()
    {
        if (!HayBase)
        {
            return;
        }

        var idPedido = await PrepararAsync(10m, 4m);

        Assert.True((await logistica.DespacharAsync(idPedido, idUsuario)).EsExito);
        var segundo = await logistica.DespacharAsync(idPedido, idUsuario);

        Assert.False(segundo.EsExito);
        Assert.Equal(ErroresLogistica.TransicionInvalida, segundo.Codigo);
        Assert.Equal(6m, await LeerExistenciaAsync(idProducto));
    }

    [Fact]
    public async Task DosDespachosSimultaneosGeneranUnSoloEgreso()
    {
        if (!HayBase)
        {
            return;
        }

        var idPedido = await PrepararAsync(10m, 4m);

        var resultados = await Task.WhenAll(
            logistica.DespacharAsync(idPedido, idUsuario),
            logistica.DespacharAsync(idPedido, idUsuario));

        Assert.Equal(1, resultados.Count(r => r.EsExito));
        Assert.Equal(6m, await LeerExistenciaAsync(idProducto));
    }

    [Fact]
    public async Task NoSeDespachaUnPedidoQueNoEstaPreparado()
    {
        if (!HayBase)
        {
            return;
        }

        await ExistenciaAsync(idProducto, 10m);
        var idPedido = await CrearPedidoAsync((idProducto, 4m, 1m));

        Assert.True((await logistica.AprobarAsync(
            idPedido, new SolicitudAprobacion(idDeposito), idUsuario)).Resultado.EsExito);

        var despacho = await logistica.DespacharAsync(idPedido, idUsuario);

        Assert.False(despacho.EsExito);
        Assert.Equal(ErroresLogistica.TransicionInvalida, despacho.Codigo);
        Assert.Equal(10m, await LeerExistenciaAsync(idProducto));
    }

    [Fact]
    public async Task LaPreparacionNoArrancaSobreUnPedidoSinAprobar()
    {
        if (!HayBase)
        {
            return;
        }

        await ExistenciaAsync(idProducto, 10m);
        var idPedido = await CrearPedidoAsync((idProducto, 4m, 1m));

        var resultado = await logistica.IniciarPreparacionAsync(idPedido, idUsuario);

        Assert.False(resultado.EsExito);
        Assert.Equal(ErroresLogistica.TransicionInvalida, resultado.Codigo);
    }

    // ------------------------------------------------- separacion fisica

    /// <summary>
    /// El caso que fallaba antes de la preparación física: un pedido de unidades
    /// sueltas sobre un depósito que solo tiene cajas cerradas. La preparación
    /// abre en cascada y el despacho pasa.
    /// </summary>
    [Fact]
    public async Task PrepararAbreEnCascadaYDejaElPedidoDespachable()
    {
        if (!HayBase)
        {
            return;
        }

        var (unidad, _, caja) = await CrearCadenaEmpaquesAsync();
        await ExistenciaEmpaquetadaAsync(caja, cerrados: 2m, baseTotal: 400m);

        var idPedido = await CrearPedidoAsync((idProducto, 3m, 1m, unidad));

        Assert.True((await logistica.AprobarAsync(
            idPedido, new SolicitudAprobacion(idDeposito), idUsuario)).Resultado.EsExito);
        Assert.True((await logistica.IniciarPreparacionAsync(idPedido, idUsuario)).EsExito);

        var preparacion = await logistica.ConfirmarPreparacionAsync(idPedido, idUsuario);
        Assert.True(preparacion.EsExito, preparacion.Mensaje);

        // Se abrió una caja y un blíster. La preparación **abre, no consume**:
        // las diez unidades del blíster quedan sueltas y las tres del pedido
        // salen recién al despachar.
        Assert.Equal(10m, await EmpaqueAsync(unidad, "SUELTO"));
        Assert.Equal(1m, await EmpaqueAsync(caja, "CERRADO"));

        // Abrir no crea ni destruye mercadería.
        Assert.Equal(400m, await LeerExistenciaAsync(idProducto));

        var despacho = await logistica.DespacharAsync(idPedido, idUsuario);

        Assert.True(despacho.EsExito, despacho.Mensaje);
        Assert.Equal(397m, await LeerExistenciaAsync(idProducto));
        Assert.Equal(7m, await EmpaqueAsync(unidad, "SUELTO"));
    }

    [Fact]
    public async Task PrepararNoAbreNadaSiYaHayLoSueltoNecesario()
    {
        if (!HayBase)
        {
            return;
        }

        var (unidad, _, caja) = await CrearCadenaEmpaquesAsync();
        await ExistenciaEmpaquetadaAsync(caja, cerrados: 1m, baseTotal: 210m);
        await EjecutarAsync($"""
            INSERT INTO existencia_empaque (id_producto, id_deposito, id_presentacion, estado, cantidad)
            VALUES ({idProducto}, {idDeposito}, {unidad}, 'SUELTO', 10);
            """);

        var idPedido = await CrearPedidoAsync((idProducto, 4m, 1m, unidad));

        Assert.True((await logistica.AprobarAsync(
            idPedido, new SolicitudAprobacion(idDeposito), idUsuario)).Resultado.EsExito);
        Assert.True((await logistica.IniciarPreparacionAsync(idPedido, idUsuario)).EsExito);
        Assert.True((await logistica.ConfirmarPreparacionAsync(idPedido, idUsuario)).EsExito);

        // La caja quedó intacta: abrir es irreversible y no hacía falta. Las diez
        // sueltas siguen ahí porque preparar no consume.
        Assert.Equal(1m, await EmpaqueAsync(caja, "CERRADO"));
        Assert.Equal(10m, await EmpaqueAsync(unidad, "SUELTO"));
    }

    [Fact]
    public async Task SiNoSePuedeSepararNoQuedaNingunEmpaqueAbierto()
    {
        if (!HayBase)
        {
            return;
        }

        var (unidad, blister, caja) = await CrearCadenaEmpaquesAsync();

        // Un solo blíster: diez unidades sueltas como mucho.
        await EjecutarAsync($"""
            INSERT INTO existencia (id_producto, id_deposito, cantidad)
            VALUES ({idProducto}, {idDeposito}, 10)
            ON CONFLICT (id_producto, id_deposito) DO UPDATE SET cantidad = 10;
            INSERT INTO existencia_empaque (id_producto, id_deposito, id_presentacion, estado, cantidad)
            VALUES ({idProducto}, {idDeposito}, {blister}, 'CERRADO', 1);
            """);

        var idPedido = await CrearPedidoAsync((idProducto, 10m, 1m, unidad));

        Assert.True((await logistica.AprobarAsync(
            idPedido, new SolicitudAprobacion(idDeposito), idUsuario)).Resultado.EsExito);
        Assert.True((await logistica.IniciarPreparacionAsync(idPedido, idUsuario)).EsExito);

        // Se pide una caja entera, que no existe.
        await EjecutarAsync($"UPDATE pedido_renglon SET cantidad = 1, id_presentacion = {caja} WHERE id_pedido = {idPedido};");

        var preparacion = await logistica.ConfirmarPreparacionAsync(idPedido, idUsuario);

        Assert.False(preparacion.EsExito);
        Assert.Equal(ErroresLogistica.ComposicionInsuficiente, preparacion.Codigo);

        // Ni una apertura ni la transición: el blíster sigue cerrado.
        Assert.Equal(1m, await EmpaqueAsync(blister, "CERRADO"));
        Assert.Equal(EstadosLogisticos.EnPreparacion, await EstadoAsync(idPedido));
    }

    /// <summary>
    /// Un blíster pedido sin blísteres cerrados se cumple con unidades sueltas, y
    /// el despacho egresa unidades sueltas y no un blíster: si egresara lo pedido,
    /// la composición del depósito diría que salió un blíster que sigue ahí.
    /// </summary>
    [Fact]
    public async Task UnBlisterSinBlisteresSeCumpleConSueltasYAsiSeDespacha()
    {
        if (!HayBase)
        {
            return;
        }

        var (unidad, blister, _) = await CrearCadenaEmpaquesAsync();

        // Treinta sueltas y ningún blíster ni caja.
        await EjecutarAsync($"""
            INSERT INTO existencia (id_producto, id_deposito, cantidad)
            VALUES ({idProducto}, {idDeposito}, 30)
            ON CONFLICT (id_producto, id_deposito) DO UPDATE SET cantidad = 30;
            INSERT INTO existencia_empaque (id_producto, id_deposito, id_presentacion, estado, cantidad)
            VALUES ({idProducto}, {idDeposito}, {unidad}, 'SUELTO', 30);
            """);

        var idPedido = await CrearPedidoAsync((idProducto, 2m, 10m, blister));

        Assert.True((await logistica.AprobarAsync(
            idPedido, new SolicitudAprobacion(idDeposito), idUsuario)).Resultado.EsExito);
        Assert.True((await logistica.IniciarPreparacionAsync(idPedido, idUsuario)).EsExito);

        var preparacion = await logistica.ConfirmarPreparacionAsync(idPedido, idUsuario);
        Assert.True(preparacion.EsExito, preparacion.Mensaje);

        var separado = Assert.Single(await repositorio.ListarPreparacionAsync(idPedido));
        Assert.True(separado.EsSustitucion);
        Assert.Equal(blister, separado.IdPresentacionPedida);
        Assert.Equal(2m, separado.CantidadPedida);
        Assert.Equal(unidad, separado.IdPresentacionEntregada);
        Assert.Equal(20m, separado.CantidadEntregada);

        Assert.True((await logistica.DespacharAsync(idPedido, idUsuario)).EsExito);

        // Se descontaron veinte unidades sueltas, no dos blísteres.
        Assert.Equal(10m, await EmpaqueAsync(unidad, "SUELTO"));
        Assert.Equal(0m, await EmpaqueAsync(blister, "CERRADO"));
        Assert.Equal(10m, await LeerExistenciaAsync(idProducto));
    }

    [Fact]
    public async Task LaPreparacionDeUnProductoSimpleTambienQuedaRegistrada()
    {
        if (!HayBase)
        {
            return;
        }

        var idPedido = await PrepararAsync(10m, 4m);

        var separado = Assert.Single(await repositorio.ListarPreparacionAsync(idPedido));
        Assert.False(separado.EsSustitucion);
        Assert.Null(separado.IdPresentacionEntregada);
        Assert.Equal(4m, separado.CantidadBase);
    }

    // ------------------------------------------------------------- granel

    [Fact]
    public async Task PrepararGranelAbreLosContenedoresMinimos()
    {
        if (!HayBase)
        {
            return;
        }

        var presentacion = await CrearGranelAsync();
        await ContenedoresAsync(presentacion, contenido: 25m, cantidad: 3m);

        // Treinta kilos: un contenedor de veinticinco no alcanza, dos sí.
        var idPedido = await CrearPedidoAsync((idProducto, 30m, 1m));

        Assert.True((await logistica.AprobarAsync(
            idPedido, new SolicitudAprobacion(idDeposito), idUsuario)).Resultado.EsExito);
        Assert.True((await logistica.IniciarPreparacionAsync(idPedido, idUsuario)).EsExito);

        var preparacion = await logistica.ConfirmarPreparacionAsync(idPedido, idUsuario);
        Assert.True(preparacion.EsExito, preparacion.Mensaje);

        Assert.Equal(2, await ContenedoresEnEstadoAsync("ABIERTO"));
        Assert.Equal(1, await ContenedoresEnEstadoAsync("CERRADO"));

        var despacho = await logistica.DespacharAsync(idPedido, idUsuario);
        Assert.True(despacho.EsExito, despacho.Mensaje);

        // Se consumieron treinta de los cincuenta abiertos: quedan veinte
        // repartidos entre los dos contenedores, cada uno con su remanente.
        Assert.Equal(45m, await LeerExistenciaAsync(idProducto));
        Assert.Equal(20m, await RemanenteAbiertoAsync());
    }

    /// <summary>
    /// Se consume primero lo ya abierto. Un contenedor a medias es mercadería que
    /// se echa a perder si se la deja para después, y abrir otro teniendo uno
    /// empezado multiplica las puntas abiertas sin necesidad.
    /// </summary>
    [Fact]
    public async Task ConUnContenedorYaAbiertoQueAlcanzaNoSeAbreOtro()
    {
        if (!HayBase)
        {
            return;
        }

        var presentacion = await CrearGranelAsync();
        await ContenedoresAsync(presentacion, contenido: 25m, cantidad: 2m);
        await EjecutarAsync($"""
            UPDATE contenedor_granel SET estado = 'ABIERTO'
            WHERE id_contenedor = (
                SELECT MIN(id_contenedor) FROM contenedor_granel WHERE id_producto = {idProducto});
            """);

        var idPedido = await CrearPedidoAsync((idProducto, 10m, 1m));

        Assert.True((await logistica.AprobarAsync(
            idPedido, new SolicitudAprobacion(idDeposito), idUsuario)).Resultado.EsExito);
        Assert.True((await logistica.IniciarPreparacionAsync(idPedido, idUsuario)).EsExito);
        Assert.True((await logistica.ConfirmarPreparacionAsync(idPedido, idUsuario)).EsExito);

        Assert.Equal(1, await ContenedoresEnEstadoAsync("ABIERTO"));
        Assert.Equal(1, await ContenedoresEnEstadoAsync("CERRADO"));
    }

    [Fact]
    public async Task SinContenedoresSuficientesElGranelNoSePrepara()
    {
        if (!HayBase)
        {
            return;
        }

        var presentacion = await CrearGranelAsync();
        await ContenedoresAsync(presentacion, contenido: 25m, cantidad: 1m);

        var idPedido = await CrearPedidoAsync((idProducto, 25m, 1m));

        Assert.True((await logistica.AprobarAsync(
            idPedido, new SolicitudAprobacion(idDeposito), idUsuario)).Resultado.EsExito);
        Assert.True((await logistica.IniciarPreparacionAsync(idPedido, idUsuario)).EsExito);

        // Se pide más de lo que hay físicamente en contenedores.
        await EjecutarAsync($"UPDATE pedido_renglon SET cantidad = 40 WHERE id_pedido = {idPedido};");

        var preparacion = await logistica.ConfirmarPreparacionAsync(idPedido, idUsuario);

        Assert.False(preparacion.EsExito);
        Assert.Equal(ErroresLogistica.ComposicionInsuficiente, preparacion.Codigo);

        // El contenedor sigue cerrado: no se abre a medias para después descubrir
        // que faltaba.
        Assert.Equal(1, await ContenedoresEnEstadoAsync("CERRADO"));
    }

    // --------------------------------------------------------- cancelacion

    [Fact]
    public async Task CancelarLiberaLasReservasSinTocarLaExistencia()
    {
        if (!HayBase)
        {
            return;
        }

        await ExistenciaAsync(idProducto, 10m);
        var idPedido = await CrearPedidoAsync((idProducto, 8m, 1m));

        Assert.True((await logistica.AprobarAsync(
            idPedido, new SolicitudAprobacion(idDeposito), idUsuario)).Resultado.EsExito);

        var cancelacion = await logistica.CancelarAsync(idPedido, "Se arrepintió", idUsuario);

        Assert.True(cancelacion.EsExito, cancelacion.Mensaje);
        Assert.Equal(EstadosPedido.Cancelado, await EstadoAsync(idPedido));
        Assert.Equal(10m, await LeerExistenciaAsync(idProducto));

        var reserva = Assert.Single(await repositorio.ListarAsync(idPedido));
        Assert.Equal(EstadosReserva.Liberada, reserva.Estado);
        Assert.Equal("Se arrepintió", reserva.MotivoLiberacion);
    }

    /// <summary>
    /// Liberar devuelve la mercadería a lo disponible, que es el punto: si no lo
    /// hiciera, cancelar dejaría stock prometido a un pedido que ya no existe.
    /// </summary>
    [Fact]
    public async Task LoLiberadoVuelveAEstarDisponibleParaOtroPedido()
    {
        if (!HayBase)
        {
            return;
        }

        await ExistenciaAsync(idProducto, 10m);
        var primero = await CrearPedidoAsync((idProducto, 8m, 1m));
        var segundo = await CrearPedidoAsync((idProducto, 8m, 1m));

        Assert.True((await logistica.AprobarAsync(
            primero, new SolicitudAprobacion(idDeposito), idUsuario)).Resultado.EsExito);
        Assert.False((await logistica.AprobarAsync(
            segundo, new SolicitudAprobacion(idDeposito), idUsuario)).Resultado.EsExito);

        Assert.True((await logistica.CancelarAsync(primero, "Liberado", idUsuario)).EsExito);

        var reintento = await logistica.AprobarAsync(
            segundo, new SolicitudAprobacion(idDeposito), idUsuario);

        Assert.True(reintento.Resultado.EsExito, reintento.Resultado.Mensaje);
    }

    [Fact]
    public async Task UnPedidoDespachadoYaNoSeCancela()
    {
        if (!HayBase)
        {
            return;
        }

        var idPedido = await PrepararAsync(10m, 4m);
        Assert.True((await logistica.DespacharAsync(idPedido, idUsuario)).EsExito);

        var cancelacion = await logistica.CancelarAsync(idPedido, "Tarde", idUsuario);

        Assert.False(cancelacion.EsExito);
        Assert.Equal(ErroresLogistica.TransicionInvalida, cancelacion.Codigo);
        Assert.Equal(EstadosLogisticos.Despachado, await EstadoAsync(idPedido));
    }

    [Fact]
    public async Task CancelarExigeMotivo()
    {
        if (!HayBase)
        {
            return;
        }

        await ExistenciaAsync(idProducto, 10m);
        var idPedido = await CrearPedidoAsync((idProducto, 4m, 1m));

        var cancelacion = await logistica.CancelarAsync(idPedido, "   ", idUsuario);

        Assert.False(cancelacion.EsExito);
        Assert.Equal(ErroresLogistica.DatosInvalidos, cancelacion.Codigo);
    }

    // ------------------------------------------------------------ auxiliares

    /// <summary>Deja un pedido listo para despachar.</summary>
    private async Task<int> PrepararAsync(decimal existencia, decimal cantidad)
    {
        await ExistenciaAsync(idProducto, existencia);
        var idPedido = await CrearPedidoAsync((idProducto, cantidad, 1m));

        Assert.True((await logistica.AprobarAsync(
            idPedido, new SolicitudAprobacion(idDeposito), idUsuario)).Resultado.EsExito);
        Assert.True((await logistica.IniciarPreparacionAsync(idPedido, idUsuario)).EsExito);
        Assert.True((await logistica.ConfirmarPreparacionAsync(idPedido, idUsuario)).EsExito);

        return idPedido;
    }

    private Task<int> CrearPedidoAsync(params (int IdProducto, decimal Cantidad, decimal Factor)[] renglones)
    {
        return CrearPedidoAsync(renglones
            .Select(r => (r.IdProducto, r.Cantidad, r.Factor, (int?)null))
            .ToArray());
    }

    private async Task<int> CrearPedidoAsync(
        params (int IdProducto, decimal Cantidad, decimal Factor, int? IdPresentacion)[] renglones)
    {
        var numero = $"{prefijo}-{Guid.NewGuid():N}"[..24];

        var idPedido = await EscalarAsync<int>($"""
            INSERT INTO pedido (
                numero, id_cliente, id_sucursal, id_lista, canal, estado, id_usuario_creador,
                id_domicilio_entrega, moneda, total, fecha_confirmacion,
                razon_social_cliente, domicilio_entrega)
            VALUES (
                '{numero}', {idCliente}, {idSucursal}, {idLista}, 'WEB_CORE', 'INGRESADO', {idUsuario},
                {idDomicilio}, 'ARS', 100, NOW(), 'Comercio', 'Calle 1, Localidad')
            RETURNING id_pedido;
            """);

        foreach (var (producto, cantidad, factor, presentacion) in renglones)
        {
            await EjecutarAsync($"""
                INSERT INTO pedido_renglon (
                    id_pedido, id_producto, id_presentacion, cantidad, precio_unitario, subtotal,
                    factor_aplicado)
                VALUES (
                    {idPedido}, {producto},
                    {presentacion?.ToString(CultureInfo.InvariantCulture) ?? "NULL"},
                    {Texto(cantidad)}, 10, 10, {Texto(factor)});
                """);
        }

        return idPedido;
    }

    /// <summary>
    /// Convierte el producto de prueba en uno empaquetado con la misma cadena que
    /// el de demostración: unidad, blíster de diez, caja de veinte blísteres.
    /// </summary>
    private async Task<(int Unidad, int Blister, int Caja)> CrearCadenaEmpaquesAsync()
    {
        await EjecutarAsync(
            $"UPDATE producto SET tipo_fisico = 'UNITARIO_EMPAQUETADO' WHERE id_producto = {idProducto};");

        var unidad = await CrearPresentacionAsync(idProducto, "UN", 1m, esBase: true);
        var blister = await CrearPresentacionAsync(idProducto, "B10", 10m);
        var caja = await CrearPresentacionAsync(idProducto, "C200", 200m);

        await EjecutarAsync($"""
            INSERT INTO composicion_presentacion (id_presentacion_padre, id_presentacion_hija, cantidad)
            VALUES ({blister}, {unidad}, 10), ({caja}, {blister}, 20);
            """);

        return (unidad, blister, caja);
    }

    /// <summary>Convierte el producto de prueba en uno de venta a granel.</summary>
    private async Task<int> CrearGranelAsync()
    {
        await EjecutarAsync($"""
            UPDATE producto
            SET tipo_fisico = 'GRANEL', venta_granel = TRUE,
                cantidad_minima_venta = 0.25, incremento_venta = 0.25
            WHERE id_producto = {idProducto};
            """);

        return await CrearPresentacionAsync(idProducto, "BOLSA", 25m);
    }

    private Task ContenedoresAsync(int idPresentacion, decimal contenido, decimal cantidad)
    {
        return EjecutarAsync($"""
            INSERT INTO existencia (id_producto, id_deposito, cantidad)
            VALUES ({idProducto}, {idDeposito}, {Texto(contenido * cantidad)})
            ON CONFLICT (id_producto, id_deposito) DO UPDATE SET cantidad = EXCLUDED.cantidad;
            INSERT INTO contenedor_granel (
                id_producto, id_deposito, id_presentacion, contenido_inicial, remanente, estado)
            SELECT {idProducto}, {idDeposito}, {idPresentacion},
                   {Texto(contenido)}, {Texto(contenido)}, 'CERRADO'
            FROM generate_series(1, {(int)cantidad});
            """);
    }

    private Task<int> ContenedoresEnEstadoAsync(string estado)
    {
        return EscalarAsync<int>($"""
            SELECT count(*)::int FROM contenedor_granel
            WHERE id_producto = {idProducto} AND estado = '{estado}';
            """);
    }

    private Task<decimal> RemanenteAbiertoAsync()
    {
        return EscalarAsync<decimal>($"""
            SELECT COALESCE(SUM(remanente), 0) FROM contenedor_granel
            WHERE id_producto = {idProducto} AND estado = 'ABIERTO';
            """);
    }

    private Task ExistenciaEmpaquetadaAsync(int idCaja, decimal cerrados, decimal baseTotal)
    {
        return EjecutarAsync($"""
            INSERT INTO existencia (id_producto, id_deposito, cantidad)
            VALUES ({idProducto}, {idDeposito}, {Texto(baseTotal)})
            ON CONFLICT (id_producto, id_deposito) DO UPDATE SET cantidad = EXCLUDED.cantidad;
            INSERT INTO existencia_empaque (id_producto, id_deposito, id_presentacion, estado, cantidad)
            VALUES ({idProducto}, {idDeposito}, {idCaja}, 'CERRADO', {Texto(cerrados)});
            """);
    }

    private Task<decimal> EmpaqueAsync(int idPresentacion, string estado)
    {
        return EscalarAsync<decimal>($"""
            SELECT COALESCE((
                SELECT cantidad FROM existencia_empaque
                WHERE id_producto = {idProducto} AND id_deposito = {idDeposito}
                  AND id_presentacion = {idPresentacion} AND estado = '{estado}'), 0);
            """);
    }

    private Task<int> CrearPresentacionAsync(
        int producto, string sufijo, decimal factor, bool esBase = false)
    {
        return EscalarAsync<int>($"""
            INSERT INTO presentacion (
                id_producto, sku, nombre, cantidad_contenida, id_unidad_contenida,
                factor_base, habilitada_venta, es_base)
            SELECT {producto}, '{prefijo}{sufijo}', 'Empaque {sufijo}', {Texto(factor)}, u.id_unidad,
                   {Texto(factor)}, TRUE, {(esBase ? "TRUE" : "FALSE")}
            FROM unidad_medida u WHERE u.codigo = 'UNIDAD'
            RETURNING id_presentacion;
            """);
    }

    private Task ExistenciaAsync(int idProducto, decimal cantidad, int? deposito = null)
    {
        return EjecutarAsync($"""
            INSERT INTO existencia (id_producto, id_deposito, cantidad)
            VALUES ({idProducto}, {deposito ?? idDeposito}, {Texto(cantidad)})
            ON CONFLICT (id_producto, id_deposito) DO UPDATE SET cantidad = EXCLUDED.cantidad;
            """);
    }

    private Task<decimal> LeerExistenciaAsync(int producto)
    {
        return EscalarAsync<decimal>($"""
            SELECT cantidad FROM existencia
            WHERE id_producto = {producto} AND id_deposito = {idDeposito};
            """);
    }

    private Task<string> EstadoAsync(int idPedido)
    {
        return EscalarAsync<string>($"SELECT estado FROM pedido WHERE id_pedido = {idPedido};");
    }

    private Task<int> CrearUsuarioAsync(string sufijo)
    {
        return EscalarAsync<int>($"""
            WITH rol AS (
                INSERT INTO roles (codigo, nombre) VALUES ('{prefijo}{sufijo}', 'Rol') RETURNING id_rol)
            INSERT INTO usuarios (id_rol, email, nombre_usuario, password_hash)
            SELECT rol.id_rol, '{prefijo.ToLowerInvariant()}{sufijo.ToLowerInvariant()}@prueba.local',
                   '{prefijo}{sufijo}', 'x' FROM rol
            RETURNING id_usuario;
            """);
    }

    private Task<int> CrearDepositoAsync(string sufijo, int sucursal)
    {
        return EscalarAsync<int>($"""
            INSERT INTO deposito (id_sucursal, codigo, nombre)
            VALUES ({sucursal}, '{prefijo}{sufijo}', 'Deposito {sufijo}')
            RETURNING id_deposito;
            """);
    }

    private Task<int> CrearProductoAsync(string sufijo, int idCategoria)
    {
        return EscalarAsync<int>($"""
            INSERT INTO producto (codigo, nombre, id_categoria, id_unidad_base, tipo_fisico, vendible, estado)
            SELECT '{prefijo}{sufijo}', 'Producto {sufijo}', {idCategoria}, u.id_unidad,
                   'SIMPLE', TRUE, 'ACTIVO'
            FROM unidad_medida u WHERE u.codigo = 'UNIDAD'
            RETURNING id_producto;
            """);
    }

    private static string Texto(decimal valor)
    {
        return valor.ToString(CultureInfo.InvariantCulture);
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
