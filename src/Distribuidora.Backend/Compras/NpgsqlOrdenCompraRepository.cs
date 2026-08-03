using Distribuidora.Backend.Catalogo;
using Npgsql;
using NpgsqlTypes;

namespace Distribuidora.Backend.Compras;

public sealed class NpgsqlOrdenCompraRepository : IOrdenCompraRepository
{
    private readonly NpgsqlDataSource dataSource;

    public NpgsqlOrdenCompraRepository(NpgsqlDataSource dataSource)
    {
        this.dataSource = dataSource;
    }

    /// <summary>
    /// Listado sin renglones: la consulta de compras muestra cabeceras y el
    /// detalle se pide por orden. El filtro por producto igual mira los renglones
    /// para no obligar a abrir orden por orden buscando dónde se pidió algo.
    /// </summary>
    public async Task<Pagina<OrdenCompra>> BuscarAsync(
        FiltroOrdenes filtro,
        CancellationToken cancellationToken = default)
    {
        const string Condiciones = """
            WHERE (@idProveedor IS NULL OR o.id_proveedor = @idProveedor)
              AND (@idSucursal IS NULL OR o.id_sucursal = @idSucursal)
              AND (@estado IS NULL OR o.estado = @estado)
              AND (@desde IS NULL OR o.fecha_documento >= @desde)
              AND (@hasta IS NULL OR o.fecha_documento <= @hasta)
              AND (@idProducto IS NULL OR EXISTS (
                    SELECT 1 FROM orden_compra_renglon r
                    WHERE r.id_orden = o.id_orden AND r.id_producto = @idProducto))
            """;

        var numero = Math.Max(filtro.Numero, 1);
        var tamano = Math.Clamp(filtro.Tamano, 1, 200);

        await using var conteo = dataSource.CreateCommand($"""
            SELECT count(*) FROM orden_compra o
            {Condiciones};
            """);
        Filtrar(conteo, filtro);
        var total = Convert.ToInt32(await conteo.ExecuteScalarAsync(cancellationToken));

        await using var command = dataSource.CreateCommand($"""
            SELECT o.id_orden, o.numero, o.id_proveedor, p.razon_social, o.id_sucursal,
                   o.estado, o.total, o.observacion, o.fecha_documento, o.fecha_emision, o.id_usuario
            FROM orden_compra o
            INNER JOIN proveedor p ON p.id_proveedor = o.id_proveedor
            {Condiciones}
            ORDER BY o.id_orden DESC
            LIMIT @tamano OFFSET @salto;
            """);
        Filtrar(command, filtro);
        command.Parameters.AddWithValue("tamano", tamano);
        command.Parameters.AddWithValue("salto", (numero - 1) * tamano);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var ordenes = new List<OrdenCompra>();
        while (await reader.ReadAsync(cancellationToken))
        {
            ordenes.Add(LeerCabecera(reader, Array.Empty<RenglonOrden>()));
        }

        return new Pagina<OrdenCompra>(ordenes, total, numero, tamano);
    }

    public async Task<OrdenCompra?> ObtenerAsync(int idOrden, CancellationToken cancellationToken = default)
    {
        await using var cabecera = dataSource.CreateCommand("""
            SELECT o.id_orden, o.numero, o.id_proveedor, p.razon_social, o.id_sucursal,
                   o.estado, o.total, o.observacion, o.fecha_documento, o.fecha_emision, o.id_usuario
            FROM orden_compra o
            INNER JOIN proveedor p ON p.id_proveedor = o.id_proveedor
            WHERE o.id_orden = @id;
            """);
        cabecera.Parameters.AddWithValue("id", idOrden);

        OrdenCompra orden;
        await using (var reader = await cabecera.ExecuteReaderAsync(cancellationToken))
        {
            if (!await reader.ReadAsync(cancellationToken))
            {
                return null;
            }

            orden = LeerCabecera(reader, Array.Empty<RenglonOrden>());
        }

        return orden with { Renglones = await ListarRenglonesAsync(idOrden, cancellationToken) };
    }

