using Npgsql;

namespace Distribuidora.Backend.Inventario;

/// <summary>
/// Cuánta mercadería de un producto en un depósito se puede prometer.
///
/// <code>disponible = existencia.cantidad - reservas activas</code>
///
/// **La disponibilidad se calcula y no se guarda.** Una columna
/// <c>cantidad_reservada</c> mantenida por la aplicación se lee más rápido, pero
/// se desincroniza en silencio, y una existencia que no coincide con sus reservas
/// es una sobreventa que nadie ve hasta que falta mercadería en el depósito.
///
/// **La fórmula vive acá y en ningún otro lado.** La usan la aprobación de un
/// pedido y también el egreso, la transferencia y el ajuste de US012: si hubiera
/// dos copias, el día que cambie la fórmula una de las dos queda vieja y el
/// desacuerdo se manifiesta como stock prometido dos veces.
///
/// La regla de negocio de US017 define además stock bloqueado y stock vencido
/// como términos de esta resta. Ninguna historia los define todavía -- vencido
/// llega con US019, bloqueado no está definido en ninguna --, así que hoy valen
/// cero. Sumarlos es agregar un término a <see cref="ReservadoSql"/>, no rehacer
/// nada.
/// </summary>
public static class Disponibilidad
{
    /// <summary>
    /// Cantidad comprometida de un producto en un depósito. Escalar, para
    /// componer dentro de otra consulta o ejecutarse sola.
    ///
    /// Devuelve cero y no nulo cuando no hay reservas: quien la usa está
    /// restando, y un nulo convertiría la resta entera en nulo.
    /// </summary>
    public const string ReservadoSql = """
        SELECT COALESCE(SUM(r.cantidad_base), 0)
        FROM reserva r
        WHERE r.id_producto = @idProducto
          AND r.id_deposito = @idDeposito
          AND r.estado = 'ACTIVA'
        """;

    /// <summary>
    /// Lo reservado, leído dentro de una transacción que ya bloqueó la fila de
    /// <c>existencia</c> con <c>FOR UPDATE</c>.
    ///
    /// El orden importa y no es intercambiable: **primero se bloquea la
    /// existencia y después se lee lo reservado.** Ese bloqueo es lo que
    /// serializa a dos operaciones que compiten por la misma mercadería. Leer sin
    /// bloquear haría que dos aprobaciones simultáneas vieran cada una la
    /// disponibilidad anterior a la otra y las dos pasaran, que es exactamente la
    /// sobreventa que la historia prohíbe.
    /// </summary>
    public static async Task<decimal> LeerReservadoAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        int idProducto,
        int idDeposito,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"{ReservadoSql};";
        command.Parameters.AddWithValue("idProducto", idProducto);
        command.Parameters.AddWithValue("idDeposito", idDeposito);

        return (decimal)(await command.ExecuteScalarAsync(cancellationToken))!;
    }
}
