using Distribuidora.Backend.Catalogo;
using Distribuidora.Backend.Inventario;
using Distribuidora.Backend.Produccion;
using Npgsql;
using Xunit;

namespace Distribuidora.Backend.Tests;

/// <summary>
/// Órdenes de producción contra PostgreSQL real.
///
/// Lo que importa vive en el motor: la reserva de insumos con bloqueo de
/// existencia, la atomicidad de reservar todos o ninguno, y sobre todo que la
/// reserva de producción entre en la misma fórmula de disponibilidad que la de
/// un pedido -- que es lo que hace que un egreso de US012 respete el insumo
/// comprometido sin que nadie lo haya programado para eso.
/// </summary>
public sealed class OrdenesProduccionIntegracionTests : IAsyncLifetime
{
    private const string VariableConexion = "DISTRIBUIDORA_TEST_CONNECTION";

    private readonly string prefijo = $"OP{Guid.NewGuid():N}"[..10].ToUpperInvariant();
    private NpgsqlDataSource? dataSource;

    private ProduccionService produccion = null!;
    private RecetaService recetas = null!;
    private InventarioService inventario = null!;

    private int idUsuario;
    private int idCategoria;
    private int idSucursal;
    private int idDeposito;
    private int idDepositoAjeno;
    private int idSucursalAjena;

    private int idFacturas;
    private int idHarina;
    private int idManteca;

    private int idVersion;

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
        var productos = new NpgsqlProductoRepository(dataSource);
        var unidades = new NpgsqlUnidadRepository(dataSource);
        var recetaRepositorio = new NpgsqlRecetaRepository(dataSource);

        inventario = new InventarioService(
            inventarioRepositorio,
            new NpgsqlAdministracionRepository(dataSource),
            productos,
            new NpgsqlPresentacionRepository(dataSource),
            unidades);

        recetas = new RecetaService(recetaRepositorio, productos, unidades);
        produccion = new ProduccionService(
            new NpgsqlOrdenProduccionRepository(dataSource),
            recetaRepositorio,
            productos,
            unidades);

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

        idSucursal = await EscalarAsync<int>(
            $"INSERT INTO sucursal (codigo, nombre) VALUES ('{prefijo}S', 'Sucursal') RETURNING id_sucursal;");
        idSucursalAjena = await EscalarAsync<int>(
            $"INSERT INTO sucursal (codigo, nombre) VALUES ('{prefijo}SA', 'Ajena') RETURNING id_sucursal;");

        idDeposito = await EscalarAsync<int>($"""
            INSERT INTO deposito (id_sucursal, codigo, nombre)
            VALUES ({idSucursal}, '{prefijo}D', 'Deposito') RETURNING id_deposito;
            """);
        idDepositoAjeno = await EscalarAsync<int>($"""
            INSERT INTO deposito (id_sucursal, codigo, nombre)
            VALUES ({idSucursalAjena}, '{prefijo}DA', 'Ajeno') RETURNING id_deposito;
            """);

        await EjecutarAsync($"""
            INSERT INTO usuario_sucursal (id_usuario, id_sucursal, es_predeterminada)
            VALUES ({idUsuario}, {idSucursal}, TRUE);
            """);

        idFacturas = await CrearProductoAsync("FAC", "UNIDAD", elaborable: true);
        idHarina = await CrearProductoAsync("HAR", "KILOGRAMO", elaborable: false);
        idManteca = await CrearProductoAsync("MAN", "KILOGRAMO", elaborable: false);

        // Un lote rinde 12 facturas con 1 kg de harina y 0,300 de manteca.
        idVersion = (await recetas.CrearVersionAsync(
            idFacturas,
            new SolicitudVersion(12m, 12m, 6m, new[]
            {
                new SolicitudInsumo(idHarina, 1.000m),
                new SolicitudInsumo(idManteca, 0.300m),
            }),
            idUsuario)).Valor;