    public async Task<int> CrearAsync(
        int idProveedor,
        int idSucursal,
        string? observacion,
        DateTimeOffset fechaDocumento,
        int idUsuario,
        IReadOnlyList<RenglonParaGuardar> renglones,
        decimal total,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        int idOrden;
        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO orden_compra (
                    numero, id_proveedor, id_sucursal, estado, total, observacion,
                    fecha_documento, id_usuario)
                VALUES ('OC-' || LPAD(nextval('seq_orden_compra')::text, 6, '0'),
                        @idProveedor, @idSucursal, 'BORRADOR', @total, @observacion,
                        @fechaDocumento, @idUsuario)
                RETURNING id_orden;
                """;
            command.Parameters.AddWithValue("idProveedor", idProveedor);
            command.Parameters.AddWithValue("idSucursal", idSucursal);
            command.Parameters.AddWithValue("total", total);
            Agregar(command, "observacion", NpgsqlDbType.Varchar, observacion);
            command.Parameters.AddWithValue("fechaDocumento", fechaDocumento);
            command.Parameters.AddWithValue("idUsuario", idUsuario);

            idOrden = (int)(await command.ExecuteScalarAsync(cancellationToken))!;
        }

        await InsertarRenglonesAsync(connection, transaction, idOrden, renglones, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return idOrden;
    }

    public async Task<bool> ReemplazarRenglonesAsync(
        int idOrden,
        string? observacion,
        IReadOnlyList<RenglonParaGuardar> renglones,
        decimal total,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                UPDATE orden_compra SET total = @total, observacion = @observacion
                WHERE id_orden = @idOrden AND estado = 'BORRADOR';
                """;
            command.Parameters.AddWithValue("total", total);
            Agregar(command, "observacion", NpgsqlDbType.Varchar, observacion);
            command.Parameters.AddWithValue("idOrden", idOrden);

            if (await command.ExecuteNonQueryAsync(cancellationToken) == 0)
            {
                await transaction.RollbackAsync(cancellationToken);
                return false;
            }
        }

        await using (var borrado = connection.CreateCommand())
        {
            borrado.Transaction = transaction;
            borrado.CommandText = "DELETE FROM orden_compra_renglon WHERE id_orden = @idOrden;";
            borrado.Parameters.AddWithValue("idOrden", idOrden);
            await borrado.ExecuteNonQueryAsync(cancellationToken);
        }

        await InsertarRenglonesAsync(connection, transaction, idOrden, renglones, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return true;
    }

