using Distribuidora.Backend.Inventario;
using Npgsql;

namespace Distribuidora.Backend.Logistica;

public enum AltaLogistica
{
    Confirmada,
    NoEncontrado,

    /// <summary>
    /// El pedido dejó de estar en el estado que la operación necesitaba entre la
    /// validación y la escritura. La condición viaja dentro de la sentencia, así
    /// que dos operaciones simultáneas no aplican las dos.
    /// </summary>
    EstadoInvalido,

    DepositoInvalido,
    SinRenglones,
    StockInsuficiente
}

public interface IReservaRepository
{
    /// <summary>
    /// Aprueba el pedido reservando todos sus renglones en un depósito, o no
    /// reserva ninguno. En esta entrega no hay reservas parciales: la historia
    /// pide que todos los renglones se reserven completos.
    /// </summary>
    Task<(AltaLogistica Estado, IReadOnlyList<FaltanteStock> Faltantes)> AprobarAsync(
        int idPedido,
        int idDeposito,
        int idUsuario,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Reserva>> ListarAsync(
        int idPedido,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Reservas de stock contra PostgreSQL.
///
/// **Todo el trabajo vive dentro de una transacción con las existencias
/// bloqueadas.** Ese bloqueo es lo único que impide la sobreventa: comprobar la
/// disponibilidad y después insertar, sin bloquear, deja que dos aprobaciones
/// simultáneas vean cada una la disponibilidad anterior a la otra y las dos
/// pasen. En READ COMMITTED PostgreSQL reevalúa la fila que la sentencia
/// modifica, pero no las filas ajenas que mira una subconsulta, así que poner la
/// condición dentro del INSERT tampoco alcanzaría.
/// </summary>
public sealed class NpgsqlReservaRepository : IReservaRepository
{
    /// <summary>
    /// Lo que hace falta por producto, no por renglón. Un pedido puede pedir el
    /// mismo producto en dos modalidades -- unidad y pack -- y las dos compiten
    /// por la misma existencia: comprobarlas por separado aprobaría un pedido que
    /// en total no entra.
    ///
    /// La cantidad se lleva a unidad base con el factor congelado en la
    /// instantánea de US016, que es el que se le cotizó al cliente. Recalcularlo
    /// desde la presentación de hoy haría que un pedido viejo reservara una
    /// cantidad distinta de la que prometió.
    /// </summary>
    private const string NecesidadesSql = """
        SELECT r.id_producto,
               SUM(r.cantidad * COALESCE(r.factor_aplicado, 1)) AS requerido
        FROM pedido_renglon r
        WHERE r.id_pedido = @idPedido
        GROUP BY r.id_producto
        ORDER BY r.id_producto
        """;

    private readonly NpgsqlDataSource dataSource;

    public NpgsqlReservaRepository(NpgsqlDataSource dataSource)
    {
        this.dataSource = dataSource;
    }

    public async Task<(AltaLogistica Estado, IReadOnlyList<FaltanteStock> Faltantes)> AprobarAsync(
        int idPedido,
        int idDeposito,
        int idUsuario,
        CancellationToken cancellationToken = default)
    {
        var sinFaltantes = Array.Empty<FaltanteStock>();

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        // El depósito tiene que ser de la sucursal del pedido y estar activo. Se
        // comprueba adentro de la transacción y contra el pedido: validarlo
        // afuera dejaría que el depósito se inactivara en el medio.
        await using (var validacion = connection.CreateCommand())
        {
            validacion.Transaction = transaction;
            validacion.CommandText = """
                SELECT d.activo
                FROM pedido p
                INNER JOIN deposito d ON d.id_sucursal = p.id_sucursal
                WHERE p.id_pedido = @idPedido AND d.id_deposito = @idDeposito;
                """;
            validacion.Parameters.AddWithValue("idPedido", idPedido);
            validacion.Parameters.AddWithValue("idDeposito", idDeposito);

            if (await validacion.ExecuteScalarAsync(cancellationToken) is not bool activo)
            {
                await transaction.RollbackAsync(cancellationToken);
                return (AltaLogistica.DepositoInvalido, sinFaltantes);
            }

            if (!activo)
            {
                // Un depósito inactivado no admite reservas nuevas, aunque sí deja
                // resolver las que ya tenía.
                await transaction.RollbackAsync(cancellationToken);
                return (AltaLogistica.DepositoInvalido, sinFaltantes);
            }
        }

        var necesidades = new List<(int IdProducto, decimal Requerido)>();
        await using (var lectura = connection.CreateCommand())
        {
            lectura.Transaction = transaction;
            lectura.CommandText = $"{NecesidadesSql};";
            lectura.Parameters.AddWithValue("idPedido", idPedido);

            await using var reader = await lectura.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                necesidades.Add((reader.GetInt32(0), reader.GetDecimal(1)));
            }
        }

        if (necesidades.Count == 0)
        {
            await transaction.RollbackAsync(cancellationToken);
            return (AltaLogistica.SinRenglones, sinFaltantes);
        }

        // Los productos se recorren en orden ascendente de identificador, que es
        // el que impone NecesidadesSql. Dos aprobaciones que comparten productos
        // toman los bloqueos en el mismo orden y una espera a la otra en lugar de
        // trabarse mutuamente.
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
            // No se reserva nada. La historia pide que en este alcance todos los
            // renglones se reserven completos, y una reserva parcial silenciosa
            // dejaría mercadería comprometida a un pedido que nadie aprobó.
            await transaction.RollbackAsync(cancellationToken);
            return (AltaLogistica.StockInsuficiente, faltantes);
        }

        // La transición va **antes** de insertar las reservas, y el orden importa.
        // El estado de origen es condición de la sentencia, así que de dos
        // aprobaciones simultáneas del mismo pedido solo una encuentra filas; la
        // otra sale por acá sin haber escrito nada. Insertando primero, la
        // segunda chocaba contra el índice único de reservas activas y moría con
        // una violación de clave en lugar de un rechazo con motivo.
        await using (var aprobacion = connection.CreateCommand())
        {
            aprobacion.Transaction = transaction;
            aprobacion.CommandText = """
                UPDATE pedido
                SET estado = 'APROBADO',
                    id_deposito_preparacion = @idDeposito,
                    fecha_aprobacion = NOW(),
                    id_usuario_aprueba = @idUsuario
                WHERE id_pedido = @idPedido AND estado = 'INGRESADO';
                """;
            aprobacion.Parameters.AddWithValue("idPedido", idPedido);
            aprobacion.Parameters.AddWithValue("idDeposito", idDeposito);
            aprobacion.Parameters.AddWithValue("idUsuario", idUsuario);

            if (await aprobacion.ExecuteNonQueryAsync(cancellationToken) == 0)
            {
                await transaction.RollbackAsync(cancellationToken);
                return (AltaLogistica.EstadoInvalido, sinFaltantes);
            }
        }

        await using (var insercion = connection.CreateCommand())
        {
            insercion.Transaction = transaction;
            insercion.CommandText = """
                INSERT INTO reserva (
                    id_pedido, id_renglon, id_producto, id_deposito, cantidad_base, id_usuario)
                SELECT r.id_pedido, r.id_renglon, r.id_producto, @idDeposito,
                       r.cantidad * COALESCE(r.factor_aplicado, 1), @idUsuario
                FROM pedido_renglon r
                WHERE r.id_pedido = @idPedido;
                """;
            insercion.Parameters.AddWithValue("idPedido", idPedido);
            insercion.Parameters.AddWithValue("idDeposito", idDeposito);
            insercion.Parameters.AddWithValue("idUsuario", idUsuario);
            await insercion.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return (AltaLogistica.Confirmada, sinFaltantes);
    }

    public async Task<IReadOnlyList<Reserva>> ListarAsync(
        int idPedido,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT id_reserva, id_pedido, id_renglon, id_producto, id_deposito,
                   cantidad_base, estado, vence_en, fecha_alta, motivo_liberacion
            FROM reserva
            WHERE id_pedido = @idPedido
            ORDER BY id_reserva;
            """);
        command.Parameters.AddWithValue("idPedido", idPedido);

        var reservas = new List<Reserva>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            reservas.Add(new Reserva(
                reader.GetInt32(0),
                reader.GetInt32(1),
                reader.GetInt32(2),
                reader.GetInt32(3),
                reader.GetInt32(4),
                reader.GetDecimal(5),
                reader.GetString(6),
                reader.IsDBNull(7) ? null : reader.GetFieldValue<DateTimeOffset>(7),
                reader.GetFieldValue<DateTimeOffset>(8),
                reader.IsDBNull(9) ? null : reader.GetString(9)));
        }

        return reservas;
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
        command.CommandText = "SELECT codigo, nombre FROM producto WHERE id_producto = @idProducto;";
        command.Parameters.AddWithValue("idProducto", idProducto);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);

        return new FaltanteStock(
            idProducto, reader.GetString(0), reader.GetString(1), requerido, disponible);
    }
}
