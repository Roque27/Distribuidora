using Distribuidora.Backend.Inventario;
using Npgsql;

namespace Distribuidora.Backend.Produccion;

public enum AltaOrden
{
    Confirmada,
    NoEncontrada,
    EstadoInvalido,
    DepositoInvalido,
    StockInsuficiente
}

public interface IOrdenProduccionRepository
{
    Task<OrdenProduccion?> ObtenerAsync(int idOrden, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<OrdenProduccion>> BuscarAsync(
        int? idDeposito,
        IReadOnlyCollection<string>? estados,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Crea la orden en borrador con sus insumos ya escalados. No toca stock: el
    /// borrador todavía no promete nada.
    /// </summary>
    Task<(AltaOrden Estado, int? IdOrden)> CrearAsync(
        SolicitudOrden solicitud,
        IReadOnlyList<(int IdProducto, decimal Cantidad)> insumos,
        int idUsuario,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Aprueba reservando todos los insumos, o ninguno. Bloquea la existencia de
    /// cada uno antes de mirar lo disponible, igual que la aprobación de un
    /// pedido en US017.
    /// </summary>
    Task<(AltaOrden Estado, IReadOnlyList<FaltanteStock> Faltantes)> AprobarAsync(
        int idOrden,
        int idUsuario,
        CancellationToken cancellationToken = default);

    Task<AltaOrden> CancelarAsync(
        int idOrden,
        string motivo,
        int idUsuario,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Lo disponible de cada insumo de la orden en su depósito, para mostrarlo
    /// antes de aprobar. Es informativo: la decisión se toma contra la
    /// disponibilidad del momento de aprobar, no contra esta.
    /// </summary>
    Task<IReadOnlyList<(int IdProducto, decimal Disponible)>> DisponibilidadAsync(
        int idOrden,
        CancellationToken cancellationToken = default);
}

public sealed class NpgsqlOrdenProduccionRepository : IOrdenProduccionRepository
{
    private readonly NpgsqlDataSource dataSource;

    public NpgsqlOrdenProduccionRepository(NpgsqlDataSource dataSource)
    {
        this.dataSource = dataSource;
    }

    private const string SeleccionOrden = """
        SELECT o.id_orden, o.numero, o.id_receta_version, v.version, o.id_producto,
               p.codigo, p.nombre, o.id_sucursal, o.id_deposito,
               o.cantidad_planificada, o.cantidad_producida, o.estado, o.motivo,
               o.fecha_alta, o.fecha_aprobacion, o.fecha_completada, o.fecha_cancelacion
        FROM orden_produccion o
        JOIN receta_version v ON v.id_receta_version = o.id_receta_version
        JOIN producto p ON p.id_producto = o.id_producto
        """;

    public async Task<OrdenProduccion?> ObtenerAsync(
        int idOrden,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);

        OrdenProduccion? orden = null;
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = $"{SeleccionOrden} WHERE o.id_orden = @idOrden;";
            command.Parameters.AddWithValue("idOrden", idOrden);

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken))
            {
                orden = LeerOrden(reader);
            }
        }

        return orden is null
            ? null
            : orden with { Insumos = await LeerInsumosAsync(connection, idOrden, cancellationToken) };
    }

    public async Task<IReadOnlyList<OrdenProduccion>> BuscarAsync(
        int? idDeposito,
        IReadOnlyCollection<string>? estados,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);