    public async Task<bool> EmitirAsync(int idOrden, CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        await using (var instantanea = connection.CreateCommand())
        {
            instantanea.Transaction = transaction;
            instantanea.CommandText = """
                UPDATE orden_compra_renglon r
                SET codigo_producto = p.codigo,
                    nombre_producto = p.nombre,
                    sku_presentacion = pr.sku,
                    nombre_presentacion = pr.nombre,
                    factor_aplicado = pr.factor_base
                FROM producto p, presentacion pr
                WHERE r.id_orden = @idOrden
                  AND p.id_producto = r.id_producto
                  AND pr.id_presentacion = r.id_presentacion;
                """;
            instantanea.Parameters.AddWithValue("idOrden", idOrden);
            await instantanea.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var emision = connection.CreateCommand();
        emision.Transaction = transaction;
        emision.CommandText = """
            UPDATE orden_compra SET estado = 'EMITIDA', fecha_emision = NOW()
            WHERE id_orden = @idOrden AND estado = 'BORRADOR';
            """;
        emision.Parameters.AddWithValue("idOrden", idOrden);

        if (await emision.ExecuteNonQueryAsync(cancellationToken) == 0)
        {
            await transaction.RollbackAsync(cancellationToken);
            return false;
        }

        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    /// <summary>
    /// Cancela lo que quede pendiente. Las recepciones ya confirmadas y sus
    /// movimientos no se tocan: cancelar declara que el saldo no se recibirá, no
    /// deshace lo entregado.
    /// </summary>
    public async Task<bool> CancelarAsync(int idOrden, CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            UPDATE orden_compra SET estado = 'CANCELADA', fecha_cierre = NOW()
            WHERE id_orden = @idOrden
              AND estado IN ('BORRADOR', 'EMITIDA', 'RECIBIDA_PARCIAL');
            """);
        command.Parameters.AddWithValue("idOrden", idOrden);

        return await command.ExecuteNonQueryAsync(cancellationToken) > 0;
    }

    private static async Task InsertarRenglonesAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        int idOrden,
        IReadOnlyList<RenglonParaGuardar> renglones,
        CancellationToken cancellationToken)
    {
        foreach (var renglon in renglones)
        {
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO orden_compra_renglon (
                    id_orden, id_producto, id_presentacion, cantidad, costo_unitario, subtotal)
                VALUES (@idOrden, @idProducto, @idPresentacion, @cantidad, @costo, @subtotal);
                """;
            command.Parameters.AddWithValue("idOrden", idOrden);
            command.Parameters.AddWithValue("idProducto", renglon.IdProducto);
            command.Parameters.AddWithValue("idPresentacion", renglon.IdPresentacion);
            command.Parameters.AddWithValue("cantidad", renglon.Cantidad);
            command.Parameters.AddWithValue("costo", renglon.CostoUnitario);
            command.Parameters.AddWithValue("subtotal", renglon.Subtotal);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    private async Task<IReadOnlyList<RenglonOrden>> ListarRenglonesAsync(
        int idOrden,
        CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT id_renglon, id_orden, id_producto, id_presentacion, cantidad,
                   cantidad_recibida, costo_unitario, subtotal, codigo_producto,
                   nombre_producto, sku_presentacion, nombre_presentacion, factor_aplicado
            FROM orden_compra_renglon
            WHERE id_orden = @idOrden
            ORDER BY id_renglon;
            """);
        command.Parameters.AddWithValue("idOrden", idOrden);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var renglones = new List<RenglonOrden>();
        while (await reader.ReadAsync(cancellationToken))
        {
            renglones.Add(new RenglonOrden(
                reader.GetInt32(0),
                reader.GetInt32(1),
                reader.GetInt32(2),
                reader.GetInt32(3),
                reader.GetDecimal(4),
                reader.GetDecimal(5),
                reader.GetDecimal(6),
                reader.GetDecimal(7),
                reader.IsDBNull(8) ? null : reader.GetString(8),
                reader.IsDBNull(9) ? null : reader.GetString(9),
                reader.IsDBNull(10) ? null : reader.GetString(10),
                reader.IsDBNull(11) ? null : reader.GetString(11),
                reader.IsDBNull(12) ? null : reader.GetDecimal(12)));
        }

        return renglones;
    }

    private static OrdenCompra LeerCabecera(NpgsqlDataReader reader, IReadOnlyList<RenglonOrden> renglones)
    {
        return new OrdenCompra(
            reader.GetInt32(0),
            reader.GetString(1),
            reader.GetInt32(2),
            reader.GetString(3),
            reader.GetInt32(4),
            reader.GetString(5),
            reader.GetDecimal(6),
            reader.IsDBNull(7) ? null : reader.GetString(7),
            reader.GetFieldValue<DateTimeOffset>(8),
            reader.IsDBNull(9) ? null : reader.GetFieldValue<DateTimeOffset>(9),
            reader.GetInt32(10),
            renglones);
    }

    private static void Filtrar(NpgsqlCommand command, FiltroOrdenes filtro)
    {
        Agregar(command, "idProveedor", NpgsqlDbType.Integer, filtro.IdProveedor);
        Agregar(command, "idSucursal", NpgsqlDbType.Integer, filtro.IdSucursal);
        Agregar(command, "estado", NpgsqlDbType.Varchar, filtro.Estado);
        Agregar(command, "idProducto", NpgsqlDbType.Integer, filtro.IdProducto);
        Agregar(command, "desde", NpgsqlDbType.TimestampTz, filtro.Desde);
        Agregar(command, "hasta", NpgsqlDbType.TimestampTz, filtro.Hasta);
    }

    private static void Agregar(NpgsqlCommand command, string nombre, NpgsqlDbType tipo, object? valor)
    {
        command.Parameters.Add(new NpgsqlParameter(nombre, tipo) { Value = valor ?? DBNull.Value });
    }
}
