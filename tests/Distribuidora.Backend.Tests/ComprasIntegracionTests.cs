using System.Text.Json;
using Distribuidora.Backend.Catalogo;
using Distribuidora.Backend.Compras;
using Distribuidora.Backend.Inventario;
using Npgsql;
using Xunit;

namespace Distribuidora.Backend.Tests;

/// <summary>
/// Compras contra PostgreSQL real. Cada prueba arma su propio padrón con un
/// prefijo propio y lo borra al terminar, igual que las de inventario.
/// </summary>
public sealed class ComprasIntegracionTests : IAsyncLifetime
{
    private const string VariableConexion = "DISTRIBUIDORA_TEST_CONNECTION";

    private readonly string prefijo = $"CP{Guid.NewGuid():N}"[..10].ToUpperInvariant();
    private NpgsqlDataSource? dataSource;

    private int idUsuario;
    private int idSucursal;
    private int idSucursalAjena;
    private int idDeposito;
    private int idDepositoAjeno;
    private int idProveedor;

    private int idProductoSimple;
    private int idPresentacionUnidad;
    private int idPresentacionCaja;

    private int idProductoGranel;
    private int idPresentacionBolsa;
    private int idPresentacionSuelta;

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
                INSERT INTO roles (codigo, nombre) VALUES ('{prefijo}R', 'Rol compras') RETURNING id_rol)
            INSERT INTO usuarios (id_rol, email, nombre_usuario, password_hash)
            SELECT rol.id_rol, '{prefijo.ToLowerInvariant()}@prueba.local', '{prefijo}U', 'x' FROM rol
            RETURNING id_usuario;
            """);

        idSucursal = await EscalarAsync<int>(
            $"INSERT INTO sucursal (codigo, nombre) VALUES ('{prefijo}S1', 'Sucursal compras') RETURNING id_sucursal;");
        idSucursalAjena = await EscalarAsync<int>(
            $"INSERT INTO sucursal (codigo, nombre) VALUES ('{prefijo}S2', 'Sucursal ajena') RETURNING id_sucursal;");

        idDeposito = await EscalarAsync<int>(
            $"INSERT INTO deposito (id_sucursal, codigo, nombre) VALUES ({idSucursal}, '{prefijo}D1', 'Central') RETURNING id_deposito;");
        idDepositoAjeno = await EscalarAsync<int>(
            $"INSERT INTO deposito (id_sucursal, codigo, nombre) VALUES ({idSucursalAjena}, '{prefijo}D2', 'Ajeno') RETURNING id_deposito;");

        // El usuario opera en las dos sucursales: así la regla que se prueba al
        // recibir en el depósito ajeno es la de la orden y no la de alcance.
        await EjecutarAsync($"""
            INSERT INTO usuario_sucursal (id_usuario, id_sucursal, es_predeterminada)
            VALUES ({idUsuario}, {idSucursal}, TRUE), ({idUsuario}, {idSucursalAjena}, FALSE);
            """);

        var idCategoria = await EscalarAsync<int>(
            $"INSERT INTO categoria (codigo, nombre) VALUES ('{prefijo}C', 'Categoria compras') RETURNING id_categoria;");

        idProductoSimple = await EscalarAsync<int>($"""
            INSERT INTO producto (codigo, nombre, id_categoria, id_unidad_base, tipo_fisico, comprable, vendible, estado)
            SELECT '{prefijo}PS', 'Producto simple', {idCategoria}, u.id_unidad, 'SIMPLE', TRUE, TRUE, 'ACTIVO'
            FROM unidad_medida u WHERE u.codigo = 'UNIDAD'
            RETURNING id_producto;
            """);

        idPresentacionUnidad = await CrearPresentacionAsync(
            idProductoSimple, "UN", "Unidad", 1m, "UNIDAD", esBase: true);
        idPresentacionCaja = await CrearPresentacionAsync(
            idProductoSimple, "CJ", "Caja x12", 12m, "UNIDAD");

        idProductoGranel = await EscalarAsync<int>($"""
            INSERT INTO producto (codigo, nombre, id_categoria, id_unidad_base, tipo_fisico, comprable, vendible, estado)
            SELECT '{prefijo}PG', 'Producto granel', {idCategoria}, u.id_unidad, 'GRANEL', TRUE, TRUE, 'ACTIVO'
            FROM unidad_medida u WHERE u.codigo = 'KILOGRAMO'
            RETURNING id_producto;
            """);

        // La bolsa repone granel; la suelta no. La segunda existe para que un
        // ingreso de granel sin contenedor falle y se pueda probar la atomicidad.
        idPresentacionBolsa = await CrearPresentacionAsync(
            idProductoGranel, "BL", "Bolsa 25 kg", 25.5m, "KILOGRAMO", contenedor: true);
        idPresentacionSuelta = await CrearPresentacionAsync(
            idProductoGranel, "SU", "Suelto 1 kg", 1m, "KILOGRAMO");

        idProveedor = await EscalarAsync<int>($"""
            INSERT INTO proveedor (codigo, razon_social, identificacion_fiscal)
            VALUES ('{prefijo}PV', 'Proveedor prueba', '{prefijo}30')
            RETURNING id_proveedor;
            """);
    }

    public async Task DisposeAsync()
    {
        if (dataSource is null)
        {
            return;
        }

        await EjecutarAsync($"""
            DELETE FROM idempotencia WHERE clave LIKE '{prefijo}%';
            DELETE FROM recepcion_renglon WHERE id_recepcion IN (
                SELECT id_recepcion FROM recepcion WHERE id_proveedor IN (
                    SELECT id_proveedor FROM proveedor
                    WHERE codigo LIKE '{prefijo}%' OR razon_social LIKE '{prefijo}%'));
            DELETE FROM recepcion WHERE id_proveedor IN (
                SELECT id_proveedor FROM proveedor
                WHERE codigo LIKE '{prefijo}%' OR razon_social LIKE '{prefijo}%');
            DELETE FROM orden_compra_renglon WHERE id_orden IN (
                SELECT id_orden FROM orden_compra WHERE id_proveedor IN (
                    SELECT id_proveedor FROM proveedor
                    WHERE codigo LIKE '{prefijo}%' OR razon_social LIKE '{prefijo}%'));
            DELETE FROM orden_compra WHERE id_proveedor IN (
                SELECT id_proveedor FROM proveedor
                WHERE codigo LIKE '{prefijo}%' OR razon_social LIKE '{prefijo}%');
            DELETE FROM proveedor_producto WHERE id_proveedor IN (
                SELECT id_proveedor FROM proveedor
                WHERE codigo LIKE '{prefijo}%' OR razon_social LIKE '{prefijo}%');
            DELETE FROM proveedor WHERE codigo LIKE '{prefijo}%' OR razon_social LIKE '{prefijo}%';
            DELETE FROM contenedor_granel WHERE id_producto IN (
                SELECT id_producto FROM producto WHERE codigo LIKE '{prefijo}%');
            DELETE FROM existencia_empaque WHERE id_producto IN (
                SELECT id_producto FROM producto WHERE codigo LIKE '{prefijo}%');
            DELETE FROM movimiento_inventario WHERE id_producto IN (
                SELECT id_producto FROM producto WHERE codigo LIKE '{prefijo}%');
            DELETE FROM existencia WHERE id_producto IN (
                SELECT id_producto FROM producto WHERE codigo LIKE '{prefijo}%');
            DELETE FROM presentacion WHERE sku LIKE '{prefijo}%';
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

    // ---------------------------------------------------------------- proveedores

    [Fact]
    public async Task UnaIdentificacionFiscalNoPerteneceADosProveedoresActivos()
    {
        if (!HayBase)
        {
            return;
        }

        var servicio = CrearProveedores();
        var alta = await servicio.CrearAsync(new SolicitudProveedor(
            $"{prefijo} Distribuidora del norte", $"{prefijo}77", null, null, null));
        Assert.True(alta.EsExito);
        Assert.StartsWith("PRV-", alta.Valor!.Codigo);

        var repetida = await servicio.CrearAsync(new SolicitudProveedor(
            $"{prefijo} Otra razón social", $"{prefijo}77", null, null, null));

        Assert.False(repetida.EsExito);
        Assert.Equal(ErroresCompras.IdentificacionDuplicada, repetida.Codigo);

        // Inactivar libera la identificación y conserva el historial del anterior.
        Assert.True((await servicio.CambiarEstadoAsync(alta.Valor.IdProveedor, false)).EsExito);
        var sucesora = await servicio.CrearAsync(new SolicitudProveedor(
            $"{prefijo} Otra razón social", $"{prefijo}77", null, null, null));
        Assert.True(sucesora.EsExito);
    }

    [Fact]
    public async Task UnProveedorInactivoNoEntraEnOrdenesNuevas()
    {
        if (!HayBase)
        {
            return;
        }

        await EjecutarAsync($"UPDATE proveedor SET activo = FALSE WHERE id_proveedor = {idProveedor};");

        var creacion = await CrearOrdenes().CrearAsync(
            new SolicitudOrdenCompra(idProveedor, idSucursal, null, null, new[]
            {
                new SolicitudRenglonOrden(idProductoSimple, idPresentacionCaja, 2m, 100m)
            }),
            idUsuario);

        Assert.False(creacion.EsExito);
        Assert.Equal(ErroresCompras.ReferenciaInactiva, creacion.Codigo);
    }

    // ------------------------------------------------------------------- órdenes

    [Fact]
    public async Task ElCicloVaDeBorradorARecibidaSinConfundirLoSolicitadoConLoRecibido()
    {
        if (!HayBase)
        {
            return;
        }

        var ordenes = CrearOrdenes();
        var borrador = await CrearOrdenAsync(ordenes, (idPresentacionCaja, 3m, 120.50m));

        Assert.Equal(EstadosOrden.Borrador, borrador.Estado);
        Assert.Equal(361.50m, borrador.Total);
        Assert.Null(borrador.FechaEmision);
        Assert.Equal(0m, borrador.Renglones.Single().CantidadRecibida);

        var emitida = await ordenes.EmitirAsync(borrador.IdOrden, idUsuario);
        Assert.True(emitida.EsExito);
        Assert.Equal(EstadosOrden.Emitida, emitida.Valor!.Estado);
        Assert.NotNull(emitida.Valor.FechaEmision);

        // La instantánea viaja con el renglón: producto, presentación y factor.
        var renglon = emitida.Valor.Renglones.Single();
        Assert.Equal($"{prefijo}PS", renglon.CodigoProducto);
        Assert.Equal($"{prefijo}CJ", renglon.SkuPresentacion);
        Assert.Equal(12m, renglon.FactorAplicado);

        var recepcion = await CrearRecepciones().ConfirmarAsync(
            RecepcionDeOrden(emitida.Valor, (renglon.IdRenglon, 3m)), idUsuario, false);

        Assert.True(recepcion.EsExito);

        var final = (await ordenes.ObtenerAsync(borrador.IdOrden))!;
        Assert.Equal(EstadosOrden.Recibida, final.Estado);
        Assert.Equal(3m, final.Renglones.Single().CantidadRecibida);
        Assert.Equal(0m, final.Renglones.Single().Pendiente);
        Assert.Equal(36m, await ExistenciaAsync(idProductoSimple));
    }

    [Fact]
    public async Task VariasRecepcionesParcialesDejanElSaldoPendienteCorrecto()
    {
        if (!HayBase)
        {
            return;
        }

        var ordenes = CrearOrdenes();
        var recepciones = CrearRecepciones();
        var orden = await EmitirOrdenAsync(ordenes, (idPresentacionUnidad, 10m, 5m));
        var idRenglon = orden.Renglones.Single().IdRenglon;

        Assert.True((await recepciones.ConfirmarAsync(
            RecepcionDeOrden(orden, (idRenglon, 4m)), idUsuario, false)).EsExito);

        var parcial = (await ordenes.ObtenerAsync(orden.IdOrden))!;
        Assert.Equal(EstadosOrden.RecibidaParcial, parcial.Estado);
        Assert.Equal(6m, parcial.Renglones.Single().Pendiente);

        Assert.True((await recepciones.ConfirmarAsync(
            RecepcionDeOrden(parcial, (idRenglon, 6m)), idUsuario, false)).EsExito);

        var completa = (await ordenes.ObtenerAsync(orden.IdOrden))!;
        Assert.Equal(EstadosOrden.Recibida, completa.Estado);
        Assert.Equal(0m, completa.Renglones.Single().Pendiente);
        Assert.Equal(10m, await ExistenciaAsync(idProductoSimple));
        Assert.Equal(2, (await recepciones.ListarPorOrdenAsync(orden.IdOrden)).Count);
    }

    [Fact]
    public async Task EmitirYCancelarSinRecibirNoCambiaElInventario()
    {
        if (!HayBase)
        {
            return;
        }

        var ordenes = CrearOrdenes();
        var orden = await EmitirOrdenAsync(ordenes, (idPresentacionCaja, 5m, 80m));

        Assert.Equal(0m, await ExistenciaAsync(idProductoSimple));

        var cancelada = await ordenes.CancelarAsync(orden.IdOrden, idUsuario);
        Assert.True(cancelada.EsExito);
        Assert.Equal(EstadosOrden.Cancelada, cancelada.Valor!.Estado);
        Assert.Equal(0m, await ExistenciaAsync(idProductoSimple));

        var tardia = await CrearRecepciones().ConfirmarAsync(
            RecepcionDeOrden(orden, (orden.Renglones.Single().IdRenglon, 1m)), idUsuario, false);

        Assert.False(tardia.EsExito);
        Assert.Equal(ErroresCompras.TransicionInvalida, tardia.Codigo);
    }

    [Fact]
    public async Task UnaOrdenEmitidaYaNoAdmiteCambiosDeCantidadesNiImportes()
    {
        if (!HayBase)
        {
            return;
        }

        var ordenes = CrearOrdenes();
        var orden = await EmitirOrdenAsync(ordenes, (idPresentacionCaja, 2m, 10m));

        var intento = await ordenes.ActualizarAsync(
            orden.IdOrden,
            new SolicitudOrdenCompra(idProveedor, idSucursal, null, null, new[]
            {
                new SolicitudRenglonOrden(idProductoSimple, idPresentacionCaja, 99m, 1m)
            }),
            idUsuario);

        Assert.False(intento.EsExito);
        Assert.Equal(ErroresCompras.TransicionInvalida, intento.Codigo);
        Assert.Equal(20m, (await ordenes.ObtenerAsync(orden.IdOrden))!.Total);
    }

    // ---------------------------------------------------------------- recepciones

    [Fact]
    public async Task LaConversionDesdeCajasYBolsasLlegaALaUnidadBase()
    {
        if (!HayBase)
        {
            return;
        }

        var ordenes = CrearOrdenes();
        var orden = await EmitirOrdenAsync(
            ordenes,
            (idPresentacionCaja, 2m, 100m),
            (idPresentacionBolsa, 3m, 900m));

        var caja = orden.Renglones.First(r => r.IdPresentacion == idPresentacionCaja);
        var bolsa = orden.Renglones.First(r => r.IdPresentacion == idPresentacionBolsa);

        var recepcion = await CrearRecepciones().ConfirmarAsync(
            RecepcionDeOrden(orden, (caja.IdRenglon, 2m), (bolsa.IdRenglon, 3m)), idUsuario, false);

        Assert.True(recepcion.EsExito);
        Assert.Equal(24m, await ExistenciaAsync(idProductoSimple));

        // La bolsa fracciona: 3 bolsas de 25,5 kg son 76,5 kg de unidad base.
        Assert.Equal(76.5m, await ExistenciaAsync(idProductoGranel));
        Assert.Equal(3L, await EscalarAsync<long>($"""
            SELECT count(*) FROM contenedor_granel
            WHERE id_producto = {idProductoGranel} AND id_deposito = {idDeposito};
            """));
    }

    /// <summary>
    /// Prueba central de la historia. La recepción tiene dos renglones y el
    /// segundo no puede confirmarse porque su presentación no repone granel.
    ///
    /// Si la confirmación no fuese una sola transacción, el primer movimiento
    /// quedaría aplicado, la cabecera de recepción existiría y la orden habría
    /// cambiado de estado con una entrega que nunca ocurrió. Se ejercita el
    /// repositorio directamente porque el servicio rechaza ese renglón antes, y
    /// lo que se demuestra acá es el alcance de la transacción.
    /// </summary>
    [Fact]
    public async Task UnaRecepcionCuyoUltimoMovimientoFallaNoDejaNingunoDeLosAnteriores()
    {
        if (!HayBase)
        {
            return;
        }

        var orden = await EmitirOrdenAsync(
            CrearOrdenes(),
            (idPresentacionCaja, 2m, 100m),
            (idPresentacionSuelta, 4m, 50m));

        var caja = orden.Renglones.First(r => r.IdPresentacion == idPresentacionCaja);
        var suelta = orden.Renglones.First(r => r.IdPresentacion == idPresentacionSuelta);

        var (estado, resultado) = await CrearRepositorioRecepciones().ConfirmarAsync(
            RecepcionDeOrden(orden, (caja.IdRenglon, 2m), (suelta.IdRenglon, 4m)),
            idProveedor,
            idSucursal,
            idUsuario,
            new[]
            {
                Preparar(caja, 2m, TiposFisicos.Simple, 12m, false),
                Preparar(suelta, 4m, TiposFisicos.Granel, 1m, false)
            });

        Assert.Equal(ResultadoRecepcion.ComposicionInsuficiente, estado);
        Assert.Null(resultado);

        // Ni el movimiento del primer renglón, ni la recepción, ni el estado.
        Assert.Equal(0m, await ExistenciaAsync(idProductoSimple));
        Assert.Equal(0L, await EscalarAsync<long>($"""
            SELECT count(*) FROM movimiento_inventario
            WHERE id_producto IN ({idProductoSimple}, {idProductoGranel}) AND id_deposito = {idDeposito};
            """));
        Assert.Equal(0L, await EscalarAsync<long>(
            $"SELECT count(*) FROM recepcion WHERE id_orden = {orden.IdOrden};"));

        var intacta = (await CrearOrdenes().ObtenerAsync(orden.IdOrden))!;
        Assert.Equal(EstadosOrden.Emitida, intacta.Estado);
        Assert.All(intacta.Renglones, r => Assert.Equal(0m, r.CantidadRecibida));
    }

    /// <summary>
    /// Veinte recepciones simultáneas de una unidad contra un pendiente de diez.
    ///
    /// El control vive en el repositorio, que bloquea la orden y sus renglones
    /// antes de leer lo pendiente. Sin ese bloqueo todas leen el mismo saldo y
    /// las veinte pasan la validación; lo que queda después es el <c>CHECK</c> de
    /// la base, que aborta con una excepción en vez de rechazar limpiamente.
    /// </summary>
    [Fact]
    public async Task RecepcionesConcurrentesNoSuperanLaCantidadPendiente()
    {
        if (!HayBase)
        {
            return;
        }

        var ordenes = CrearOrdenes();
        var orden = await EmitirOrdenAsync(ordenes, (idPresentacionUnidad, 10m, 3m));
        var idRenglon = orden.Renglones.Single().IdRenglon;

        var confirmaciones = Enumerable
            .Range(0, 20)
            .Select(_ => CrearRecepciones().ConfirmarAsync(
                RecepcionDeOrden(orden, (idRenglon, 1m)), idUsuario, false))
            .ToArray();

        var resultados = await Task.WhenAll(confirmaciones);
        var confirmadas = resultados.Count(r => r.EsExito);

        Assert.True(
            confirmadas == 10,
            $"Se confirmaron {confirmadas} recepciones de 1 sobre un pendiente de 10.");
        // Las que llegan mientras todavía queda saldo se rechazan por
        // sobreentrega; las que llegan una vez completa la orden, porque una
        // orden recibida ya no admite recepciones. Ninguna se cuela.
        Assert.All(
            resultados.Where(r => !r.EsExito),
            r => Assert.Contains(
                r.Codigo,
                new[] { ErroresCompras.SobreEntrega, ErroresCompras.TransicionInvalida }));

        var final = (await ordenes.ObtenerAsync(orden.IdOrden))!;
        Assert.Equal(EstadosOrden.Recibida, final.Estado);
        Assert.Equal(10m, final.Renglones.Single().CantidadRecibida);
        Assert.Equal(10m, await ExistenciaAsync(idProductoSimple));
    }

    [Fact]
    public async Task LaConfirmacionDeUnaRecepcionEsIdempotente()
    {
        if (!HayBase)
        {
            return;
        }

        var ordenes = CrearOrdenes();
        var recepciones = CrearRecepciones();
        var orden = await EmitirOrdenAsync(ordenes, (idPresentacionCaja, 2m, 100m));
        var solicitud = RecepcionDeOrden(orden, (orden.Renglones.Single().IdRenglon, 2m));

        var idempotencia = new IdempotenciaService(new NpgsqlIdempotenciaRepository(dataSource!));
        var clave = $"{prefijo}CLAVE";

        async Task<ResultadoIdempotente> ConfirmarAsync()
        {
            return await idempotencia.EjecutarAsync(
                clave,
                idUsuario,
                "compras.recepcion",
                solicitud,
                async () =>
                {
                    var interno = await recepciones.ConfirmarAsync(solicitud, idUsuario, false);
                    return (200, JsonSerializer.Serialize(interno.Valor));
                });
        }

        var primera = await ConfirmarAsync();
        var segunda = await ConfirmarAsync();

        Assert.Equal(EstadoIdempotencia.Ejecutada, primera.Estado);
        Assert.Equal(EstadoIdempotencia.Repetida, segunda.Estado);
        Assert.Equal(primera.Respuesta, segunda.Respuesta);

        // Una sola recepción, un solo movimiento y una sola vez el stock.
        Assert.Equal(24m, await ExistenciaAsync(idProductoSimple));
        Assert.Equal(1L, await EscalarAsync<long>(
            $"SELECT count(*) FROM recepcion WHERE id_orden = {orden.IdOrden};"));
    }

    [Fact]
    public async Task LaSobreentregaSeSeparaComoRecepcionDirectaVinculada()
    {
        if (!HayBase)
        {
            return;
        }

        var ordenes = CrearOrdenes();
        var recepciones = CrearRecepciones();
        var orden = await EmitirOrdenAsync(ordenes, (idPresentacionUnidad, 10m, 5m));
        var idRenglon = orden.Renglones.Single().IdRenglon;

        var excedida = await recepciones.ConfirmarAsync(
            RecepcionDeOrden(orden, (idRenglon, 12m)), idUsuario, true);
        Assert.False(excedida.EsExito);
        Assert.Equal(ErroresCompras.SobreEntrega, excedida.Codigo);
        Assert.Equal(0m, await ExistenciaAsync(idProductoSimple));

        var contraOrden = await recepciones.ConfirmarAsync(
            RecepcionDeOrden(orden, (idRenglon, 10m)), idUsuario, false);
        Assert.True(contraOrden.EsExito);

        var excedente = await recepciones.ConfirmarAsync(
            new SolicitudRecepcion(
                null, idProveedor, idDeposito, "R-9001", null, true,
                "Excedente de la entrega contra orden", null,
                new[]
                {
                    new SolicitudRenglonRecepcion(
                        null, idProductoSimple, idPresentacionUnidad, 2m, 0m, 5m, null)
                })
            {
                IdRecepcionOrigen = contraOrden.Valor!.Recepcion.IdRecepcion
            },
            idUsuario,
            true);

        Assert.True(excedente.EsExito);
        Assert.True(excedente.Valor!.Recepcion.EsDirecta);
        Assert.Equal(contraOrden.Valor.Recepcion.IdRecepcion, excedente.Valor.Recepcion.IdRecepcionOrigen);
        Assert.Null(excedente.Valor.Recepcion.IdOrden);

        // La orden solo cuenta lo suyo; el excedente vive aparte y suma stock.
        var final = (await ordenes.ObtenerAsync(orden.IdOrden))!;
        Assert.Equal(10m, final.Renglones.Single().CantidadRecibida);
        Assert.Equal(12m, await ExistenciaAsync(idProductoSimple));
    }

    [Fact]
    public async Task UnaRecepcionDirectaSinAutorizacionSeRechaza()
    {
        if (!HayBase)
        {
            return;
        }

        var directa = await CrearRecepciones().ConfirmarAsync(
            new SolicitudRecepcion(
                null, idProveedor, idDeposito, null, null, true, "Sin orden previa", null,
                new[]
                {
                    new SolicitudRenglonRecepcion(null, idProductoSimple, idPresentacionUnidad, 1m, 0m, 5m, null)
                }),
            idUsuario,
            autorizaExcepcion: false);

        Assert.False(directa.EsExito);
        Assert.Equal(ErroresCompras.FueraDeAlcance, directa.Codigo);
        Assert.Equal(0m, await ExistenciaAsync(idProductoSimple));
    }

    [Fact]
    public async Task ElCostoRealDivergenteExigeMotivoYConservaElOrdenado()
    {
        if (!HayBase)
        {
            return;
        }

        var ordenes = CrearOrdenes();
        var recepciones = CrearRecepciones();
        var orden = await EmitirOrdenAsync(ordenes, (idPresentacionCaja, 2m, 100m));
        var idRenglon = orden.Renglones.Single().IdRenglon;

        var sinAutorizacion = await recepciones.ConfirmarAsync(
            new SolicitudRecepcion(
                orden.IdOrden, null, idDeposito, null, null, false, null, null,
                new[]
                {
                    new SolicitudRenglonRecepcion(
                        idRenglon, idProductoSimple, idPresentacionCaja, 2m, 0m, 135.75m, "Aumento del proveedor")
                }),
            idUsuario,
            autorizaExcepcion: false);

        Assert.False(sinAutorizacion.EsExito);
        Assert.Equal(ErroresCompras.FueraDeAlcance, sinAutorizacion.Codigo);

        var autorizada = await recepciones.ConfirmarAsync(
            new SolicitudRecepcion(
                orden.IdOrden, null, idDeposito, null, null, false, null, null,
                new[]
                {
                    new SolicitudRenglonRecepcion(
                        idRenglon, idProductoSimple, idPresentacionCaja, 2m, 1m, 135.75m, "Aumento del proveedor")
                }),
            idUsuario,
            autorizaExcepcion: true);

        Assert.True(autorizada.EsExito);

        var renglonRecibido = autorizada.Valor!.Recepcion.Renglones.Single();
        Assert.Equal(135.75m, renglonRecibido.CostoUnitarioReal);
        Assert.Equal("Aumento del proveedor", renglonRecibido.MotivoDiferencia);

        // Lo rechazado queda registrado y no aumenta el inventario.
        Assert.Equal(1m, renglonRecibido.CantidadRechazada);
        Assert.Equal(24m, await ExistenciaAsync(idProductoSimple));

        // El costo ordenado sigue siendo el de la orden.
        Assert.Equal(100m, (await ordenes.ObtenerAsync(orden.IdOrden))!.Renglones.Single().CostoUnitario);
    }

    [Fact]
    public async Task RecibirEnUnDepositoDeOtraSucursalSeRechaza()
    {
        if (!HayBase)
        {
            return;
        }

        var orden = await EmitirOrdenAsync(CrearOrdenes(), (idPresentacionCaja, 1m, 10m));

        var recepcion = await CrearRecepciones().ConfirmarAsync(
            new SolicitudRecepcion(
                orden.IdOrden, null, idDepositoAjeno, null, null, false, null, null,
                new[]
                {
                    new SolicitudRenglonRecepcion(
                        orden.Renglones.Single().IdRenglon, idProductoSimple, idPresentacionCaja, 1m, 0m, null, null)
                }),
            idUsuario,
            false);

        Assert.False(recepcion.EsExito);
        Assert.Equal(ErroresCompras.FueraDeAlcance, recepcion.Codigo);
        Assert.Contains("orden", recepcion.Mensaje!, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0m, await ExistenciaAsync(idProductoSimple, idDepositoAjeno));
    }

    [Fact]
    public async Task ElMovimientoQuedaVinculadoALaRecepcionYALaOrden()
    {
        if (!HayBase)
        {
            return;
        }

        var orden = await EmitirOrdenAsync(CrearOrdenes(), (idPresentacionCaja, 1m, 10m));
        var recepcion = await CrearRecepciones().ConfirmarAsync(
            RecepcionDeOrden(orden, (orden.Renglones.Single().IdRenglon, 1m)), idUsuario, false);

        Assert.True(recepcion.EsExito);

        var idMovimiento = recepcion.Valor!.Recepcion.Renglones.Single().IdMovimiento;
        Assert.NotNull(idMovimiento);

        await using var comando = dataSource!.CreateCommand("""
            SELECT tipo, tipo_referencia, id_referencia, observacion, id_presentacion,
                   cantidad_original, factor_aplicado
            FROM movimiento_inventario WHERE id_movimiento = @id;
            """);
        comando.Parameters.AddWithValue("id", idMovimiento!.Value);

        await using var lector = await comando.ExecuteReaderAsync();
        Assert.True(await lector.ReadAsync());
        Assert.Equal(TiposMovimiento.Ingreso, lector.GetString(0));
        Assert.Equal("RECEPCION", lector.GetString(1));
        Assert.Equal(recepcion.Valor.Recepcion.Numero, lector.GetString(2));
        Assert.Contains(orden.Numero, lector.GetString(3));
        Assert.Equal(idPresentacionCaja, lector.GetInt32(4));
        Assert.Equal(1m, lector.GetDecimal(5));
        Assert.Equal(12m, lector.GetDecimal(6));
    }

    [Fact]
    public async Task UnRemitoRepetidoDelMismoProveedorSeAdvierteSinImpedirLaCarga()
    {
        if (!HayBase)
        {
            return;
        }

        var ordenes = CrearOrdenes();
        var recepciones = CrearRecepciones();
        var orden = await EmitirOrdenAsync(ordenes, (idPresentacionUnidad, 4m, 5m));
        var idRenglon = orden.Renglones.Single().IdRenglon;

        var primera = await recepciones.ConfirmarAsync(
            RecepcionDeOrden(orden, (idRenglon, 2m)) with { NumeroRemito = "R-5000" }, idUsuario, false);
        Assert.True(primera.EsExito);
        Assert.Empty(primera.Valor!.RemitosPrevios);

        var repetida = await recepciones.ConfirmarAsync(
            RecepcionDeOrden(orden, (idRenglon, 2m)) with { NumeroRemito = "R-5000" }, idUsuario, false);

        Assert.True(repetida.EsExito);
        Assert.Equal(primera.Valor.Recepcion.IdRecepcion, Assert.Single(repetida.Valor!.RemitosPrevios));
    }

    // ------------------------------------------------------------------ andamiaje

    private ProveedorService CrearProveedores()
    {
        return new ProveedorService(
            new NpgsqlProveedorRepository(dataSource!),
            new NpgsqlProductoRepository(dataSource!),
            new NpgsqlPresentacionRepository(dataSource!));
    }

    private OrdenCompraService CrearOrdenes()
    {
        return new OrdenCompraService(
            new NpgsqlOrdenCompraRepository(dataSource!),
            new NpgsqlProveedorRepository(dataSource!),
            new NpgsqlAdministracionRepository(dataSource!),
            new NpgsqlProductoRepository(dataSource!),
            new NpgsqlPresentacionRepository(dataSource!));
    }

    private NpgsqlRecepcionRepository CrearRepositorioRecepciones()
    {
        return new NpgsqlRecepcionRepository(dataSource!, new NpgsqlInventarioRepository(dataSource!));
    }

    private RecepcionService CrearRecepciones()
    {
        return new RecepcionService(
            CrearRepositorioRecepciones(),
            new NpgsqlOrdenCompraRepository(dataSource!),
            new NpgsqlProveedorRepository(dataSource!),
            new NpgsqlAdministracionRepository(dataSource!),
            new NpgsqlProductoRepository(dataSource!),
            new NpgsqlPresentacionRepository(dataSource!),
            new NpgsqlUnidadRepository(dataSource!));
    }

    private async Task<OrdenCompra> CrearOrdenAsync(
        OrdenCompraService ordenes,
        params (int IdPresentacion, decimal Cantidad, decimal Costo)[] renglones)
    {
        var creacion = await ordenes.CrearAsync(
            new SolicitudOrdenCompra(
                idProveedor,
                idSucursal,
                null,
                null,
                renglones
                    .Select(r => new SolicitudRenglonOrden(
                        r.IdPresentacion == idPresentacionBolsa || r.IdPresentacion == idPresentacionSuelta
                            ? idProductoGranel
                            : idProductoSimple,
                        r.IdPresentacion,
                        r.Cantidad,
                        r.Costo))
                    .ToArray()),
            idUsuario);

        Assert.True(creacion.EsExito, creacion.Mensaje);
        return creacion.Valor!;
    }

    private async Task<OrdenCompra> EmitirOrdenAsync(
        OrdenCompraService ordenes,
        params (int IdPresentacion, decimal Cantidad, decimal Costo)[] renglones)
    {
        var borrador = await CrearOrdenAsync(ordenes, renglones);
        var emitida = await ordenes.EmitirAsync(borrador.IdOrden, idUsuario);

        Assert.True(emitida.EsExito, emitida.Mensaje);
        return emitida.Valor!;
    }

    private SolicitudRecepcion RecepcionDeOrden(
        OrdenCompra orden,
        params (int IdRenglon, decimal Cantidad)[] renglones)
    {
        return new SolicitudRecepcion(
            orden.IdOrden,
            null,
            idDeposito,
            null,
            null,
            false,
            null,
            null,
            renglones
                .Select(r =>
                {
                    var origen = orden.Renglones.First(o => o.IdRenglon == r.IdRenglon);
                    return new SolicitudRenglonRecepcion(
                        r.IdRenglon, origen.IdProducto, origen.IdPresentacion, r.Cantidad, 0m, null, null);
                })
                .ToArray());
    }

    /// <summary>
    /// Arma un renglón resuelto sin pasar por el servicio, para poder llevar al
    /// repositorio un movimiento que el servicio nunca dejaría pasar.
    /// </summary>
    private MovimientoRecepcion Preparar(
        RenglonOrden origen,
        decimal cantidad,
        string tipoFisico,
        decimal factor,
        bool contenedor)
    {
        return new MovimientoRecepcion(
            new SolicitudRenglonRecepcion(
                origen.IdRenglon, origen.IdProducto, origen.IdPresentacion, cantidad, 0m, null, null),
            new SolicitudMovimiento(
                origen.IdProducto,
                idDeposito,
                TiposMovimiento.Ingreso,
                cantidad * factor,
                origen.IdPresentacion,
                cantidad,
                factor,
                null,
                null,
                null,
                null,
                DateTimeOffset.UtcNow,
                idUsuario),
            new EfectoComposicion(tipoFisico, origen.IdPresentacion, factor, cantidad, contenedor, false));
    }

    private async Task<int> CrearPresentacionAsync(
        int idProducto,
        string sufijo,
        string nombre,
        decimal factor,
        string unidad,
        bool esBase = false,
        bool contenedor = false)
    {
        return await EscalarAsync<int>($"""
            INSERT INTO presentacion (
                id_producto, sku, nombre, cantidad_contenida, id_unidad_contenida,
                factor_base, habilitada_compra, es_base, contenedor_reposicion)
            SELECT {idProducto}, '{prefijo}{sufijo}', '{nombre}', {factor.ToString(System.Globalization.CultureInfo.InvariantCulture)},
                   u.id_unidad, {factor.ToString(System.Globalization.CultureInfo.InvariantCulture)}, TRUE,
                   {(esBase ? "TRUE" : "FALSE")}, {(contenedor ? "TRUE" : "FALSE")}
            FROM unidad_medida u WHERE u.codigo = '{unidad}'
            RETURNING id_presentacion;
            """);
    }

    private async Task<decimal> ExistenciaAsync(int idProducto, int? idDepositoConsultado = null)
    {
        return await EscalarAsync<decimal>($"""
            SELECT COALESCE((SELECT cantidad FROM existencia
                             WHERE id_producto = {idProducto}
                               AND id_deposito = {idDepositoConsultado ?? idDeposito}), 0);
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
