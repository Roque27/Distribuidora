using Distribuidora.Backend.Catalogo;
using Distribuidora.Backend.Inventario;
using Npgsql;
using Xunit;

namespace Distribuidora.Backend.Tests;

/// <summary>
/// La disponibilidad frente al inventario de US012, contra PostgreSQL real.
///
/// Una reserva promete mercadería sin moverla: la existencia física no cambia y
/// lo que cambia es cuánto queda para prometerle a otro. Estas pruebas verifican
/// el lado que US017 le agrega a US012 -- que una salida no pueda llevarse lo ya
/// prometido -- porque esa regla vive entera en SQL, dentro de la transacción que
/// bloquea la existencia, y un doble de prueba no probaría nada de eso.
/// </summary>
public sealed class ReservasIntegracionTests : IAsyncLifetime
{
    private const string VariableConexion = "DISTRIBUIDORA_TEST_CONNECTION";

    private readonly string prefijo = $"RS{Guid.NewGuid():N}"[..10].ToUpperInvariant();
    private NpgsqlDataSource? dataSource;

    private int idUsuario;
    private int idSucursal;
    private int idDeposito;
    private int idDepositoSecundario;
    private int idProducto;
    private int idMotivo;
    private int idPedido;
    private int idRenglon;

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
                INSERT INTO roles (codigo, nombre) VALUES ('{prefijo}R', 'Rol reservas') RETURNING id_rol)
            INSERT INTO usuarios (id_rol, email, nombre_usuario, password_hash)
            SELECT rol.id_rol, '{prefijo.ToLowerInvariant()}@prueba.local', '{prefijo}U', 'x' FROM rol
            RETURNING id_usuario;
            """);

        idSucursal = await EscalarAsync<int>(
            $"INSERT INTO sucursal (codigo, nombre) VALUES ('{prefijo}S', 'Sucursal') RETURNING id_sucursal;");

        idDeposito = await EscalarAsync<int>(
            $"INSERT INTO deposito (id_sucursal, codigo, nombre) VALUES ({idSucursal}, '{prefijo}D1', 'Principal') RETURNING id_deposito;");
        idDepositoSecundario = await EscalarAsync<int>(
            $"INSERT INTO deposito (id_sucursal, codigo, nombre) VALUES ({idSucursal}, '{prefijo}D2', 'Secundario') RETURNING id_deposito;");

        await EjecutarAsync(
            $"INSERT INTO usuario_sucursal (id_usuario, id_sucursal, es_predeterminada) VALUES ({idUsuario}, {idSucursal}, TRUE);");

        var idCategoria = await EscalarAsync<int>(
            $"INSERT INTO categoria (codigo, nombre) VALUES ('{prefijo}C', 'Categoria') RETURNING id_categoria;");

        idProducto = await EscalarAsync<int>($"""
            INSERT INTO producto (codigo, nombre, id_categoria, id_unidad_base, tipo_fisico, vendible, estado)
            SELECT '{prefijo}P', 'Producto reservas', {idCategoria}, u.id_unidad, 'SIMPLE', TRUE, 'ACTIVO'
            FROM unidad_medida u WHERE u.codigo = 'UNIDAD'
            RETURNING id_producto;
            """);

        idMotivo = await EscalarAsync<int>(
            "SELECT id_motivo FROM motivo_ajuste WHERE codigo = 'CONTEO_FISICO';");

        // La reserva cuelga de un renglón de pedido, así que hace falta la cadena
        // entera. Un pedido INGRESADO exige número, fecha de confirmación e
        // instantánea: las restricciones de V018 no admiten un confirmado a
        // medias, y eso es deliberado.
        var idLista = await EscalarAsync<int>(
            $"INSERT INTO lista_precios (codigo, nombre, activo) VALUES ('{prefijo}L', 'Lista', TRUE) RETURNING id_lista;");

        var idCliente = await EscalarAsync<int>($"""
            INSERT INTO cliente (codigo, razon_social, id_lista)
            VALUES ('{prefijo}CL', 'Comercio de prueba', {idLista})
            RETURNING id_cliente;
            """);

        var idDomicilio = await EscalarAsync<int>($"""
            INSERT INTO domicilio_cliente (id_cliente, calle, numero, localidad, es_entrega)
            VALUES ({idCliente}, 'Calle', '1', 'Localidad', TRUE)
            RETURNING id_domicilio;
            """);

        idPedido = await EscalarAsync<int>($"""
            INSERT INTO pedido (
                numero, id_cliente, id_sucursal, id_lista, canal, estado, id_usuario_creador,
                id_domicilio_entrega, moneda, total, fecha_confirmacion,
                razon_social_cliente, domicilio_entrega)
            VALUES (
                '{prefijo}-1', {idCliente}, {idSucursal}, {idLista}, 'WEB_CORE', 'INGRESADO', {idUsuario},
                {idDomicilio}, 'ARS', 100, NOW(),
                'Comercio de prueba', 'Calle 1, Localidad')
            RETURNING id_pedido;
            """);

        idRenglon = await EscalarAsync<int>($"""
            INSERT INTO pedido_renglon (id_pedido, id_producto, cantidad, precio_unitario, subtotal)
            VALUES ({idPedido}, {idProducto}, 8, 10, 80)
            RETURNING id_renglon;
            """);
    }

    public async Task DisposeAsync()
    {
        if (dataSource is null)
        {
            return;
        }

        await EjecutarAsync($"""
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
            DELETE FROM existencia WHERE id_producto IN (
                SELECT id_producto FROM producto WHERE codigo LIKE '{prefijo}%');
            DELETE FROM producto WHERE codigo LIKE '{prefijo}%';
            DELETE FROM categoria WHERE codigo LIKE '{prefijo}%';
            DELETE FROM usuario_sucursal WHERE id_usuario IN (
                SELECT id_usuario FROM usuarios WHERE nombre_usuario LIKE '{prefijo}%');
            DELETE FROM deposito WHERE codigo LIKE '{prefijo}%';
            DELETE FROM sucursal WHERE codigo LIKE '{prefijo}%';
            DELETE FROM usuarios WHERE nombre_usuario LIKE '{prefijo}%';
            DELETE FROM roles WHERE codigo LIKE '{prefijo}%';
            """);

        await dataSource.DisposeAsync();
    }

    // --------------------------------------------------- lo que la reserva frena

    [Fact]
    public async Task UnEgresoNoSeLlevaLaMercaderiaReservada()
    {
        if (!HayBase)
        {
            return;
        }

        var servicio = CrearServicio();
        await servicio.IngresarAsync(Operacion(10m), idUsuario);
        await ReservarAsync(8m);

        // Hay diez en el depósito, pero ocho están prometidos: solo dos se pueden
        // sacar, y cinco no.
        var egreso = await servicio.EgresarAsync(Operacion(5m), idUsuario);

        Assert.False(egreso.EsExito);
        Assert.Equal(ErroresInventario.StockReservado, egreso.Codigo);

        // La existencia física no se tocó: la reserva promete, no mueve.
        Assert.Equal(10m, await ExistenciaAsync());
    }

    [Fact]
    public async Task UnEgresoDentroDeLoDisponibleSeConfirma()
    {
        if (!HayBase)
        {
            return;
        }

        var servicio = CrearServicio();
        await servicio.IngresarAsync(Operacion(10m), idUsuario);
        await ReservarAsync(8m);

        var egreso = await servicio.EgresarAsync(Operacion(2m), idUsuario);

        Assert.True(egreso.EsExito, egreso.Mensaje);
        Assert.Equal(8m, await ExistenciaAsync());
    }

    /// <summary>
    /// El código es distinto del de stock insuficiente a propósito: al operador
    /// del depósito le cambia qué hacer. Si falta mercadería hay que reponerla;
    /// si está reservada, reponer no resuelve nada y hay que liberar o despachar
    /// el pedido que la retiene.
    /// </summary>
    [Fact]
    public async Task FaltarMercaderiaYTenerlaReservadaSonErroresDistintos()
    {
        if (!HayBase)
        {
            return;
        }

        var servicio = CrearServicio();
        await servicio.IngresarAsync(Operacion(3m), idUsuario);

        var sinStock = await servicio.EgresarAsync(Operacion(5m), idUsuario);
        Assert.Equal(ErroresInventario.StockInsuficiente, sinStock.Codigo);

        await ReservarAsync(3m);
        var reservado = await servicio.EgresarAsync(Operacion(1m), idUsuario);
        Assert.Equal(ErroresInventario.StockReservado, reservado.Codigo);
    }

    [Fact]
    public async Task UnaTransferenciaTampocoSeLlevaLoReservado()
    {
        if (!HayBase)
        {
            return;
        }

        var servicio = CrearServicio();
        await servicio.IngresarAsync(Operacion(10m), idUsuario);
        await ReservarAsync(8m);

        var transferencia = await servicio.TransferirAsync(
            Operacion(5m), idDepositoSecundario, idUsuario);

        Assert.False(transferencia.EsExito);
        Assert.Equal(ErroresInventario.StockReservado, transferencia.Codigo);
        Assert.Equal(10m, await ExistenciaAsync());
    }

    [Fact]
    public async Task UnAjusteALaBajaTampocoSeLlevaLoReservado()
    {
        if (!HayBase)
        {
            return;
        }

        var servicio = CrearServicio();
        await servicio.IngresarAsync(Operacion(10m), idUsuario);
        await ReservarAsync(8m);

        // Un ajuste declara la cantidad **contada**, no una diferencia: el
        // servicio calcula el delta contra el saldo teórico. Contar cuatro sobre
        // diez teóricos es bajar seis, y deja el saldo por debajo de los ocho
        // prometidos.
        var ajuste = await servicio.AjustarAsync(
            Operacion(4m) with { IdMotivoAjuste = idMotivo }, idUsuario);

        Assert.False(ajuste.EsExito);
        Assert.Equal(ErroresInventario.StockReservado, ajuste.Codigo);
        Assert.Equal(10m, await ExistenciaAsync());
    }

    // ------------------------------------------------ lo que la reserva no frena

    /// <summary>
    /// Un ingreso nunca reduce lo disponible, así que no se comprueba. Si se
    /// comprobara, una existencia que quedó por debajo de sus reservas -- por una
    /// corrección de datos, por ejemplo -- no tendría forma de recomponerse:
    /// reponer estaría bloqueado por la misma reserva que la reposición viene a
    /// cubrir.
    /// </summary>
    [Fact]
    public async Task UnIngresoNoSeBloqueaAunqueLaExistenciaEsteDebajoDeLoReservado()
    {
        if (!HayBase)
        {
            return;
        }

        var servicio = CrearServicio();
        await servicio.IngresarAsync(Operacion(10m), idUsuario);
        await ReservarAsync(8m);

        // Se fuerza la existencia por debajo de la reserva, sin pasar por el
        // inventario: es el estado inconsistente que hay que poder salir.
        await EjecutarAsync($"""
            UPDATE existencia SET cantidad = 2
            WHERE id_producto = {idProducto} AND id_deposito = {idDeposito};
            """);

        var ingreso = await servicio.IngresarAsync(Operacion(20m), idUsuario);

        Assert.True(ingreso.EsExito, ingreso.Mensaje);
        Assert.Equal(22m, await ExistenciaAsync());
    }

    [Fact]
    public async Task UnaReservaLiberadaDejaDeComprometerMercaderia()
    {
        if (!HayBase)
        {
            return;
        }

        var servicio = CrearServicio();
        await servicio.IngresarAsync(Operacion(10m), idUsuario);
        await ReservarAsync(8m);

        await EjecutarAsync($"""
            UPDATE reserva
            SET estado = 'LIBERADA', motivo_liberacion = 'Prueba', fecha_estado = NOW()
            WHERE id_renglon = {idRenglon};
            """);

        var egreso = await servicio.EgresarAsync(Operacion(9m), idUsuario);

        Assert.True(egreso.EsExito, egreso.Mensaje);
    }

    [Fact]
    public async Task UnaReservaConsumidaTampocoCompromete()
    {
        if (!HayBase)
        {
            return;
        }

        var servicio = CrearServicio();
        await servicio.IngresarAsync(Operacion(10m), idUsuario);
        await ReservarAsync(8m);

        // Es lo que hace el despacho: marca la reserva como consumida en la misma
        // transacción y recién entonces egresa, así que para cuando el inventario
        // mira lo comprometido esa reserva ya no está.
        await EjecutarAsync(
            $"UPDATE reserva SET estado = 'CONSUMIDA', fecha_estado = NOW() WHERE id_renglon = {idRenglon};");

        var egreso = await servicio.EgresarAsync(Operacion(8m), idUsuario);

        Assert.True(egreso.EsExito, egreso.Mensaje);
        Assert.Equal(2m, await ExistenciaAsync());
    }

    [Fact]
    public async Task LaReservaDeOtroDepositoNoComprometeAEste()
    {
        if (!HayBase)
        {
            return;
        }

        var servicio = CrearServicio();
        await servicio.IngresarAsync(Operacion(10m), idUsuario);
        await ReservarAsync(8m, idDepositoSecundario);

        // La reserva pertenece a un depósito concreto y no es intercambiable: lo
        // prometido en el secundario no limita lo que sale del principal.
        var egreso = await servicio.EgresarAsync(Operacion(9m), idUsuario);

        Assert.True(egreso.EsExito, egreso.Mensaje);
    }

    // ------------------------------------------------------------ auxiliares

    private async Task ReservarAsync(decimal cantidad, int? deposito = null)
    {
        await EjecutarAsync($"""
            INSERT INTO reserva (
                id_pedido, id_renglon, id_producto, id_deposito, cantidad_base, id_usuario)
            VALUES (
                {idPedido}, {idRenglon}, {idProducto}, {deposito ?? idDeposito},
                {cantidad.ToString(System.Globalization.CultureInfo.InvariantCulture)}, {idUsuario});
            """);
    }

    private Task<decimal> ExistenciaAsync()
    {
        return EscalarAsync<decimal>($"""
            SELECT cantidad FROM existencia
            WHERE id_producto = {idProducto} AND id_deposito = {idDeposito};
            """);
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

    private SolicitudOperacion Operacion(decimal cantidad, int? deposito = null)
    {
        return new SolicitudOperacion(
            idProducto, deposito ?? idDeposito, cantidad, null, null, null, null);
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
