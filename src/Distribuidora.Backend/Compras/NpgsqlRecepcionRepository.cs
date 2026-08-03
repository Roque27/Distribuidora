using Distribuidora.Backend.Inventario;
using Npgsql;
using NpgsqlTypes;

namespace Distribuidora.Backend.Compras;

/// <summary>
/// Confirmación de recepciones. Es el único punto del sistema donde compras e
/// inventario escriben dentro de la misma transacción: los movimientos se
/// aplican con <see cref="IAplicadorMovimientos"/>, que sigue siendo el
/// repositorio de inventario, y las filas de compras se escriben al lado.
/// </summary>
public sealed class NpgsqlRecepcionRepository : IRecepcionRepository
{
    /// <summary>Valor de <c>tipo_referencia</c> de los movimientos que genera una recepción.</summary>
    public const string ReferenciaRecepcion = "RECEPCION";

    private readonly NpgsqlDataSource dataSource;
    private readonly IAplicadorMovimientos aplicador;

    public NpgsqlRecepcionRepository(NpgsqlDataSource dataSource, IAplicadorMovimientos aplicador)
    {
        this.dataSource = dataSource;
        this.aplicador = aplicador;
    }

    public async Task<(ResultadoRecepcion Estado, Recepcion? Recepcion)> ConfirmarAsync(
        SolicitudRecepcion solicitud,
        int idProveedor,
        int idSucursal,
        int idUsuario,
        IReadOnlyList<MovimientoRecepcion> renglones,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        var recibidoPorRenglon = new Dictionary<int, decimal>();

        if (solicitud.IdOrden is { } idOrden)
        {
            var control = await ControlarPendienteAsync(
                connection, transaction, idOrden, renglones, recibidoPorRenglon, cancellationToken);
            if (control != ResultadoRecepcion.Confirmada)
            {
                await transaction.RollbackAsync(cancellationToken);
                return (control, null);
            }
        }

        var cabecera = await InsertarCabeceraAsync(
            connection, transaction, solicitud, idProveedor, idSucursal, idUsuario, cancellationToken);

        var confirmados = new List<RenglonRecepcion>();
        foreach (var renglon in renglones)
        {
            // La referencia se sella acá porque el número de recepción recién
            // existe dentro de esta transacción: cada movimiento queda apuntando
            // al documento que lo originó.
            var (estado, movimiento) = await aplicador.AplicarEnTransaccionAsync(
                connection,
                transaction,
                renglon.Movimiento with { TipoReferencia = ReferenciaRecepcion, IdReferencia = cabecera.Numero },
                renglon.Efecto,
                cancellationToken);

            if (estado != ResultadoRegistro.Confirmado)
            {
                // Nada de lo aplicado hasta aquí sobrevive: ni los movimientos
                // anteriores, ni la cabecera, ni el estado de la orden.
                await transaction.RollbackAsync(cancellationToken);
                return (
                    estado == ResultadoRegistro.ComposicionInsuficiente
                        ? ResultadoRecepcion.ComposicionInsuficiente
                        : ResultadoRecepcion.StockInsuficiente,
                    null);
            }

            confirmados.Add(await InsertarRenglonAsync(
                connection, transaction, cabecera.IdRecepcion, renglon.Renglon,
                movimiento!.IdMovimiento, cancellationToken));
        }

        if (solicitud.IdOrden is { } orden)
        {
            await ActualizarOrdenAsync(connection, transaction, orden, recibidoPorRenglon, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);

        return (ResultadoRecepcion.Confirmada, cabecera with { Renglones = confirmados });
    }

    /// <summary>
    /// Bloquea la orden y sus renglones antes de mirar lo pendiente. Sin este
    /// bloqueo dos recepciones simultáneas leen el mismo saldo pendiente y ambas
    /// se confirman: entre las dos reciben más de lo solicitado.
    /// </summary>
    private static async Task<ResultadoRecepcion> ControlarPendienteAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        int idOrden,
        IReadOnlyList<MovimientoRecepcion> renglones,
        Dictionary<int, decimal> recibidoPorRenglon,
        CancellationToken cancellationToken)
    {
        string estado;
        await using (var bloqueo = connection.CreateCommand())
        {
            bloqueo.Transaction = transaction;
            bloqueo.CommandText = "SELECT estado FROM orden_compra WHERE id_orden = @idOrden FOR UPDATE;";
            bloqueo.Parameters.AddWithValue("idOrden", idOrden);

            if (await bloqueo.ExecuteScalarAsync(cancellationToken) is not string leido)
            {
                return ResultadoRecepcion.OrdenNoDisponible;
            }

            estado = leido;
        }

        if (!EstadosOrden.AdmiteRecepcion(estado))
        {
            return ResultadoRecepcion.OrdenNoDisponible;
        }

        var pendientes = new Dictionary<int, decimal>();
        await using (var detalle = connection.CreateCommand())
        {
            detalle.Transaction = transaction;
            // El orden por identificador es estable: dos recepciones sobre la
            // misma orden toman los bloqueos siempre en la misma secuencia.
            detalle.CommandText = """
                SELECT id_renglon, cantidad - cantidad_recibida
                FROM orden_compra_renglon
                WHERE id_orden = @idOrden
                ORDER BY id_renglon
                FOR UPDATE;
                """;
            detalle.Parameters.AddWithValue("idOrden", idOrden);

            await using var reader = await detalle.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                pendientes[reader.GetInt32(0)] = reader.GetDecimal(1);
            }
        }