        var ordenes = new List<OrdenProduccion>();
        await using (var command = connection.CreateCommand())
        {
            // Vacío se trata como ausencia de filtro y no como "ningún estado",
            // igual que en la bandeja de pedidos: una lista vacía llega de un
            // formulario que no eligió nada.
            command.CommandText = $"""
                {SeleccionOrden}
                WHERE (@idDeposito IS NULL OR o.id_deposito = @idDeposito)
                  AND (@estados IS NULL OR o.estado = ANY(@estados))
                ORDER BY o.id_orden DESC;
                """;
            command.Parameters.AddWithValue(
                "idDeposito", (object?)idDeposito ?? DBNull.Value);
            command.Parameters.AddWithValue(
                "estados",
                estados is { Count: > 0 } ? estados.ToArray() : (object)DBNull.Value);

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                ordenes.Add(LeerOrden(reader));
            }
        }

        return ordenes;
    }

    public async Task<(AltaOrden Estado, int? IdOrden)> CrearAsync(
        SolicitudOrden solicitud,
        IReadOnlyList<(int IdProducto, decimal Cantidad)> insumos,
        int idUsuario,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        // El depósito tiene que ser de la sucursal de la orden y estar activo. Se
        // comprueba adentro de la transacción: validarlo afuera dejaría que se
        // inactivara en el medio.
        await using (var validacion = connection.CreateCommand())
        {
            validacion.Transaction = transaction;
            validacion.CommandText = """
                SELECT activo FROM deposito
                WHERE id_deposito = @idDeposito AND id_sucursal = @idSucursal;
                """;
            validacion.Parameters.AddWithValue("idDeposito", solicitud.IdDeposito);
            validacion.Parameters.AddWithValue("idSucursal", solicitud.IdSucursal);

            if (await validacion.ExecuteScalarAsync(cancellationToken) is not true)
            {
                await transaction.RollbackAsync(cancellationToken);
                return (AltaOrden.DepositoInvalido, null);
            }
        }

        int idOrden;
        await using (var alta = connection.CreateCommand())
        {
            alta.Transaction = transaction;

            // El número sale de la secuencia de D006. Se admiten huecos: una
            // transacción abortada consume un número y no se serializa la creación
            // para evitarlos.
            alta.CommandText = """
                INSERT INTO orden_produccion (
                    numero, id_receta_version, id_producto, id_sucursal, id_deposito,
                    cantidad_planificada, id_usuario_crea)
                VALUES (
                    'OP-' || LPAD(nextval('seq_orden_produccion')::text, 8, '0'),
                    @idVersion, @idProducto, @idSucursal, @idDeposito,
                    @cantidad, @idUsuario)
                RETURNING id_orden;
                """;
            alta.Parameters.AddWithValue("idVersion", solicitud.IdRecetaVersion);
            alta.Parameters.AddWithValue("idProducto", solicitud.IdProducto);
            alta.Parameters.AddWithValue("idSucursal", solicitud.IdSucursal);
            alta.Parameters.AddWithValue("idDeposito", solicitud.IdDeposito);
            alta.Parameters.AddWithValue("cantidad", solicitud.CantidadPlanificada);
            alta.Parameters.AddWithValue("idUsuario", idUsuario);

            idOrden = (int)(await alta.ExecuteScalarAsync(cancellationToken))!;
        }

        foreach (var (idProducto, cantidad) in insumos)
        {
            await using var linea = connection.CreateCommand();
            linea.Transaction = transaction;
            linea.CommandText = """
                INSERT INTO orden_produccion_insumo (id_orden, id_producto, cantidad_planificada)
                VALUES (@idOrden, @idProducto, @cantidad);
                """;
            linea.Parameters.AddWithValue("idOrden", idOrden);
            linea.Parameters.AddWithValue("idProducto", idProducto);
            linea.Parameters.AddWithValue("cantidad", cantidad);
            await linea.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return (AltaOrden.Confirmada, idOrden);
    }

    public async Task<(AltaOrden Estado, IReadOnlyList<FaltanteStock> Faltantes)> AprobarAsync(
        int idOrden,
        int idUsuario,
        CancellationToken cancellationToken = default)
    {
        var sinFaltantes = Array.Empty<FaltanteStock>();

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        int? deposito = null;
        var necesidades = new List<(int IdProducto, decimal Requerido)>();
        await using (var lectura = connection.CreateCommand())
        {
            lectura.Transaction = transaction;

            // Los insumos se recorren en orden ascendente de identificador. Dos
            // aprobaciones que comparten insumos toman los bloqueos en el mismo
            // orden y una espera a la otra en lugar de trabarse mutuamente.
            lectura.CommandText = """
                SELECT o.id_deposito, i.id_producto, i.cantidad_planificada
                FROM orden_produccion o
                JOIN orden_produccion_insumo i ON i.id_orden = o.id_orden
                WHERE o.id_orden = @idOrden
                ORDER BY i.id_producto;
                """;
            lectura.Parameters.AddWithValue("idOrden", idOrden);

            await using var reader = await lectura.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                deposito ??= reader.GetInt32(0);
                necesidades.Add((reader.GetInt32(1), reader.GetDecimal(2)));
            }
        }

        // Sin insumos no hay nada que reservar, y una orden sin ellos produciría de
        // la nada. El servicio no deja crearla; llegar acá significa que la orden
        // no existe.
        if (deposito is not { } idDeposito)
        {
            await transaction.RollbackAsync(cancellationToken);
            return (AltaOrden.NoEncontrada, sinFaltantes);
        }

        var faltantes = new List<FaltanteStock>();
        foreach (var (idProducto, requerido) in necesidades)
        {
            await using (var alta = connection.CreateCommand())
            {
                alta.Transaction = transaction;
                alta.CommandText = """
                    INSERT INTO existencia (id_producto, id_deposito, cantidad)
                    VALUES (@idProducto, @idDeposito, 0)
                    ON CONFLICT (id_producto, id_deposito) DO NOTHING;
                    """;
                alta.Parameters.AddWithValue("idProducto", idProducto);
                alta.Parameters.AddWithValue("idDeposito", idDeposito);
                await alta.ExecuteNonQueryAsync(cancellationToken);
            }

            decimal existencia;
            await using (var bloqueo = connection.CreateCommand())
            {
                bloqueo.Transaction = transaction;

                // Primero se bloquea la existencia y después se lee lo reservado.
                // Ese orden es lo que serializa a dos operaciones que compiten por
                // el mismo insumo; leer sin bloquear haría que las dos vieran la
                // disponibilidad anterior a la otra y las dos pasaran.
                bloqueo.CommandText = """
                    SELECT cantidad
                    FROM existencia
                    WHERE id_producto = @idProducto AND id_deposito = @idDeposito
                    FOR UPDATE;
                    """;
                bloqueo.Parameters.AddWithValue("idProducto", idProducto);
                bloqueo.Parameters.AddWithValue("idDeposito", idDeposito);
                existencia = (decimal)(await bloqueo.ExecuteScalarAsync(cancellationToken))!;
            }

            var reservado = await Disponibilidad.LeerReservadoAsync(
                connection, transaction, idProducto, idDeposito, cancellationToken);

            var disponible = existencia - reservado;
            if (disponible < requerido)
            {
                faltantes.Add(await DescribirFaltanteAsync(
                    connection, transaction, idProducto, requerido, disponible, cancellationToken));
            }
        }

        if (faltantes.Count > 0)
        {
            // Todos los insumos o ninguno. Una reserva parcial dejaría mercadería
            // comprometida a una orden que nadie aprobó, y encima invisible: el
            // stock estaría apartado sin que ninguna orden lo explique.
            await transaction.RollbackAsync(cancellationToken);
            return (AltaOrden.StockInsuficiente, faltantes);
        }

        // La transición va antes de insertar las reservas, como en US017: el
        // estado de origen es condición de la sentencia, así que de dos
        // aprobaciones simultáneas de la misma orden solo una encuentra filas.
        // Insertando primero, la segunda chocaría contra el índice único de
        // reservas activas y moriría con una violación de clave en lugar de un
        // rechazo con motivo.
        await using (var aprobacion = connection.CreateCommand())
        {
            aprobacion.Transaction = transaction;
            aprobacion.CommandText = """
                UPDATE orden_produccion
                SET estado = 'APROBADA',
                    fecha_aprobacion = NOW(),
                    id_usuario_aprueba = @idUsuario
                WHERE id_orden = @idOrden AND estado = 'BORRADOR';
                """;
            aprobacion.Parameters.AddWithValue("idOrden", idOrden);
            aprobacion.Parameters.AddWithValue("idUsuario", idUsuario);

            if (await aprobacion.ExecuteNonQueryAsync(cancellationToken) == 0)
            {
                await transaction.RollbackAsync(cancellationToken);
                return (AltaOrden.EstadoInvalido, sinFaltantes);
            }
        }

        await using (var insercion = connection.CreateCommand())
        {
            insercion.Transaction = transaction;
            insercion.CommandText = """
                INSERT INTO reserva (
                    id_orden_produccion, id_producto, id_deposito, cantidad_base, id_usuario)
                SELECT @idOrden, i.id_producto, @idDeposito, i.cantidad_planificada, @idUsuario
                FROM orden_produccion_insumo i
                WHERE i.id_orden = @idOrden;
                """;
            insercion.Parameters.AddWithValue("idOrden", idOrden);
            insercion.Parameters.AddWithValue("idDeposito", idDeposito);
            insercion.Parameters.AddWithValue("idUsuario", idUsuario);
            await insercion.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return (AltaOrden.Confirmada, sinFaltantes);
    }

    public async Task<AltaOrden> CancelarAsync(
        int idOrden,
        string motivo,
        int idUsuario,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        await using (var cancelacion = connection.CreateCommand())
        {
            cancelacion.Transaction = transaction;
            cancelacion.CommandText = """
                UPDATE orden_produccion
                SET estado = 'CANCELADA',
                    motivo = @motivo,
                    fecha_cancelacion = NOW(),
                    id_usuario_cancela = @idUsuario
                WHERE id_orden = @idOrden AND estado IN ('BORRADOR', 'APROBADA');
                """;
            cancelacion.Parameters.AddWithValue("idOrden", idOrden);
            cancelacion.Parameters.AddWithValue("motivo", motivo);
            cancelacion.Parameters.AddWithValue("idUsuario", idUsuario);

            if (await cancelacion.ExecuteNonQueryAsync(cancellationToken) == 0)
            {
                await transaction.RollbackAsync(cancellationToken);
                return AltaOrden.EstadoInvalido;
            }
        }

        // Liberar es dejar de prometer, no devolver: la existencia física no
        // cambia porque la orden nunca la movió.
        await using (var liberacion = connection.CreateCommand())
        {
            liberacion.Transaction = transaction;
            liberacion.CommandText = """
                UPDATE reserva
                SET estado = 'LIBERADA', fecha_estado = NOW(), motivo_liberacion = @motivo
                WHERE id_orden_produccion = @idOrden AND estado = 'ACTIVA';
                """;
            liberacion.Parameters.AddWithValue("idOrden", idOrden);
            liberacion.Parameters.AddWithValue("motivo", motivo);
            await liberacion.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return AltaOrden.Confirmada;
    }

    public async Task<IReadOnlyList<(int IdProducto, decimal Disponible)>> DisponibilidadAsync(
        int idOrden,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);

        await using var command = connection.CreateCommand();

        // La resta usa el mismo fragmento compartido que la aprobación: si hubiera
        // una copia, el día que la fórmula cambie la pantalla mostraría una
        // disponibilidad que la aprobación no reconoce.
        command.CommandText = $"""
            SELECT i.id_producto,
                   COALESCE(e.cantidad, 0) - ({Disponibilidad.ReservadoSql
                       .Replace("@idProducto", "i.id_producto")
                       .Replace("@idDeposito", "o.id_deposito")})
            FROM orden_produccion o
            JOIN orden_produccion_insumo i ON i.id_orden = o.id_orden
            LEFT JOIN existencia e
                 ON e.id_producto = i.id_producto AND e.id_deposito = o.id_deposito
            WHERE o.id_orden = @idOrden
            ORDER BY i.id_producto;
            """;
        command.Parameters.AddWithValue("idOrden", idOrden);

        var disponibles = new List<(int, decimal)>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            disponibles.Add((reader.GetInt32(0), reader.GetDecimal(1)));
        }

        return disponibles;
    }

    private static async Task<FaltanteStock> DescribirFaltanteAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        int idProducto,
        decimal requerido,
        decimal disponible,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT codigo, nombre FROM producto WHERE id_producto = @id;";
        command.Parameters.AddWithValue("id", idProducto);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new FaltanteStock(
                idProducto, reader.GetString(0), reader.GetString(1), requerido, disponible)
            : new FaltanteStock(idProducto, "?", "?", requerido, disponible);
    }

    private static async Task<IReadOnlyList<InsumoDeOrden>> LeerInsumosAsync(
        NpgsqlConnection connection,
        int idOrden,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT i.id_producto, p.codigo, p.nombre, u.simbolo,
                   i.cantidad_planificada, i.cantidad_consumida
            FROM orden_produccion_insumo i
            JOIN producto p ON p.id_producto = i.id_producto
            JOIN unidad_medida u ON u.id_unidad = p.id_unidad_base
            WHERE i.id_orden = @idOrden
            ORDER BY p.nombre;
            """;
        command.Parameters.AddWithValue("idOrden", idOrden);

        var insumos = new List<InsumoDeOrden>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            insumos.Add(new InsumoDeOrden(
                reader.GetInt32(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetDecimal(4),
                reader.IsDBNull(5) ? null : reader.GetDecimal(5)));
        }

        return insumos;
    }

    private static OrdenProduccion LeerOrden(NpgsqlDataReader reader)
    {
        return new OrdenProduccion(
            reader.GetInt32(0),
            reader.GetString(1),
            reader.GetInt32(2),
            reader.GetInt32(3),
            reader.GetInt32(4),
            reader.GetString(5),
            reader.GetString(6),
            reader.GetInt32(7),
            reader.GetInt32(8),
            reader.GetDecimal(9),
            reader.IsDBNull(10) ? null : reader.GetDecimal(10),
            reader.GetString(11),
            reader.IsDBNull(12) ? null : reader.GetString(12),
            reader.GetFieldValue<DateTimeOffset>(13),
            reader.IsDBNull(14) ? null : reader.GetFieldValue<DateTimeOffset>(14),
            reader.IsDBNull(15) ? null : reader.GetFieldValue<DateTimeOffset>(15),
            reader.IsDBNull(16) ? null : reader.GetFieldValue<DateTimeOffset>(16),
            Array.Empty<InsumoDeOrden>());
    }
}
