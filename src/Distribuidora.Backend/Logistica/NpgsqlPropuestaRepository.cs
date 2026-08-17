using Distribuidora.Backend.Catalogo;
using Distribuidora.Backend.Inventario;
using Npgsql;

namespace Distribuidora.Backend.Logistica;

public interface IPropuestaRepository
{
    /// <summary>
    /// Emite una propuesta con las cantidades máximas válidas que el depósito
    /// puede cubrir, y reserva temporalmente lo propuesto por 24 horas.
    ///
    /// La reserva temporal es lo que hace que la oferta valga: sin ella, el stock
    /// que se le ofreció al cliente podría vendérsele a otro mientras él decide.
    /// </summary>
    Task<(AltaLogistica Estado, Propuesta? Propuesta)> EmitirAsync(
        int idPedido,
        int idDeposito,
        int idUsuario,
        TimeSpan vigencia,
        IReadOnlyDictionary<int, decimal> reducciones,
        CancellationToken cancellationToken = default);

    Task<Propuesta?> ObtenerVigenteAsync(
        int idPedido,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Acepta la propuesta: convierte las reservas temporales en definitivas,
    /// lleva los renglones a las cantidades propuestas y aprueba el pedido.
    ///
    /// El vencimiento se comprueba dentro de la sentencia. D010 lo pide explícito:
    /// el barrido horario es el mecanismo, no la única defensa, y una propuesta
    /// vencida no se acepta aunque el job todavía no la haya procesado.
    /// </summary>
    Task<AltaLogistica> AceptarAsync(
        int idPropuesta,
        int idUsuario,
        CancellationToken cancellationToken = default);

    Task<AltaLogistica> RechazarAsync(
        int idPropuesta,
        int idUsuario,
        string motivo,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Barrido de propuestas vencidas. Devuelve cuántas cerró. Es idempotente y
    /// seguro ante ejecuciones superpuestas, como exige D010.
    ///
    /// No recibe usuario: el vencimiento no lo decide nadie. V023 exime a
    /// <c>VENCIDA</c> de nombrar quién respondió justamente por eso, y pedir un
    /// usuario acá obligaría a inventar una cuenta de sistema que ninguna otra
    /// parte necesita.
    /// </summary>
    Task<int> VencerAsync(CancellationToken cancellationToken = default);
}

public sealed class NpgsqlPropuestaRepository : IPropuestaRepository
{
    private readonly NpgsqlDataSource dataSource;

    public NpgsqlPropuestaRepository(NpgsqlDataSource dataSource)
    {
        this.dataSource = dataSource;
    }

    public async Task<(AltaLogistica Estado, Propuesta? Propuesta)> EmitirAsync(
        int idPedido,
        int idDeposito,
        int idUsuario,
        TimeSpan vigencia,
        IReadOnlyDictionary<int, decimal> reducciones,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        // El pedido pasa a AJUSTE_PENDIENTE primero, con el estado de origen como
        // condición: dos emisiones simultáneas no dejan dos propuestas vigentes.
        await using (var transicion = connection.CreateCommand())
        {
            transicion.Transaction = transaction;
            transicion.CommandText = """
                UPDATE pedido
                SET estado = 'AJUSTE_PENDIENTE', id_deposito_preparacion = @idDeposito
                WHERE id_pedido = @idPedido AND estado IN ('INGRESADO', 'PROPUESTA_VENCIDA');
                """;
            transicion.Parameters.AddWithValue("idPedido", idPedido);
            transicion.Parameters.AddWithValue("idDeposito", idDeposito);

            if (await transicion.ExecuteNonQueryAsync(cancellationToken) == 0)
            {
                await transaction.RollbackAsync(cancellationToken);
                return (AltaLogistica.EstadoInvalido, null);
            }
        }

        var renglones = await LeerRenglonesAsync(connection, transaction, idPedido, cancellationToken);
        if (renglones.Count == 0)
        {
            await transaction.RollbackAsync(cancellationToken);
            return (AltaLogistica.SinRenglones, null);
        }

        var ofrecidos = new List<(RenglonPropuesto Renglon, decimal Cantidad)>();

        // La disponibilidad se lleva por producto a lo largo de sus renglones: dos
        // modalidades del mismo producto compiten por la misma existencia, y
        // ofrecerle a cada una todo el disponible propondría más de lo que hay.
        var disponibles = new Dictionary<int, decimal>();

        foreach (var renglon in renglones.OrderBy(r => r.IdProducto).ThenBy(r => r.IdRenglon))
        {
            if (!disponibles.TryGetValue(renglon.IdProducto, out var disponible))
            {
                disponible = await LeerDisponibleAsync(
                    connection, transaction, renglon.IdProducto, idDeposito, cancellationToken);
                disponibles[renglon.IdProducto] = disponible;
            }

            var propuesta = CalcularCantidad(renglon, disponible, reducciones);
            if (propuesta is not { } cantidad)
            {
                // Sin cantidad válida el renglón se elimina de la propuesta: la
                // historia lo pide así en lugar de ofrecer cero.
                continue;
            }

            ofrecidos.Add((renglon, cantidad));
            disponibles[renglon.IdProducto] = disponible - (cantidad * renglon.FactorBase);
        }

        if (ofrecidos.Count == 0)
        {
            await transaction.RollbackAsync(cancellationToken);
            return (AltaLogistica.SinStock, null);
        }

        var version = await SiguienteVersionAsync(connection, transaction, idPedido, cancellationToken);
        var vence = DateTimeOffset.UtcNow.Add(vigencia);

        int idPropuesta;
        await using (var alta = connection.CreateCommand())
        {
            alta.Transaction = transaction;
            alta.CommandText = """
                INSERT INTO propuesta (id_pedido, version, vence_en, id_usuario_emite)
                VALUES (@idPedido, @version, @vence, @idUsuario)
                RETURNING id_propuesta;
                """;
            alta.Parameters.AddWithValue("idPedido", idPedido);
            alta.Parameters.AddWithValue("version", version);
            alta.Parameters.AddWithValue("vence", vence);
            alta.Parameters.AddWithValue("idUsuario", idUsuario);
            idPropuesta = (int)(await alta.ExecuteScalarAsync(cancellationToken))!;
        }

        foreach (var (renglon, cantidad) in ofrecidos)
        {
            await using (var detalle = connection.CreateCommand())
            {
                detalle.Transaction = transaction;
                detalle.CommandText = """
                    INSERT INTO propuesta_renglon (
                        id_propuesta, id_renglon, cantidad_solicitada, cantidad_propuesta,
                        precio_unitario, motivo)
                    VALUES (@idPropuesta, @idRenglon, @solicitada, @propuesta, @precio, @motivo);
                    """;
                detalle.Parameters.AddWithValue("idPropuesta", idPropuesta);
                detalle.Parameters.AddWithValue("idRenglon", renglon.IdRenglon);
                detalle.Parameters.AddWithValue("solicitada", renglon.Cantidad);
                detalle.Parameters.AddWithValue("propuesta", cantidad);
                detalle.Parameters.AddWithValue("precio", renglon.PrecioUnitario);
                detalle.Parameters.Add(new NpgsqlParameter("motivo", NpgsqlTypes.NpgsqlDbType.Varchar)
                {
                    Value = cantidad < renglon.Cantidad
                        ? "Ajuste por disponibilidad"
                        : DBNull.Value
                });
                await detalle.ExecuteNonQueryAsync(cancellationToken);
            }

            // Reserva temporal: con vencimiento, y por eso no definitiva.
            await using var reserva = connection.CreateCommand();
            reserva.Transaction = transaction;
            reserva.CommandText = """
                INSERT INTO reserva (
                    id_pedido, id_renglon, id_producto, id_deposito, cantidad_base,
                    vence_en, id_usuario)
                VALUES (@idPedido, @idRenglon, @idProducto, @idDeposito, @cantidad,
                        @vence, @idUsuario);
                """;
            reserva.Parameters.AddWithValue("idPedido", idPedido);
            reserva.Parameters.AddWithValue("idRenglon", renglon.IdRenglon);
            reserva.Parameters.AddWithValue("idProducto", renglon.IdProducto);
            reserva.Parameters.AddWithValue("idDeposito", idDeposito);
            reserva.Parameters.AddWithValue("cantidad", cantidad * renglon.FactorBase);
            reserva.Parameters.AddWithValue("vence", vence);
            reserva.Parameters.AddWithValue("idUsuario", idUsuario);
            await reserva.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);

        return (AltaLogistica.Confirmada, await ObtenerVigenteAsync(idPedido, cancellationToken));
    }

    public async Task<Propuesta?> ObtenerVigenteAsync(
        int idPedido,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT p.id_propuesta, p.id_pedido, p.version, p.estado, p.vence_en, p.motivo,
                   r.id_renglon, r.cantidad_solicitada, r.cantidad_propuesta,
                   r.precio_unitario, r.motivo
            FROM propuesta p
            LEFT JOIN propuesta_renglon r ON r.id_propuesta = p.id_propuesta
            WHERE p.id_pedido = @idPedido AND p.estado = 'VIGENTE'
            ORDER BY r.id_propuesta_renglon;
            """);
        command.Parameters.AddWithValue("idPedido", idPedido);

        Propuesta? propuesta = null;
        var renglones = new List<RenglonDePropuesta>();

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            propuesta ??= new Propuesta(
                reader.GetInt32(0),
                reader.GetInt32(1),
                reader.GetInt32(2),
                reader.GetString(3),
                reader.GetFieldValue<DateTimeOffset>(4),
                reader.IsDBNull(5) ? null : reader.GetString(5),
                Array.Empty<RenglonDePropuesta>());

            if (!reader.IsDBNull(6))
            {
                renglones.Add(new RenglonDePropuesta(
                    reader.GetInt32(6),
                    reader.GetDecimal(7),
                    reader.GetDecimal(8),
                    reader.GetDecimal(9),
                    reader.IsDBNull(10) ? null : reader.GetString(10)));
            }
        }

        return propuesta is null ? null : propuesta with { Renglones = renglones };
    }

    public async Task<AltaLogistica> AceptarAsync(
        int idPropuesta,
        int idUsuario,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        int idPedido;
        await using (var cierre = connection.CreateCommand())
        {
            cierre.Transaction = transaction;
            // El vencimiento va dentro de la condición. Una propuesta vencida no
            // se acepta aunque el barrido horario todavía no haya pasado.
            cierre.CommandText = """
                UPDATE propuesta
                SET estado = 'ACEPTADA', id_usuario_responde = @idUsuario, fecha_respuesta = NOW()
                WHERE id_propuesta = @idPropuesta AND estado = 'VIGENTE' AND vence_en > NOW()
                RETURNING id_pedido;
                """;
            cierre.Parameters.AddWithValue("idPropuesta", idPropuesta);
            cierre.Parameters.AddWithValue("idUsuario", idUsuario);

            if (await cierre.ExecuteScalarAsync(cancellationToken) is not int pedido)
            {
                await transaction.RollbackAsync(cancellationToken);
                return AltaLogistica.EstadoInvalido;
            }

            idPedido = pedido;
        }

        // El renglón pasa a la cantidad propuesta. El precio unitario no se toca:
        // reducir por falta de stock no es renegociar el precio.
        await using (var ajuste = connection.CreateCommand())
        {
            ajuste.Transaction = transaction;
            ajuste.CommandText = """
                UPDATE pedido_renglon r
                SET cantidad = pr.cantidad_propuesta,
                    subtotal = ROUND(pr.cantidad_propuesta * r.precio_unitario, 2)
                FROM propuesta_renglon pr
                WHERE pr.id_propuesta = @idPropuesta AND pr.id_renglon = r.id_renglon;
                """;
            ajuste.Parameters.AddWithValue("idPropuesta", idPropuesta);
            await ajuste.ExecuteNonQueryAsync(cancellationToken);
        }

        // Los renglones que la propuesta dejó afuera no se pueden cumplir: se
        // quitan del pedido, y su ausencia queda explicada por la propuesta.
        await using (var descarte = connection.CreateCommand())
        {
            descarte.Transaction = transaction;
            descarte.CommandText = """
                DELETE FROM pedido_renglon
                WHERE id_pedido = @idPedido
                  AND id_renglon NOT IN (
                      SELECT id_renglon FROM propuesta_renglon WHERE id_propuesta = @idPropuesta);
                """;
            descarte.Parameters.AddWithValue("idPedido", idPedido);
            descarte.Parameters.AddWithValue("idPropuesta", idPropuesta);
            await descarte.ExecuteNonQueryAsync(cancellationToken);
        }

        // Las temporales pasan a definitivas. Es la misma reserva: lo único que
        // cambia es que deja de vencer.
        await using (var definitivas = connection.CreateCommand())
        {
            definitivas.Transaction = transaction;
            definitivas.CommandText = """
                UPDATE reserva
                SET vence_en = NULL, fecha_estado = NOW()
                WHERE id_pedido = @idPedido AND estado = 'ACTIVA' AND vence_en IS NOT NULL;
                """;
            definitivas.Parameters.AddWithValue("idPedido", idPedido);
            await definitivas.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var aprobacion = connection.CreateCommand())
        {
            aprobacion.Transaction = transaction;
            aprobacion.CommandText = """
                UPDATE pedido
                SET estado = 'APROBADO',
                    fecha_aprobacion = NOW(),
                    id_usuario_aprueba = @idUsuario,
                    total = (SELECT COALESCE(SUM(subtotal), 0) FROM pedido_renglon
                             WHERE id_pedido = @idPedido)
                WHERE id_pedido = @idPedido AND estado = 'AJUSTE_PENDIENTE';
                """;
            aprobacion.Parameters.AddWithValue("idPedido", idPedido);
            aprobacion.Parameters.AddWithValue("idUsuario", idUsuario);

            if (await aprobacion.ExecuteNonQueryAsync(cancellationToken) == 0)
            {
                await transaction.RollbackAsync(cancellationToken);
                return AltaLogistica.EstadoInvalido;
            }
        }

        await transaction.CommitAsync(cancellationToken);
        return AltaLogistica.Confirmada;
    }

    public async Task<AltaLogistica> RechazarAsync(
        int idPropuesta,
        int idUsuario,
        string motivo,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        int idPedido;
        await using (var cierre = connection.CreateCommand())
        {
            cierre.Transaction = transaction;
            // Rechazar no exige que siga vigente por tiempo: si el cliente
            // contesta que no justo cuando vence, su respuesta vale igual y el
            // resultado -- reservas liberadas -- es el mismo.
            cierre.CommandText = """
                UPDATE propuesta
                SET estado = 'RECHAZADA', id_usuario_responde = @idUsuario, fecha_respuesta = NOW()
                WHERE id_propuesta = @idPropuesta AND estado = 'VIGENTE'
                RETURNING id_pedido;
                """;
            cierre.Parameters.AddWithValue("idPropuesta", idPropuesta);
            cierre.Parameters.AddWithValue("idUsuario", idUsuario);

            if (await cierre.ExecuteScalarAsync(cancellationToken) is not int pedido)
            {
                await transaction.RollbackAsync(cancellationToken);
                return AltaLogistica.EstadoInvalido;
            }

            idPedido = pedido;
        }

        await LiberarTemporalesAsync(connection, transaction, idPedido, motivo, cancellationToken);

        await using (var cancelacion = connection.CreateCommand())
        {
            cancelacion.Transaction = transaction;
            cancelacion.CommandText = """
                UPDATE pedido
                SET estado = 'CANCELADO_POR_AJUSTE',
                    fecha_cancelacion = NOW(),
                    id_usuario_cancela = @idUsuario,
                    motivo_cancelacion = @motivo
                WHERE id_pedido = @idPedido AND estado = 'AJUSTE_PENDIENTE';
                """;
            cancelacion.Parameters.AddWithValue("idPedido", idPedido);
            cancelacion.Parameters.AddWithValue("idUsuario", idUsuario);
            cancelacion.Parameters.AddWithValue("motivo", motivo);
            await cancelacion.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return AltaLogistica.Confirmada;
    }

    public async Task<int> VencerAsync(
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        var vencidos = new List<int>();
        await using (var cierre = connection.CreateCommand())
        {
            cierre.Transaction = transaction;
            // La condición sobre estado y vencimiento va dentro de la sentencia,
            // así que dos ejecuciones superpuestas del job no cierran la misma
            // propuesta dos veces.
            cierre.CommandText = """
                UPDATE propuesta
                SET estado = 'VENCIDA', fecha_respuesta = NOW()
                WHERE estado = 'VIGENTE' AND vence_en <= NOW()
                RETURNING id_pedido;
                """;

            await using var reader = await cierre.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                vencidos.Add(reader.GetInt32(0));
            }
        }

        foreach (var idPedido in vencidos)
        {
            await LiberarTemporalesAsync(
                connection, transaction, idPedido, "Propuesta vencida", cancellationToken);

            await using var estado = connection.CreateCommand();
            estado.Transaction = transaction;
            estado.CommandText = """
                UPDATE pedido SET estado = 'PROPUESTA_VENCIDA'
                WHERE id_pedido = @idPedido AND estado = 'AJUSTE_PENDIENTE';
                """;
            estado.Parameters.AddWithValue("idPedido", idPedido);
            await estado.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return vencidos.Count;
    }

    private static async Task LiberarTemporalesAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        int idPedido,
        string motivo,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            UPDATE reserva
            SET estado = 'LIBERADA', fecha_estado = NOW(), motivo_liberacion = @motivo
            WHERE id_pedido = @idPedido AND estado = 'ACTIVA' AND vence_en IS NOT NULL;
            """;
        command.Parameters.AddWithValue("idPedido", idPedido);
        command.Parameters.AddWithValue("motivo", motivo);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>
    /// La cantidad más grande que se puede ofrecer de un renglón: nunca más de lo
    /// pedido, nunca más de lo disponible, y siempre una cantidad que el propio
    /// sistema aceptaría al confirmarla.
    /// </summary>
    private static decimal? CalcularCantidad(
        RenglonPropuesto renglon,
        decimal disponibleBase,
        IReadOnlyDictionary<int, decimal> reducciones)
    {
        if (disponibleBase <= 0)
        {
            return null;
        }

        var tope = Math.Min(renglon.Cantidad, disponibleBase / renglon.FactorBase);

        // Administración puede recortar todavía más de lo que el stock permite.
        if (reducciones.TryGetValue(renglon.IdRenglon, out var pedida))
        {
            tope = Math.Min(tope, pedida);
        }

        if (tope <= 0)
        {
            return null;
        }

        if (!renglon.EsGranel)
        {
            // Una presentación se vende por unidades enteras: no se ofrece medio
            // pack.
            var enteras = Math.Floor(tope);
            return enteras > 0 ? enteras : null;
        }

        if (renglon.CantidadMinima is not { } minimo || renglon.Incremento is not { } incremento)
        {
            return null;
        }

        return Cantidades.MayorCantidadGranelValida(tope, minimo, incremento, renglon.UnidadBase);
    }

    private static async Task<decimal> LeerDisponibleAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        int idProducto,
        int idDeposito,
        CancellationToken cancellationToken)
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
            // Mismo bloqueo que la aprobación: la propuesta reserva de verdad, así
            // que compite por la misma mercadería y tiene que serializarse igual.
            bloqueo.CommandText = """
                SELECT cantidad FROM existencia
                WHERE id_producto = @idProducto AND id_deposito = @idDeposito
                FOR UPDATE;
                """;
            bloqueo.Parameters.AddWithValue("idProducto", idProducto);
            bloqueo.Parameters.AddWithValue("idDeposito", idDeposito);
            existencia = (decimal)(await bloqueo.ExecuteScalarAsync(cancellationToken))!;
        }

        var reservado = await Disponibilidad.LeerReservadoAsync(
            connection, transaction, idProducto, idDeposito, cancellationToken);

        return existencia - reservado;
    }

