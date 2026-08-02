using Distribuidora.Backend.Catalogo;
using Distribuidora.Backend.Inventario;
using Npgsql;
using Xunit;

namespace Distribuidora.Backend.Tests;

/// <summary>
/// Inventario contra PostgreSQL real. Cada prueba crea su propia sucursal,
/// depósitos, producto y usuario con un prefijo propio, y los borra al terminar.
/// </summary>
public sealed class InventarioIntegracionTests : IAsyncLifetime
{
    private const string VariableConexion = "DISTRIBUIDORA_TEST_CONNECTION";

    private readonly string prefijo = $"IV{Guid.NewGuid():N}"[..10].ToUpperInvariant();
    private NpgsqlDataSource? dataSource;

    private int idUsuario;
    private int idSucursal;
    private int idSucursalAjena;
    private int idDepositoOrigen;
    private int idDepositoDestino;
    private int idDepositoAjeno;
    private int idProducto;
    private int idPresentacionPack;
    private int idMotivo;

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
                INSERT INTO roles (codigo, nombre) VALUES ('{prefijo}R', 'Rol inventario') RETURNING id_rol)
            INSERT INTO usuarios (id_rol, email, nombre_usuario, password_hash)
            SELECT rol.id_rol, '{prefijo.ToLowerInvariant()}@prueba.local', '{prefijo}U', 'x' FROM rol
            RETURNING id_usuario;
            """);

        idSucursal = await EscalarAsync<int>(
            $"INSERT INTO sucursal (codigo, nombre) VALUES ('{prefijo}S1', 'Sucursal prueba') RETURNING id_sucursal;");
        idSucursalAjena = await EscalarAsync<int>(
            $"INSERT INTO sucursal (codigo, nombre) VALUES ('{prefijo}S2', 'Sucursal ajena') RETURNING id_sucursal;");

        idDepositoOrigen = await EscalarAsync<int>(
            $"INSERT INTO deposito (id_sucursal, codigo, nombre) VALUES ({idSucursal}, '{prefijo}D1', 'Origen') RETURNING id_deposito;");
        idDepositoDestino = await EscalarAsync<int>(
            $"INSERT INTO deposito (id_sucursal, codigo, nombre) VALUES ({idSucursal}, '{prefijo}D2', 'Destino') RETURNING id_deposito;");
        idDepositoAjeno = await EscalarAsync<int>(
            $"INSERT INTO deposito (id_sucursal, codigo, nombre) VALUES ({idSucursalAjena}, '{prefijo}D3', 'Ajeno') RETURNING id_deposito;");

        // El usuario opera solo en la primera sucursal.
        await EjecutarAsync(
            $"INSERT INTO usuario_sucursal (id_usuario, id_sucursal, es_predeterminada) VALUES ({idUsuario}, {idSucursal}, TRUE);");

        var idCategoria = await EscalarAsync<int>(
            $"INSERT INTO categoria (codigo, nombre) VALUES ('{prefijo}C', 'Categoria prueba') RETURNING id_categoria;");

        idProducto = await EscalarAsync<int>($"""
            INSERT INTO producto (codigo, nombre, id_categoria, id_unidad_base, tipo_fisico, vendible, estado)
            SELECT '{prefijo}P', 'Producto inventario', {idCategoria}, u.id_unidad, 'SIMPLE', TRUE, 'ACTIVO'
            FROM unidad_medida u WHERE u.codigo = 'UNIDAD'
            RETURNING id_producto;
            """);

        idPresentacionPack = await EscalarAsync<int>($"""
            INSERT INTO presentacion (id_producto, sku, nombre, cantidad_contenida, id_unidad_contenida,
                                      factor_base, habilitada_compra)
            SELECT {idProducto}, '{prefijo}PACK', 'Pack x6', 6, u.id_unidad, 6, TRUE
            FROM unidad_medida u WHERE u.codigo = 'UNIDAD'
            RETURNING id_presentacion;
            """);

        idMotivo = await EscalarAsync<int>(
            "SELECT id_motivo FROM motivo_ajuste WHERE codigo = 'CONTEO_FISICO';");
    }

    public async Task DisposeAsync()
    {
        if (dataSource is null)
        {
            return;
        }

        await EjecutarAsync($"""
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

    private SolicitudOperacion Operacion(decimal cantidad, int? idPresentacion = null, int? deposito = null)
    {
        return new SolicitudOperacion(
            idProducto,
            deposito ?? idDepositoOrigen,
            cantidad,
            idPresentacion,
            null,
            null,
            null);
    }

    [Fact]
    public async Task ElIngresoSumaYElEgresoRestaSobreElMismoDeposito()
    {
        if (!HayBase)
        {
            return;
        }

        var servicio = CrearServicio();

        var ingreso = await servicio.IngresarAsync(Operacion(10m), idUsuario);
        Assert.True(ingreso.EsExito);
        Assert.Equal(10m, ingreso.Valor!.SaldoResultante);

        var egreso = await servicio.EgresarAsync(Operacion(4m), idUsuario);
        Assert.True(egreso.EsExito);
        Assert.Equal(6m, egreso.Valor!.SaldoResultante);

        var existencias = await servicio.ListarExistenciasAsync(idDepositoOrigen, idProducto);
        Assert.Equal(6m, Assert.Single(existencias).Cantidad);
    }

    [Fact]
    public async Task UnEgresoMayorQueLaExistenciaSeRechazaSinDejarMovimiento()
    {
        if (!HayBase)
        {
            return;
        }

        var servicio = CrearServicio();
        await servicio.IngresarAsync(Operacion(3m), idUsuario);

        var egreso = await servicio.EgresarAsync(Operacion(5m), idUsuario);

        Assert.False(egreso.EsExito);
        Assert.Equal(ErroresInventario.StockInsuficiente, egreso.Codigo);

        var movimientos = await servicio.ListarMovimientosAsync(idProducto, idDepositoOrigen, 100);
        Assert.Single(movimientos);
        Assert.Equal(3m, (await servicio.ListarExistenciasAsync(idDepositoOrigen, idProducto)).Single().Cantidad);
    }

    [Fact]
    public async Task UnaCantidadEnPresentacionSeConvierteYConservaLoInformado()
    {
        if (!HayBase)
        {
            return;
        }

        var servicio = CrearServicio();

        var ingreso = await servicio.IngresarAsync(Operacion(2m, idPresentacionPack), idUsuario);

        Assert.True(ingreso.EsExito);
        Assert.Equal(12m, ingreso.Valor!.SaldoResultante);

        var movimiento = (await servicio.ListarMovimientosAsync(idProducto, idDepositoOrigen, 1)).Single();
        Assert.Equal(12m, movimiento.CantidadBase);
        Assert.Equal(2m, movimiento.CantidadOriginal);
        Assert.Equal(6m, movimiento.FactorAplicado);
        Assert.Equal(idPresentacionPack, movimiento.IdPresentacion);
    }

    [Fact]
    public async Task ElAjusteRegistraLaDiferenciaContraElSaldoTeorico()
    {
        if (!HayBase)
        {
            return;
        }

        var servicio = CrearServicio();
        await servicio.IngresarAsync(Operacion(10m), idUsuario);

        var ajuste = await servicio.AjustarAsync(
            new SolicitudOperacion(idProducto, idDepositoOrigen, 7m, null, idMotivo, "Conteo", null),
            idUsuario);

        Assert.True(ajuste.EsExito);
        Assert.Equal(7m, ajuste.Valor!.SaldoResultante);

        var movimiento = (await servicio.ListarMovimientosAsync(idProducto, idDepositoOrigen, 1)).Single();
        Assert.Equal(TiposMovimiento.Ajuste, movimiento.Tipo);
        Assert.Equal(-3m, movimiento.CantidadBase);
    }

    [Fact]
    public async Task UnAjusteSinDiferenciaNoGeneraMovimientoVacio()
    {
        if (!HayBase)
        {
            return;
        }

        var servicio = CrearServicio();
        await servicio.IngresarAsync(Operacion(5m), idUsuario);

        var ajuste = await servicio.AjustarAsync(
            new SolicitudOperacion(idProducto, idDepositoOrigen, 5m, null, idMotivo, null, null),
            idUsuario);

        Assert.False(ajuste.EsExito);
        Assert.Equal(ErroresInventario.SinDiferencia, ajuste.Codigo);
        Assert.Single(await servicio.ListarMovimientosAsync(idProducto, idDepositoOrigen, 100));
    }

    [Fact]
    public async Task LaTransferenciaMueveEntreDepositosSinCambiarElTotal()
    {
        if (!HayBase)
        {
            return;
        }

        var servicio = CrearServicio();
        await servicio.IngresarAsync(Operacion(10m), idUsuario);

        var transferencia = await servicio.TransferirAsync(Operacion(4m), idDepositoDestino, idUsuario);
        Assert.True(transferencia.EsExito);

        var existencias = await servicio.ListarExistenciasAsync(null, idProducto);
        Assert.Equal(6m, existencias.Single(e => e.IdDeposito == idDepositoOrigen).Cantidad);
        Assert.Equal(4m, existencias.Single(e => e.IdDeposito == idDepositoDestino).Cantidad);
        Assert.Equal(10m, existencias.Sum(e => e.Cantidad));
    }

    [Fact]
    public async Task UnaTransferenciaSinStockNoDejaNingunoDeLosDosMovimientos()
    {
        if (!HayBase)
        {
            return;
        }

        var servicio = CrearServicio();
        await servicio.IngresarAsync(Operacion(2m), idUsuario);

        var transferencia = await servicio.TransferirAsync(Operacion(5m), idDepositoDestino, idUsuario);

        Assert.False(transferencia.EsExito);
        Assert.Equal(ErroresInventario.StockInsuficiente, transferencia.Codigo);

        // Ni el egreso de origen ni el ingreso de destino quedaron registrados.
        var movimientos = await servicio.ListarMovimientosAsync(idProducto, null, 100);
        Assert.Single(movimientos);
        Assert.DoesNotContain(
            await servicio.ListarExistenciasAsync(idDepositoDestino, idProducto),
            e => e.Cantidad > 0);
    }

    [Fact]
    public async Task LaTransferenciaEntreSucursalesYHaciaElMismoDepositoSeRechaza()
    {
        if (!HayBase)
        {
            return;
        }

        var servicio = CrearServicio();
        await servicio.IngresarAsync(Operacion(10m), idUsuario);

        var mismoDeposito = await servicio.TransferirAsync(Operacion(1m), idDepositoOrigen, idUsuario);
        Assert.Equal(ErroresInventario.TransferenciaInvalida, mismoDeposito.Codigo);

        var otraSucursal = await servicio.TransferirAsync(Operacion(1m), idDepositoAjeno, idUsuario);
        Assert.Equal(ErroresInventario.TransferenciaInvalida, otraSucursal.Codigo);
    }

    [Fact]
    public async Task UnUsuarioFueraDeSuAlcanceNoOperaEsaSucursal()
    {
        if (!HayBase)
        {
            return;
        }

        var servicio = CrearServicio();

        var ingreso = await servicio.IngresarAsync(Operacion(1m, deposito: idDepositoAjeno), idUsuario);

        Assert.False(ingreso.EsExito);
        Assert.Equal(ErroresInventario.FueraDeAlcance, ingreso.Codigo);
    }

    /// <summary>
    /// Prueba central de la historia: veinte egresos simultáneos contra una
    /// existencia de diez.
    ///
    /// Sin el <c>FOR UPDATE</c> del repositorio, varias operaciones leen el
    /// mismo saldo y cada una escribe un valor calculado sobre esa lectura
    /// vieja. El resultado es una actualización perdida: se confirman más
    /// egresos de los que el stock permite y la existencia final no coincide con
    /// la suma de los movimientos. Dos operaciones no bastan para exponerlo
    /// porque cada una hace varias consultas antes de la sección crítica y casi
    /// nunca se solapan ahí; con veinte la contención es real.
    /// </summary>
    [Fact]
    public async Task VeinteEgresosSimultaneosNoConsumenMasQueLaExistencia()
    {
        if (!HayBase)
        {
            return;
        }

        var servicio = CrearServicio();
        await servicio.IngresarAsync(Operacion(10m), idUsuario);

        var egresos = Enumerable
            .Range(0, 20)
            .Select(_ => servicio.EgresarAsync(Operacion(1m), idUsuario))
            .ToArray();

        var resultados = await Task.WhenAll(egresos);
        var confirmados = resultados.Count(r => r.EsExito);

        Assert.True(
            confirmados == 10,
            $"Se confirmaron {confirmados} egresos de 1 sobre una existencia de 10.");

        var existencia = (await servicio.ListarExistenciasAsync(idDepositoOrigen, idProducto)).Single();
        Assert.Equal(0m, existencia.Cantidad);

        // La existencia final tiene que coincidir con la suma de lo registrado:
        // una actualización perdida las separa aunque el conteo parezca correcto.
        await using var comando = dataSource!.CreateCommand("""
            SELECT count(*) FROM movimiento_inventario
            WHERE id_producto = @idProducto AND id_deposito = @idDeposito AND tipo = 'EGRESO';
            """);
        comando.Parameters.AddWithValue("idProducto", idProducto);
        comando.Parameters.AddWithValue("idDeposito", idDepositoOrigen);
        Assert.Equal(10L, Convert.ToInt64(await comando.ExecuteScalarAsync()));
    }

    [Fact]
    public async Task ElSaldoReconstruidoDesdeLosMovimientosCoincideConLaExistencia()
    {
        if (!HayBase)
        {
            return;
        }

        var servicio = CrearServicio();
        await servicio.IngresarAsync(Operacion(10m), idUsuario);
        await servicio.IngresarAsync(Operacion(2m, idPresentacionPack), idUsuario);
        await servicio.EgresarAsync(Operacion(5m), idUsuario);
        await servicio.TransferirAsync(Operacion(3m), idDepositoDestino, idUsuario);
        await servicio.AjustarAsync(
            new SolicitudOperacion(idProducto, idDepositoOrigen, 12m, null, idMotivo, null, null),
            idUsuario);

        await using var comando = dataSource!.CreateCommand("""
            SELECT SUM(
                CASE tipo
                    WHEN 'INGRESO' THEN cantidad_base
                    WHEN 'TRANSFERENCIA_ENTRADA' THEN cantidad_base
                    WHEN 'EGRESO' THEN -cantidad_base
                    WHEN 'TRANSFERENCIA_SALIDA' THEN -cantidad_base
                    ELSE cantidad_base
                END)
            FROM movimiento_inventario
            WHERE id_producto = @idProducto AND id_deposito = @idDeposito;
            """);
        comando.Parameters.AddWithValue("idProducto", idProducto);
        comando.Parameters.AddWithValue("idDeposito", idDepositoOrigen);
        var reconstruido = (decimal)(await comando.ExecuteScalarAsync())!;

        var existencia = (await servicio.ListarExistenciasAsync(idDepositoOrigen, idProducto)).Single();
        Assert.Equal(existencia.Cantidad, reconstruido);
    }

    [Fact]
    public async Task UnProductoInactivoNoAdmiteMovimientosNuevos()
    {
        if (!HayBase)
        {
            return;
        }

        var servicio = CrearServicio();
        await EjecutarAsync($"UPDATE producto SET estado = 'INACTIVO' WHERE id_producto = {idProducto};");

        var ingreso = await servicio.IngresarAsync(Operacion(1m), idUsuario);

        Assert.False(ingreso.EsExito);
        Assert.Equal(ErroresInventario.ReferenciaInactiva, ingreso.Codigo);
    }
}