        foreach (var renglon in renglones)
        {
            if (renglon.Renglon.IdOrdenRenglon is not { } idRenglon
                || !pendientes.TryGetValue(idRenglon, out var pendiente))
            {
                return ResultadoRecepcion.RenglonAjeno;
            }

            var acumulado = recibidoPorRenglon.GetValueOrDefault(idRenglon) + renglon.Renglon.CantidadRecibida;
            if (acumulado > pendiente)
            {
                return ResultadoRecepcion.SobreEntrega;
            }

            recibidoPorRenglon[idRenglon] = acumulado;
        }

        return ResultadoRecepcion.Confirmada;
    }

    private static async Task<Recepcion> InsertarCabeceraAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        SolicitudRecepcion solicitud,
        int idProveedor,
        int idSucursal,
        int idUsuario,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO recepcion (
                numero, id_orden, id_proveedor, id_sucursal, id_deposito, numero_remito,
                fecha_remito, es_directa, motivo, observacion, id_recepcion_origen, id_usuario)
            VALUES ('REC-' || LPAD(nextval('seq_recepcion')::text, 6, '0'),
                    @idOrden, @idProveedor, @idSucursal, @idDeposito, @numeroRemito,
                    @fechaRemito, @esDirecta, @motivo, @observacion, @idOrigen, @idUsuario)
            RETURNING id_recepcion, numero, fecha_confirmacion;
            """;
        Agregar(command, "idOrden", NpgsqlDbType.Integer, solicitud.IdOrden);
        command.Parameters.AddWithValue("idProveedor", idProveedor);
        command.Parameters.AddWithValue("idSucursal", idSucursal);
        command.Parameters.AddWithValue("idDeposito", solicitud.IdDeposito);
        Agregar(command, "numeroRemito", NpgsqlDbType.Varchar, solicitud.NumeroRemito);
        Agregar(command, "fechaRemito", NpgsqlDbType.Date, solicitud.FechaRemito);
        command.Parameters.AddWithValue("esDirecta", solicitud.EsDirecta);
        Agregar(command, "motivo", NpgsqlDbType.Varchar, solicitud.Motivo);
        Agregar(command, "observacion", NpgsqlDbType.Varchar, solicitud.Observacion);
        Agregar(command, "idOrigen", NpgsqlDbType.Integer, solicitud.IdRecepcionOrigen);
        command.Parameters.AddWithValue("idUsuario", idUsuario);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);

        return new Recepcion(
            reader.GetInt32(0),
            reader.GetString(1),
            solicitud.IdOrden,
            idProveedor,
            idSucursal,
            solicitud.IdDeposito,
            solicitud.NumeroRemito,
            solicitud.FechaRemito,
            solicitud.EsDirecta,
            solicitud.Motivo,
            solicitud.Observacion,
            solicitud.IdRecepcionOrigen,
            reader.GetFieldValue<DateTimeOffset>(2),
            idUsuario,
            Array.Empty<RenglonRecepcion>());
    }

    private static async Task<RenglonRecepcion> InsertarRenglonAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        int idRecepcion,
        SolicitudRenglonRecepcion renglon,
        long idMovimiento,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO recepcion_renglon (
                id_recepcion, id_orden_renglon, id_producto, id_presentacion,
                cantidad_recibida, cantidad_rechazada, costo_unitario_real,
                motivo_diferencia, id_movimiento)
            VALUES (@idRecepcion, @idOrdenRenglon, @idProducto, @idPresentacion,
                    @cantidadRecibida, @cantidadRechazada, @costoReal, @motivo, @idMovimiento)
            RETURNING id_renglon_recepcion;
            """;
        command.Parameters.AddWithValue("idRecepcion", idRecepcion);
        Agregar(command, "idOrdenRenglon", NpgsqlDbType.Integer, renglon.IdOrdenRenglon);
        command.Parameters.AddWithValue("idProducto", renglon.IdProducto);
        command.Parameters.AddWithValue("idPresentacion", renglon.IdPresentacion);
        command.Parameters.AddWithValue("cantidadRecibida", renglon.CantidadRecibida);
        command.Parameters.AddWithValue("cantidadRechazada", renglon.CantidadRechazada);
        Agregar(command, "costoReal", NpgsqlDbType.Numeric, renglon.CostoUnitarioReal);
        Agregar(command, "motivo", NpgsqlDbType.Varchar, renglon.MotivoDiferencia);
        command.Parameters.AddWithValue("idMovimiento", idMovimiento);

        var idRenglon = (int)(await command.ExecuteScalarAsync(cancellationToken))!;

        return new RenglonRecepcion(
            idRenglon,
            renglon.IdOrdenRenglon,
            renglon.IdProducto,
            renglon.IdPresentacion,
            renglon.CantidadRecibida,
            renglon.CantidadRechazada,
            renglon.CostoUnitarioReal,
            renglon.MotivoDiferencia,
            idMovimiento);
    }

    /// <summary>
    /// Acumula lo recibido en cada renglón y deriva el estado de la orden de esos
    /// saldos, no de lo que informó el cliente.
    /// </summary>
    private static async Task ActualizarOrdenAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        int idOrden,
        Dictionary<int, decimal> recibidoPorRenglon,
        CancellationToken cancellationToken)
    {
        foreach (var (idRenglon, cantidad) in recibidoPorRenglon.OrderBy(par => par.Key))
        {
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                UPDATE orden_compra_renglon
                SET cantidad_recibida = cantidad_recibida + @cantidad
                WHERE id_renglon = @idRenglon;
                """;
            command.Parameters.AddWithValue("cantidad", cantidad);
            command.Parameters.AddWithValue("idRenglon", idRenglon);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var estado = connection.CreateCommand();
        estado.Transaction = transaction;
        estado.CommandText = """
            UPDATE orden_compra o
            SET estado = CASE WHEN t.completa THEN 'RECIBIDA' ELSE 'RECIBIDA_PARCIAL' END,
                fecha_cierre = CASE WHEN t.completa THEN NOW() ELSE o.fecha_cierre END
            FROM (SELECT bool_and(cantidad_recibida >= cantidad) AS completa
                  FROM orden_compra_renglon WHERE id_orden = @idOrden) t
            WHERE o.id_orden = @idOrden;
            """;
        estado.Parameters.AddWithValue("idOrden", idOrden);
        await estado.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<Recepcion?> ObtenerAsync(int idRecepcion, CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand($"{ConsultaCabecera} WHERE id_recepcion = @id;");
        command.Parameters.AddWithValue("id", idRecepcion);

        Recepcion recepcion;
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            if (!await reader.ReadAsync(cancellationToken))
            {
                return null;
            }

            recepcion = LeerCabecera(reader);
        }

        return recepcion with { Renglones = await ListarRenglonesAsync(idRecepcion, cancellationToken) };
    }

    public async Task<IReadOnlyList<Recepcion>> ListarPorOrdenAsync(
        int idOrden,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand(
            $"{ConsultaCabecera} WHERE id_orden = @idOrden ORDER BY id_recepcion;");
        command.Parameters.AddWithValue("idOrden", idOrden);

        var cabeceras = new List<Recepcion>();
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                cabeceras.Add(LeerCabecera(reader));
            }
        }

        var recepciones = new List<Recepcion>(cabeceras.Count);
        foreach (var cabecera in cabeceras)
        {
            recepciones.Add(cabecera with
            {
                Renglones = await ListarRenglonesAsync(cabecera.IdRecepcion, cancellationToken)
            });
        }

        return recepciones;
    }

    public async Task<IReadOnlyList<int>> BuscarPorRemitoAsync(
        int idProveedor,
        string numeroRemito,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT id_recepcion FROM recepcion
            WHERE id_proveedor = @idProveedor AND numero_remito = @numeroRemito
            ORDER BY id_recepcion;
            """);
        command.Parameters.AddWithValue("idProveedor", idProveedor);
        command.Parameters.AddWithValue("numeroRemito", numeroRemito);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var identificadores = new List<int>();
        while (await reader.ReadAsync(cancellationToken))
        {
            identificadores.Add(reader.GetInt32(0));
        }

        return identificadores;
    }

    private const string ConsultaCabecera = """
        SELECT id_recepcion, numero, id_orden, id_proveedor, id_sucursal, id_deposito,
               numero_remito, fecha_remito, es_directa, motivo, observacion,
               id_recepcion_origen, fecha_confirmacion, id_usuario
        FROM recepcion
        """;

    private async Task<IReadOnlyList<RenglonRecepcion>> ListarRenglonesAsync(
        int idRecepcion,
        CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT id_renglon_recepcion, id_orden_renglon, id_producto, id_presentacion,
                   cantidad_recibida, cantidad_rechazada, costo_unitario_real,
                   motivo_diferencia, id_movimiento
            FROM recepcion_renglon
            WHERE id_recepcion = @id
            ORDER BY id_renglon_recepcion;
            """);
        command.Parameters.AddWithValue("id", idRecepcion);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var renglones = new List<RenglonRecepcion>();
        while (await reader.ReadAsync(cancellationToken))
        {
            renglones.Add(new RenglonRecepcion(
                reader.GetInt32(0),
                reader.IsDBNull(1) ? null : reader.GetInt32(1),
                reader.GetInt32(2),
                reader.GetInt32(3),
                reader.GetDecimal(4),
                reader.GetDecimal(5),
                reader.IsDBNull(6) ? null : reader.GetDecimal(6),
                reader.IsDBNull(7) ? null : reader.GetString(7),
                reader.IsDBNull(8) ? null : reader.GetInt64(8)));
        }

        return renglones;
    }

    private static Recepcion LeerCabecera(NpgsqlDataReader reader)
    {
        return new Recepcion(
            reader.GetInt32(0),
            reader.GetString(1),
            reader.IsDBNull(2) ? null : reader.GetInt32(2),
            reader.GetInt32(3),
            reader.GetInt32(4),
            reader.GetInt32(5),
            reader.IsDBNull(6) ? null : reader.GetString(6),
            reader.IsDBNull(7) ? null : reader.GetFieldValue<DateOnly>(7),
            reader.GetBoolean(8),
            reader.IsDBNull(9) ? null : reader.GetString(9),
            reader.IsDBNull(10) ? null : reader.GetString(10),
            reader.IsDBNull(11) ? null : reader.GetInt32(11),
            reader.GetFieldValue<DateTimeOffset>(12),
            reader.GetInt32(13),
            Array.Empty<RenglonRecepcion>());
    }

    private static void Agregar(NpgsqlCommand command, string nombre, NpgsqlDbType tipo, object? valor)
    {
        command.Parameters.Add(new NpgsqlParameter(nombre, tipo) { Value = valor ?? DBNull.Value });
    }
}