    private static async Task<int> SiguienteVersionAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        int idPedido,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            "SELECT COALESCE(MAX(version), 0) + 1 FROM propuesta WHERE id_pedido = @idPedido;";
        command.Parameters.AddWithValue("idPedido", idPedido);

        return (int)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    private sealed record RenglonPropuesto(
        int IdRenglon,
        int IdProducto,
        decimal Cantidad,
        decimal FactorBase,
        decimal PrecioUnitario,
        bool EsGranel,
        decimal? CantidadMinima,
        decimal? Incremento,
        UnidadMedida UnidadBase);

    private static async Task<IReadOnlyList<RenglonPropuesto>> LeerRenglonesAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        int idPedido,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT r.id_renglon, r.id_producto, r.cantidad,
                   COALESCE(r.factor_aplicado, 1), r.precio_unitario,
                   r.id_presentacion IS NULL AND p.venta_granel,
                   p.cantidad_minima_venta, p.incremento_venta,
                   u.id_unidad, u.decimales
            FROM pedido_renglon r
            INNER JOIN producto p ON p.id_producto = r.id_producto
            INNER JOIN unidad_medida u ON u.id_unidad = p.id_unidad_base
            WHERE r.id_pedido = @idPedido
            ORDER BY r.id_renglon;
            """;
        command.Parameters.AddWithValue("idPedido", idPedido);

        var renglones = new List<RenglonPropuesto>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            renglones.Add(new RenglonPropuesto(
                reader.GetInt32(0),
                reader.GetInt32(1),
                reader.GetDecimal(2),
                reader.GetDecimal(3),
                reader.GetDecimal(4),
                reader.GetBoolean(5),
                reader.IsDBNull(6) ? null : reader.GetDecimal(6),
                reader.IsDBNull(7) ? null : reader.GetDecimal(7),
                // Solo se leen los dos campos que la validación de cantidad usa.
                // Traer la unidad entera obligaría a unir con el tipo de medición
                // para llenar campos que nadie mira acá.
                new UnidadMedida(
                    reader.GetInt32(8), 0, string.Empty, string.Empty, string.Empty,
                    string.Empty, 1m, reader.GetInt32(9), false, true)));
        }

        return renglones;
    }
}