        await recetas.ActivarAsync(idVersion);
    }

    public async Task DisposeAsync()
    {
        if (dataSource is null)
        {
            return;
        }

        await EjecutarAsync($"""
            DELETE FROM reserva WHERE id_orden_produccion IN (
                SELECT id_orden FROM orden_produccion WHERE numero IN (
                    SELECT o.numero FROM orden_produccion o
                    JOIN producto p ON p.id_producto = o.id_producto
                    WHERE p.codigo LIKE '{prefijo}%'));
            DELETE FROM orden_produccion_insumo WHERE id_orden IN (
                SELECT o.id_orden FROM orden_produccion o
                JOIN producto p ON p.id_producto = o.id_producto
                WHERE p.codigo LIKE '{prefijo}%');
            DELETE FROM orden_produccion WHERE id_producto IN (
                SELECT id_producto FROM producto WHERE codigo LIKE '{prefijo}%');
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

    [Fact]
    public async Task CrearEscalaLaRecetaYCongelaLasCantidades()
    {
        if (!HayBase)
        {
            return;
        }

        var idOrden = await CrearOrdenAsync(24m);

        var orden = (await produccion.ObtenerAsync(idOrden)).Valor!.Orden;

        Assert.Equal(EstadosOrden.Borrador, orden.Estado);
        Assert.StartsWith("OP-", orden.Numero, StringComparison.Ordinal);
        Assert.Equal(idVersion, orden.IdRecetaVersion);

        // Dos lotes: el doble de cada insumo.
        Assert.Equal(2.000m, orden.Insumos.Single(i => i.IdProducto == idHarina).CantidadPlanificada);
        Assert.Equal(0.600m, orden.Insumos.Single(i => i.IdProducto == idManteca).CantidadPlanificada);

        // Un borrador no promete nada.
        Assert.Equal(0, await ReservasActivasAsync(idOrden));
    }

    [Fact]
    public async Task UnaCantidadFueraDelIncrementoNoCreaOrden()
    {
        if (!HayBase)
        {
            return;
        }

        var creacion = await produccion.CrearAsync(
            idFacturas, idSucursal, idDeposito, 15m, idUsuario);

        Assert.False(creacion.EsExito);
        Assert.Equal(ErroresProduccion.EscalaInvalida, creacion.Codigo);
    }

    [Fact]
    public async Task UnDepositoDeOtraSucursalNoCreaOrden()
    {
        if (!HayBase)
        {
            return;
        }

        var creacion = await produccion.CrearAsync(
            idFacturas, idSucursal, idDepositoAjeno, 12m, idUsuario);

        Assert.False(creacion.EsExito);
        Assert.Equal(ErroresProduccion.DatosInvalidos, creacion.Codigo);
    }

    [Fact]
    public async Task AprobarReservaTodosLosInsumosSinMoverExistencia()
    {
        if (!HayBase)
        {
            return;
        }

        await ExistenciaAsync(idHarina, 10m);
        await ExistenciaAsync(idManteca, 5m);

        var idOrden = await CrearOrdenAsync(12m);

        var (resultado, faltantes) = await produccion.AprobarAsync(idOrden, idUsuario);

        Assert.True(resultado.EsExito, resultado.Mensaje);
        Assert.Empty(faltantes);

        var orden = (await produccion.ObtenerAsync(idOrden)).Valor!.Orden;
        Assert.Equal(EstadosOrden.Aprobada, orden.Estado);

        // La existencia física no cambió: reservar es prometer, no mover.
        Assert.Equal(10m, await ExistenciaDeAsync(idHarina));
        Assert.Equal(5m, await ExistenciaDeAsync(idManteca));

        Assert.Equal(2, await ReservasActivasAsync(idOrden));
        Assert.Equal(1.000m, await ReservadoDeAsync(idHarina));
    }

    [Fact]
    public async Task SiFaltaUnSoloInsumoNoSeReservaNinguno()
    {
        if (!HayBase)
        {
            return;
        }

        await ExistenciaAsync(idHarina, 10m);
        await ExistenciaAsync(idManteca, 0.100m);

        var idOrden = await CrearOrdenAsync(12m);

        var (resultado, faltantes) = await produccion.AprobarAsync(idOrden, idUsuario);

        Assert.False(resultado.EsExito);
        Assert.Equal(ErroresProduccion.StockInsuficiente, resultado.Codigo);

        var faltante = Assert.Single(faltantes);
        Assert.Equal(idManteca, faltante.IdProducto);
        Assert.Equal(0.300m, faltante.Requerido);
        Assert.Equal(0.100m, faltante.Disponible);

        // Ni siquiera la harina, que alcanzaba de sobra.
        Assert.Equal(0, await ReservasActivasAsync(idOrden));
        Assert.Equal(0m, await ReservadoDeAsync(idHarina));

        var orden = (await produccion.ObtenerAsync(idOrden)).Valor!.Orden;
        Assert.Equal(EstadosOrden.Borrador, orden.Estado);
    }

    [Fact]
    public async Task UnaOrdenAprobadaNoSeApruebaDeNuevo()
    {
        if (!HayBase)
        {
            return;
        }

        await ExistenciaAsync(idHarina, 10m);
        await ExistenciaAsync(idManteca, 5m);

        var idOrden = await CrearOrdenAsync(12m);
        Assert.True((await produccion.AprobarAsync(idOrden, idUsuario)).Resultado.EsExito);

        var repetida = await produccion.AprobarAsync(idOrden, idUsuario);

        Assert.False(repetida.Resultado.EsExito);
        Assert.Equal(ErroresProduccion.TransicionInvalida, repetida.Resultado.Codigo);

        // Y no duplicó reservas.
        Assert.Equal(2, await ReservasActivasAsync(idOrden));
    }

    /// <summary>
    /// La garantía que hace que ampliar la tabla `reserva` valga la pena: la
    /// reserva de producción entra en la misma fórmula de disponibilidad, así que
    /// un egreso de US012 la respeta sin que nadie lo haya programado para eso.
    /// </summary>
    [Fact]
    public async Task UnEgresoNoSeLlevaElInsumoReservadoPorUnaOrden()
    {
        if (!HayBase)
        {
            return;
        }

        await ExistenciaAsync(idHarina, 1.200m);
        await ExistenciaAsync(idManteca, 5m);

        var idOrden = await CrearOrdenAsync(12m);
        Assert.True((await produccion.AprobarAsync(idOrden, idUsuario)).Resultado.EsExito);

        // Queda 0,200 disponible de harina: el resto está comprometido.
        var egreso = await inventario.EgresarAsync(
            new SolicitudOperacion(idHarina, idDeposito, 0.500m, null, null, null, null),
            idUsuario);

        Assert.False(egreso.EsExito);
        Assert.Equal(ErroresInventario.StockReservado, egreso.Codigo);

        // Lo disponible sí se puede sacar.
        var permitido = await inventario.EgresarAsync(
            new SolicitudOperacion(idHarina, idDeposito, 0.200m, null, null, null, null),
            idUsuario);

        Assert.True(permitido.EsExito, permitido.Mensaje);
    }

    [Fact]
    public async Task CancelarLiberaLasReservasYDevuelveLoDisponible()
    {
        if (!HayBase)
        {
            return;
        }

        await ExistenciaAsync(idHarina, 10m);
        await ExistenciaAsync(idManteca, 5m);

        var idOrden = await CrearOrdenAsync(12m);
        Assert.True((await produccion.AprobarAsync(idOrden, idUsuario)).Resultado.EsExito);

        var cancelacion = await produccion.CancelarAsync(
            idOrden, "Se suspendió el turno de obrador", idUsuario);

        Assert.True(cancelacion.EsExito, cancelacion.Mensaje);

        var orden = (await produccion.ObtenerAsync(idOrden)).Valor!.Orden;
        Assert.Equal(EstadosOrden.Cancelada, orden.Estado);
        Assert.Equal("Se suspendió el turno de obrador", orden.Motivo);

        Assert.Equal(0, await ReservasActivasAsync(idOrden));
        Assert.Equal(0m, await ReservadoDeAsync(idHarina));

        // Liberar no devuelve mercadería: la existencia nunca se movió.
        Assert.Equal(10m, await ExistenciaDeAsync(idHarina));
    }

    [Fact]
    public async Task CancelarExigeMotivo()
    {
        if (!HayBase)
        {
            return;
        }

        var idOrden = await CrearOrdenAsync(12m);

        var cancelacion = await produccion.CancelarAsync(idOrden, "   ", idUsuario);

        Assert.False(cancelacion.EsExito);
        Assert.Equal(ErroresProduccion.DatosInvalidos, cancelacion.Codigo);
    }

    /// <summary>
    /// Dos órdenes que compiten por el último insumo: una reserva y la otra
    /// recibe el rechazo. Sin el bloqueo de la existencia, las dos verían la
    /// disponibilidad anterior a la otra y las dos pasarían.
    /// </summary>
    [Fact]
    public async Task DosOrdenesSimultaneasNoSeLlevanElMismoInsumo()
    {
        if (!HayBase)
        {
            return;
        }

        await ExistenciaAsync(idHarina, 1.000m);
        await ExistenciaAsync(idManteca, 5m);

        var primera = await CrearOrdenAsync(12m);
        var segunda = await CrearOrdenAsync(12m);

        var resultados = await Task.WhenAll(
            produccion.AprobarAsync(primera, idUsuario),
            produccion.AprobarAsync(segunda, idUsuario));

        Assert.Equal(1, resultados.Count(r => r.Resultado.EsExito));

        var rechazada = resultados.Single(r => !r.Resultado.EsExito);
        Assert.Equal(ErroresProduccion.StockInsuficiente, rechazada.Resultado.Codigo);

        // Y lo reservado nunca supera lo que hay.
        Assert.Equal(1.000m, await ReservadoDeAsync(idHarina));
    }

    [Fact]
    public async Task LaOrdenMuestraLaDisponibilidadDeCadaInsumo()
    {
        if (!HayBase)
        {
            return;
        }

        await ExistenciaAsync(idHarina, 10m);
        await ExistenciaAsync(idManteca, 0.100m);

        var idOrden = await CrearOrdenAsync(12m);

        var vista = (await produccion.ObtenerAsync(idOrden)).Valor!;

        Assert.False(vista.AlcanzaTodo);
        Assert.True(vista.Insumos.Single(i => i.IdProducto == idHarina).Alcanza);
        Assert.False(vista.Insumos.Single(i => i.IdProducto == idManteca).Alcanza);
        Assert.Equal(0.100m, vista.Insumos.Single(i => i.IdProducto == idManteca).CantidadDisponible);
    }

    [Fact]
    public async Task LaBandejaFiltraPorDepositoYEstado()
    {
        if (!HayBase)
        {
            return;
        }

        await ExistenciaAsync(idHarina, 10m);
        await ExistenciaAsync(idManteca, 5m);

        var borrador = await CrearOrdenAsync(12m);
        var aprobada = await CrearOrdenAsync(12m);
        Assert.True((await produccion.AprobarAsync(aprobada, idUsuario)).Resultado.EsExito);

        var pendientes = await produccion.BuscarAsync(
            idDeposito, new[] { EstadosOrden.Borrador, EstadosOrden.Aprobada });

        var encontradas = pendientes.Select(o => o.IdOrden).ToArray();
        Assert.Contains(borrador, encontradas);
        Assert.Contains(aprobada, encontradas);

        var soloAprobadas = await produccion.BuscarAsync(
            idDeposito, new[] { EstadosOrden.Aprobada });

        Assert.DoesNotContain(borrador, soloAprobadas.Select(o => o.IdOrden));
    }

    // ------------------------------------------------------------ auxiliares

    private async Task<int> CrearOrdenAsync(decimal cantidad)
    {
        var creacion = await produccion.CrearAsync(
            idFacturas, idSucursal, idDeposito, cantidad, idUsuario);

        Assert.True(creacion.EsExito, creacion.Mensaje);
        return creacion.Valor;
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

    private Task EjecutarAsync(string sql)
    {
        return EjecutarInternoAsync(sql);
    }

    private Task ExistenciaAsync(int idProducto, decimal cantidad)
    {
        return EjecutarInternoAsync($"""
            INSERT INTO existencia (id_producto, id_deposito, cantidad)
            VALUES ({idProducto}, {idDeposito}, {cantidad.ToString(
                System.Globalization.CultureInfo.InvariantCulture)})
            ON CONFLICT (id_producto, id_deposito) DO UPDATE SET cantidad = EXCLUDED.cantidad;
            """);
    }

    private Task<decimal> ExistenciaDeAsync(int idProducto)
    {
        return EscalarAsync<decimal>($"""
            SELECT cantidad FROM existencia
            WHERE id_producto = {idProducto} AND id_deposito = {idDeposito};
            """);
    }

    private Task<decimal> ReservadoDeAsync(int idProducto)
    {
        return EscalarAsync<decimal>($"""
            SELECT COALESCE(SUM(cantidad_base), 0) FROM reserva
            WHERE id_producto = {idProducto} AND id_deposito = {idDeposito}
              AND estado = 'ACTIVA';
            """);
    }

    private async Task<int> ReservasActivasAsync(int idOrden)
    {
        return (int)await EscalarAsync<long>($"""
            SELECT COUNT(*) FROM reserva
            WHERE id_orden_produccion = {idOrden} AND estado = 'ACTIVA';
            """);
    }

    private async Task<T> EscalarAsync<T>(string sql)
    {
        await using var command = dataSource!.CreateCommand(sql);
        return (T)(await command.ExecuteScalarAsync())!;
    }

    private async Task EjecutarInternoAsync(string sql)
    {
        await using var command = dataSource!.CreateCommand(sql);
        await command.ExecuteNonQueryAsync();
    }
}
