using Npgsql;

namespace Distribuidora.Backend.Inventario;

public enum ResultadoRegistro
{
    Confirmado,
    StockInsuficiente,

    /// <summary>
    /// Hay existencia física suficiente, pero está comprometida a pedidos. Se
    /// distingue de <see cref="StockInsuficiente"/> a propósito: al operador del
    /// depósito le cambia qué hacer. Si falta mercadería hay que reponerla; si
    /// está reservada, hay que liberar o despachar el pedido que la retiene.
    /// </summary>
    StockReservado,


    /// <summary>
    /// La cantidad base alcanza, pero la composición física no tiene esa
    /// mercadería en un estado consumible. Hay que abrir empaques primero.
    /// </summary>
    ComposicionInsuficiente
}

/// <summary>
/// Aplica un movimiento sobre una conexión y transacción que abre otro módulo.
///
/// Existe para que una recepción de compras confirme todos sus movimientos, sus
/// renglones y el nuevo estado de la orden en una sola transacción, sin que la
/// lógica de saldos y composición se duplique fuera de inventario.
/// </summary>
public interface IAplicadorMovimientos
{
    Task<(ResultadoRegistro Estado, ResultadoMovimiento? Movimiento)> AplicarEnTransaccionAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        SolicitudMovimiento solicitud,
        EfectoComposicion efecto,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Abre empaques dentro de una transacción ajena.
    ///
    /// La preparación de US017 abre varios empaques en cascada y tiene que poder
    /// deshacerlos todos si un renglón posterior no se puede separar: abrir es
    /// irreversible, así que una preparación a medias dejaría cajas rotas para un
    /// pedido que nunca salió.
    /// </summary>
    Task<ResultadoRegistro> AbrirEmpaqueEnTransaccionAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        SolicitudMovimiento solicitud,
        int idPresentacionPadre,
        decimal cantidadPadre,
        int idPresentacionHija,
        decimal cantidadHijaPorPadre,
        bool hijaEsBase,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Abre un contenedor de granel dentro de una transacción ajena. Devuelve el
    /// remanente que ese contenedor puso a disposición.
    ///
    /// La preparación de US017 abre los contenedores mínimos para cubrir un
    /// renglón, y tiene que poder deshacerlos todos si el pedido no se puede
    /// separar entero.
    /// </summary>
    Task<(ResultadoRegistro Estado, decimal Remanente)> AbrirContenedorEnTransaccionAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        SolicitudMovimiento solicitud,
        long idContenedor,
        CancellationToken cancellationToken = default);
}

public interface IInventarioRepository
{
    Task<(ResultadoRegistro Estado, ResultadoMovimiento? Movimiento)> RegistrarAsync(
        SolicitudMovimiento solicitud,
        EfectoComposicion efecto,
        CancellationToken cancellationToken = default);

    Task<(ResultadoRegistro Estado, ResultadoMovimiento? Salida, ResultadoMovimiento? Entrada)> TransferirAsync(
        SolicitudMovimiento salida,
        SolicitudMovimiento entrada,
        EfectoComposicion efecto,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Abre empaques cerrados y entrega su contenido. La cantidad base no
    /// cambia: solo cambia la forma física en que está disponible.
    /// </summary>
    Task<(ResultadoRegistro Estado, ResultadoMovimiento? Movimiento)> AbrirEmpaqueAsync(
        SolicitudMovimiento solicitud,
        int idPresentacionPadre,
        decimal cantidadPadre,
        int idPresentacionHija,
        decimal cantidadHijaPorPadre,
        bool hijaEsBase,
        CancellationToken cancellationToken = default);

    Task<(ResultadoRegistro Estado, ResultadoMovimiento? Movimiento)> AbrirContenedorAsync(
        SolicitudMovimiento solicitud,
        long idContenedor,
        CancellationToken cancellationToken = default);

    Task<ComposicionFisica?> ObtenerComposicionAsync(
        int idProducto,
        int idDeposito,
        CancellationToken cancellationToken = default);

    Task<decimal> ObtenerExistenciaAsync(
        int idProducto,
        int idDeposito,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Existencia>> ListarExistenciasAsync(
        int? idDeposito,
        int? idProducto,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Movimiento>> ListarMovimientosAsync(
        int idProducto,
        int? idDeposito,
        int limite,
        CancellationToken cancellationToken = default);
}

public sealed class NpgsqlInventarioRepository : IInventarioRepository, IAplicadorMovimientos
{
    private readonly NpgsqlDataSource dataSource;

    public NpgsqlInventarioRepository(NpgsqlDataSource dataSource)
    {
        this.dataSource = dataSource;
    }

    public Task<(ResultadoRegistro Estado, ResultadoMovimiento? Movimiento)> AplicarEnTransaccionAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        SolicitudMovimiento solicitud,
        EfectoComposicion efecto,
        CancellationToken cancellationToken = default)
    {
        return AplicarAsync(connection, transaction, solicitud, efecto, cancellationToken);
    }

    public async Task<(ResultadoRegistro Estado, ResultadoMovimiento? Movimiento)> RegistrarAsync(
        SolicitudMovimiento solicitud,
        EfectoComposicion efecto,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        var (estado, resultado) = await AplicarAsync(connection, transaction, solicitud, efecto, cancellationToken);
        if (estado != ResultadoRegistro.Confirmado)
        {
            await transaction.RollbackAsync(cancellationToken);
            return (estado, null);
        }

        await transaction.CommitAsync(cancellationToken);
        return (ResultadoRegistro.Confirmado, resultado);
    }

    public async Task<(ResultadoRegistro Estado, ResultadoMovimiento? Salida, ResultadoMovimiento? Entrada)> TransferirAsync(
        SolicitudMovimiento salida,
        SolicitudMovimiento entrada,
        EfectoComposicion efecto,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        // Las dos filas se bloquean en orden ascendente de depósito. Sin un
        // orden estable, dos transferencias cruzadas entre los mismos depósitos
        // se bloquean mutuamente.
        var primeroSalida = salida.IdDeposito <= entrada.IdDeposito;
        var primera = primeroSalida ? salida : entrada;
        var segunda = primeroSalida ? entrada : salida;

        var (estadoPrimera, resultadoPrimera) =
            await AplicarAsync(connection, transaction, primera, efecto, cancellationToken);
        if (estadoPrimera != ResultadoRegistro.Confirmado)
        {
            await transaction.RollbackAsync(cancellationToken);
            return (estadoPrimera, null, null);
        }

        var (estadoSegunda, resultadoSegunda) =
            await AplicarAsync(connection, transaction, segunda, efecto, cancellationToken);
        if (estadoSegunda != ResultadoRegistro.Confirmado)
        {
            await transaction.RollbackAsync(cancellationToken);
            return (estadoSegunda, null, null);
        }

        await transaction.CommitAsync(cancellationToken);

        return primeroSalida
            ? (ResultadoRegistro.Confirmado, resultadoPrimera, resultadoSegunda)
            : (ResultadoRegistro.Confirmado, resultadoSegunda, resultadoPrimera);
    }

    public async Task<(ResultadoRegistro Estado, ResultadoMovimiento? Movimiento)> AbrirEmpaqueAsync(
        SolicitudMovimiento solicitud,
        int idPresentacionPadre,
        decimal cantidadPadre,
        int idPresentacionHija,
        decimal cantidadHijaPorPadre,
        bool hijaEsBase,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        var (estado, movimiento) = await AplicarAsync(
            connection, transaction, solicitud, EfectoComposicion.Ninguno, cancellationToken);
        if (estado != ResultadoRegistro.Confirmado)
        {
            await transaction.RollbackAsync(cancellationToken);
            return (estado, null);
        }

        var apertura = await AbrirEmpaqueEnComposicionAsync(
            connection, transaction, solicitud, idPresentacionPadre, cantidadPadre,
            idPresentacionHija, cantidadHijaPorPadre, hijaEsBase, cancellationToken);

        if (apertura != ResultadoRegistro.Confirmado)
        {
            await transaction.RollbackAsync(cancellationToken);
            return (apertura, null);
        }

        await transaction.CommitAsync(cancellationToken);
        return (ResultadoRegistro.Confirmado, movimiento);
    }

    public async Task<ResultadoRegistro> AbrirEmpaqueEnTransaccionAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        SolicitudMovimiento solicitud,
        int idPresentacionPadre,
        decimal cantidadPadre,
        int idPresentacionHija,
        decimal cantidadHijaPorPadre,
        bool hijaEsBase,
        CancellationToken cancellationToken = default)
    {
        // El movimiento de apertura se registra igual que en el camino propio:
        // la cantidad base no cambia, pero la trazabilidad de por qué la
        // composición del depósito es distinta sí importa.
        var (estado, _) = await AplicarAsync(
            connection, transaction, solicitud, EfectoComposicion.Ninguno, cancellationToken);

        return estado != ResultadoRegistro.Confirmado
            ? estado
            : await AbrirEmpaqueEnComposicionAsync(
                connection, transaction, solicitud, idPresentacionPadre, cantidadPadre,
                idPresentacionHija, cantidadHijaPorPadre, hijaEsBase, cancellationToken);
    }

    public async Task<(ResultadoRegistro Estado, decimal Remanente)> AbrirContenedorEnTransaccionAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        SolicitudMovimiento solicitud,
        long idContenedor,
        CancellationToken cancellationToken = default)
    {
        var (estado, remanente) = await AbrirContenedorEnComposicionAsync(
            connection, transaction, solicitud, idContenedor, cancellationToken);

        if (estado != ResultadoRegistro.Confirmado)
        {
            return (estado, 0m);
        }

        var (registro, _) = await AplicarAsync(
            connection,
            transaction,
            solicitud with { CantidadBase = remanente },
            EfectoComposicion.Ninguno,
            cancellationToken);

        return (registro, registro == ResultadoRegistro.Confirmado ? remanente : 0m);
    }

    /// <summary>
    /// Marca el contenedor como abierto y devuelve lo que quedó adentro. Abrir no
    /// tiene una cantidad que informe el operador: la cantidad del movimiento es
    /// el contenido, y se lee del propio contenedor dentro de la transacción.
    /// </summary>
    private static async Task<(ResultadoRegistro Estado, decimal Remanente)>
        AbrirContenedorEnComposicionAsync(
            NpgsqlConnection connection,
            NpgsqlTransaction transaction,
            SolicitudMovimiento solicitud,
            long idContenedor,
            CancellationToken cancellationToken)
    {
        await using var apertura = connection.CreateCommand();
        apertura.Transaction = transaction;
        apertura.CommandText = """
            UPDATE contenedor_granel
            SET estado = 'ABIERTO', fecha_modificacion = NOW()
            WHERE id_contenedor = @idContenedor
              AND id_producto = @idProducto
              AND id_deposito = @idDeposito
              AND estado = 'CERRADO'
            RETURNING remanente;
            """;
        apertura.Parameters.AddWithValue("idContenedor", idContenedor);
        apertura.Parameters.AddWithValue("idProducto", solicitud.IdProducto);
        apertura.Parameters.AddWithValue("idDeposito", solicitud.IdDeposito);

        var resultado = await apertura.ExecuteScalarAsync(cancellationToken);
        return resultado is null
            ? (ResultadoRegistro.ComposicionInsuficiente, 0m)
            : (ResultadoRegistro.Confirmado, (decimal)resultado);
    }

    /// <summary>
    /// Consume el padre cerrado y entrega sus hijos. Una caja abierta deja de
    /// existir como caja: se convierte en lo que contenía.
    /// </summary>
    private static async Task<ResultadoRegistro> AbrirEmpaqueEnComposicionAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        SolicitudMovimiento solicitud,
        int idPresentacionPadre,
        decimal cantidadPadre,
        int idPresentacionHija,
        decimal cantidadHijaPorPadre,
        bool hijaEsBase,
        CancellationToken cancellationToken)
    {
        var consumido = await AjustarEmpaqueAsync(
            connection, transaction, solicitud, idPresentacionPadre,
            EstadosEmpaque.Cerrado, -cantidadPadre, cancellationToken);

        if (!consumido)
        {
            return ResultadoRegistro.ComposicionInsuficiente;
        }

        await AjustarEmpaqueAsync(
            connection, transaction, solicitud, idPresentacionHija,
            hijaEsBase ? EstadosEmpaque.Suelto : EstadosEmpaque.Cerrado,
            cantidadPadre * cantidadHijaPorPadre,
            cancellationToken);

        return ResultadoRegistro.Confirmado;
    }

    public async Task<(ResultadoRegistro Estado, ResultadoMovimiento? Movimiento)> AbrirContenedorAsync(
        SolicitudMovimiento solicitud,
        long idContenedor,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        var (aperturaEstado, remanente) = await AbrirContenedorEnComposicionAsync(
            connection, transaction, solicitud, idContenedor, cancellationToken);

        if (aperturaEstado != ResultadoRegistro.Confirmado)
        {
            await transaction.RollbackAsync(cancellationToken);
            return (aperturaEstado, null);
        }

        var (estado, movimiento) = await AplicarAsync(
            connection,
            transaction,
            solicitud with { CantidadBase = remanente },
            EfectoComposicion.Ninguno,
            cancellationToken);

        if (estado != ResultadoRegistro.Confirmado)
        {
            await transaction.RollbackAsync(cancellationToken);
            return (estado, null);
        }

        await transaction.CommitAsync(cancellationToken);
        return (ResultadoRegistro.Confirmado, movimiento);
    }

    /// <summary>
    /// Núcleo del inventario. La fila de existencia se crea si falta y se
    /// bloquea antes de leerla, de modo que el saldo nuevo se calcula siempre
    /// sobre un valor que nadie más puede estar cambiando. Nunca se usa una
    /// cantidad leída previamente por el cliente.
    /// </summary>
    private static async Task<(ResultadoRegistro Estado, ResultadoMovimiento? Movimiento)> AplicarAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        SolicitudMovimiento solicitud,
        EfectoComposicion efecto,
        CancellationToken cancellationToken)
    {
        await using (var reserva = connection.CreateCommand())
        {
            reserva.Transaction = transaction;
            reserva.CommandText = """
                INSERT INTO existencia (id_producto, id_deposito, cantidad)
                VALUES (@idProducto, @idDeposito, 0)
                ON CONFLICT (id_producto, id_deposito) DO NOTHING;
                """;
            reserva.Parameters.AddWithValue("idProducto", solicitud.IdProducto);
            reserva.Parameters.AddWithValue("idDeposito", solicitud.IdDeposito);
            await reserva.ExecuteNonQueryAsync(cancellationToken);
        }

        decimal saldoActual;
        await using (var bloqueo = connection.CreateCommand())
        {
            bloqueo.Transaction = transaction;
            bloqueo.CommandText = """
                SELECT cantidad
                FROM existencia
                WHERE id_producto = @idProducto AND id_deposito = @idDeposito
                FOR UPDATE;
                """;
            bloqueo.Parameters.AddWithValue("idProducto", solicitud.IdProducto);
            bloqueo.Parameters.AddWithValue("idDeposito", solicitud.IdDeposito);
            saldoActual = (decimal)(await bloqueo.ExecuteScalarAsync(cancellationToken))!;
        }

        var delta = TiposMovimiento.Signo(solicitud.Tipo) * solicitud.CantidadBase;
        var saldoNuevo = saldoActual + delta;
        if (saldoNuevo < 0)
        {
            return (ResultadoRegistro.StockInsuficiente, null);
        }

        // Una salida no puede comerse lo que ya está prometido a un pedido. La
        // lectura va después del FOR UPDATE de arriba: ese bloqueo es lo que
        // serializa a esta operación contra una aprobación simultánea.
        //
        // Solo se comprueba cuando la mercadería sale. Un ingreso nunca reduce lo
        // disponible, y comprobarlo igual dejaría una existencia que quedó por
        // debajo de sus reservas sin forma de recomponerse.
        //
        // El despacho de un pedido no cae acá: consume su propia reserva
        // marcándola CONSUMIDA en la misma transacción antes de egresar, así que
        // para cuando llega a esta línea ya no está entre las activas.
        if (delta < 0)
        {
            var reservado = await Disponibilidad.LeerReservadoAsync(
                connection, transaction, solicitud.IdProducto, solicitud.IdDeposito, cancellationToken);

            if (saldoNuevo < reservado)
            {
                return (ResultadoRegistro.StockReservado, null);
            }
        }

        await using (var actualizacion = connection.CreateCommand())
        {
            actualizacion.Transaction = transaction;
            actualizacion.CommandText = """
                UPDATE existencia
                SET cantidad = @cantidad, fecha_modificacion = NOW()
                WHERE id_producto = @idProducto AND id_deposito = @idDeposito;
                """;
            actualizacion.Parameters.AddWithValue("cantidad", saldoNuevo);
            actualizacion.Parameters.AddWithValue("idProducto", solicitud.IdProducto);
            actualizacion.Parameters.AddWithValue("idDeposito", solicitud.IdDeposito);
            await actualizacion.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var insercion = connection.CreateCommand();
        insercion.Transaction = transaction;
        insercion.CommandText = """
            INSERT INTO movimiento_inventario (
                id_producto, id_deposito, id_sucursal, tipo, cantidad_base, saldo_resultante,
                id_presentacion, cantidad_original, factor_aplicado, id_motivo_ajuste,
                observacion, tipo_referencia, id_referencia, fecha_documento, id_usuario)
            SELECT @idProducto, @idDeposito, d.id_sucursal, @tipo, @cantidadBase, @saldo,
                   @idPresentacion, @cantidadOriginal, @factor, @idMotivo,
                   @observacion, @tipoReferencia, @idReferencia, @fechaDocumento, @idUsuario
            FROM deposito d
            WHERE d.id_deposito = @idDeposito
            RETURNING id_movimiento;
            """;
        insercion.Parameters.AddWithValue("idProducto", solicitud.IdProducto);
        insercion.Parameters.AddWithValue("idDeposito", solicitud.IdDeposito);
        insercion.Parameters.AddWithValue("tipo", solicitud.Tipo);
        insercion.Parameters.AddWithValue("cantidadBase", solicitud.CantidadBase);
        insercion.Parameters.AddWithValue("saldo", saldoNuevo);
        Agregar(insercion, "idPresentacion", NpgsqlTypes.NpgsqlDbType.Integer, solicitud.IdPresentacion);
        Agregar(insercion, "cantidadOriginal", NpgsqlTypes.NpgsqlDbType.Numeric, solicitud.CantidadOriginal);
        Agregar(insercion, "factor", NpgsqlTypes.NpgsqlDbType.Numeric, solicitud.FactorAplicado);
        Agregar(insercion, "idMotivo", NpgsqlTypes.NpgsqlDbType.Integer, solicitud.IdMotivoAjuste);
        Agregar(insercion, "observacion", NpgsqlTypes.NpgsqlDbType.Varchar, solicitud.Observacion);
        Agregar(insercion, "tipoReferencia", NpgsqlTypes.NpgsqlDbType.Varchar, solicitud.TipoReferencia);
        Agregar(insercion, "idReferencia", NpgsqlTypes.NpgsqlDbType.Varchar, solicitud.IdReferencia);
        insercion.Parameters.AddWithValue("fechaDocumento", solicitud.FechaDocumento);
        insercion.Parameters.AddWithValue("idUsuario", solicitud.IdUsuario);

        var idMovimiento = (long)(await insercion.ExecuteScalarAsync(cancellationToken))!;

        var composicion = await AplicarComposicionAsync(
            connection, transaction, solicitud, efecto, cancellationToken);
        if (composicion != ResultadoRegistro.Confirmado)
        {
            return (composicion, null);
        }

        return (ResultadoRegistro.Confirmado, new ResultadoMovimiento(idMovimiento, saldoNuevo));
    }

    /// <summary>
    /// Mantiene la composición física en la misma transacción que el saldo. Si
    /// se aplicaran por separado, un fallo entre ambas dejaría la cantidad base
    /// y su desglose contradiciéndose.
    /// </summary>
    private static async Task<ResultadoRegistro> AplicarComposicionAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        SolicitudMovimiento solicitud,
        EfectoComposicion efecto,
        CancellationToken cancellationToken)
    {
        var signo = TiposMovimiento.Signo(solicitud.Tipo);
        if (signo == 0)
        {
            return ResultadoRegistro.Confirmado;
        }

        if (efecto.RequiereEmpaques)
        {
            if (efecto.IdPresentacion is not { } idPresentacion)
            {
                return ResultadoRegistro.ComposicionInsuficiente;
            }

            var estado = efecto.EsPresentacionBase ? EstadosEmpaque.Suelto : EstadosEmpaque.Cerrado;
            var aplicado = await AjustarEmpaqueAsync(
                connection, transaction, solicitud, idPresentacion,
                estado, signo * efecto.CantidadPresentaciones, cancellationToken);

            return aplicado ? ResultadoRegistro.Confirmado : ResultadoRegistro.ComposicionInsuficiente;
        }

        if (efecto.TipoFisico != Catalogo.TiposFisicos.Granel)
        {
            return ResultadoRegistro.Confirmado;
        }

        return signo > 0
            ? await IngresarContenedoresAsync(connection, transaction, solicitud, efecto, cancellationToken)
            : await ConsumirGranelAsync(connection, transaction, solicitud, efecto, cancellationToken);
    }

    private static async Task<bool> AjustarEmpaqueAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        SolicitudMovimiento solicitud,
        int idPresentacion,
        string estado,
        decimal delta,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;

        if (delta >= 0)
        {
            command.CommandText = """
                INSERT INTO existencia_empaque (id_producto, id_deposito, id_presentacion, estado, cantidad)
                VALUES (@idProducto, @idDeposito, @idPresentacion, @estado, @delta)
                ON CONFLICT (id_producto, id_deposito, id_presentacion, estado) DO UPDATE SET
                    cantidad = existencia_empaque.cantidad + EXCLUDED.cantidad,
                    fecha_modificacion = NOW();
                """;
        }
        else
        {
            // Una resta no puede expresarse como upsert: PostgreSQL valida el
            // CHECK sobre la fila propuesta antes de resolver el conflicto, así
            // que un delta negativo lo viola aunque el resultado final sea
            // válido. La condición sobre `cantidad` hace de control de
            // suficiencia sin depender de una excepción.
            command.CommandText = """
                UPDATE existencia_empaque
                SET cantidad = cantidad + @delta, fecha_modificacion = NOW()
                WHERE id_producto = @idProducto
                  AND id_deposito = @idDeposito
                  AND id_presentacion = @idPresentacion
                  AND estado = @estado
                  AND cantidad >= @requerido;
                """;
            command.Parameters.AddWithValue("requerido", -delta);
        }

        command.Parameters.AddWithValue("idProducto", solicitud.IdProducto);
        command.Parameters.AddWithValue("idDeposito", solicitud.IdDeposito);
        command.Parameters.AddWithValue("idPresentacion", idPresentacion);
        command.Parameters.AddWithValue("estado", estado);
        command.Parameters.AddWithValue("delta", delta);

        var filas = await command.ExecuteNonQueryAsync(cancellationToken);
        return delta >= 0 || filas > 0;
    }

    private static async Task<ResultadoRegistro> IngresarContenedoresAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        SolicitudMovimiento solicitud,
        EfectoComposicion efecto,
        CancellationToken cancellationToken)
    {
        if (!efecto.RequiereContenedores)
        {
            return ResultadoRegistro.ComposicionInsuficiente;
        }

        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO contenedor_granel (
                id_producto, id_deposito, id_presentacion, contenido_inicial, remanente, estado)
            SELECT @idProducto, @idDeposito, @idPresentacion, @contenido, @contenido, 'CERRADO'
            FROM generate_series(1, @cantidad);
            """;
        command.Parameters.AddWithValue("idProducto", solicitud.IdProducto);
        command.Parameters.AddWithValue("idDeposito", solicitud.IdDeposito);
        command.Parameters.AddWithValue("idPresentacion", efecto.IdPresentacion!.Value);
        command.Parameters.AddWithValue("contenido", efecto.FactorPresentacion);
        command.Parameters.AddWithValue("cantidad", (int)efecto.CantidadPresentaciones);

        await command.ExecuteNonQueryAsync(cancellationToken);
        return ResultadoRegistro.Confirmado;
    }

    /// <summary>
    /// Consume granel de los contenedores abiertos, del más antiguo al más
    /// nuevo. No abre contenedores por su cuenta: la apertura automática durante
    /// la preparación pertenece a US017.
    /// </summary>
    private static async Task<ResultadoRegistro> ConsumirGranelAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        SolicitudMovimiento solicitud,
        EfectoComposicion efecto,
        CancellationToken cancellationToken)
    {
        if (efecto.RequiereContenedores)
        {
            // Se egresan contenedores cerrados completos.
            await using var cerrados = connection.CreateCommand();
            cerrados.Transaction = transaction;
            cerrados.CommandText = """
                WITH elegidos AS (
                    SELECT id_contenedor FROM contenedor_granel
                    WHERE id_producto = @idProducto AND id_deposito = @idDeposito
                      AND id_presentacion = @idPresentacion AND estado = 'CERRADO'
                    ORDER BY id_contenedor
                    LIMIT @cantidad
                    FOR UPDATE)
                UPDATE contenedor_granel c
                SET remanente = 0, estado = 'VACIO', fecha_modificacion = NOW()
                FROM elegidos e
                WHERE c.id_contenedor = e.id_contenedor;
                """;
            cerrados.Parameters.AddWithValue("idProducto", solicitud.IdProducto);
            cerrados.Parameters.AddWithValue("idDeposito", solicitud.IdDeposito);
            cerrados.Parameters.AddWithValue("idPresentacion", efecto.IdPresentacion!.Value);
            cerrados.Parameters.AddWithValue("cantidad", (int)efecto.CantidadPresentaciones);

            var afectados = await cerrados.ExecuteNonQueryAsync(cancellationToken);
            return afectados == (int)efecto.CantidadPresentaciones
                ? ResultadoRegistro.Confirmado
                : ResultadoRegistro.ComposicionInsuficiente;
        }

        var pendiente = solicitud.CantidadBase;

        await using var abiertos = connection.CreateCommand();
        abiertos.Transaction = transaction;
        abiertos.CommandText = """
            SELECT id_contenedor, remanente
            FROM contenedor_granel
            WHERE id_producto = @idProducto AND id_deposito = @idDeposito
              AND estado = 'ABIERTO' AND remanente > 0
            ORDER BY id_contenedor
            FOR UPDATE;
            """;
        abiertos.Parameters.AddWithValue("idProducto", solicitud.IdProducto);
        abiertos.Parameters.AddWithValue("idDeposito", solicitud.IdDeposito);

        var consumos = new List<(long Id, decimal Nuevo)>();
        await using (var reader = await abiertos.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken) && pendiente > 0)
            {
                var id = reader.GetInt64(0);
                var remanente = reader.GetDecimal(1);
                var tomado = Math.Min(remanente, pendiente);
                pendiente -= tomado;
                consumos.Add((id, remanente - tomado));
            }
        }

        if (pendiente > 0)
        {
            return ResultadoRegistro.ComposicionInsuficiente;
        }

        foreach (var (id, nuevo) in consumos)
        {
            await using var actualizacion = connection.CreateCommand();
            actualizacion.Transaction = transaction;
            actualizacion.CommandText = """
                UPDATE contenedor_granel
                SET remanente = @remanente,
                    estado = CASE WHEN @remanente = 0 THEN 'VACIO' ELSE 'ABIERTO' END,
                    fecha_modificacion = NOW()
                WHERE id_contenedor = @idContenedor;
                """;
            actualizacion.Parameters.AddWithValue("remanente", nuevo);
            actualizacion.Parameters.AddWithValue("idContenedor", id);
            await actualizacion.ExecuteNonQueryAsync(cancellationToken);
        }

        return ResultadoRegistro.Confirmado;
    }

    public async Task<ComposicionFisica?> ObtenerComposicionAsync(
        int idProducto,
        int idDeposito,
        CancellationToken cancellationToken = default)
    {
        await using var datos = dataSource.CreateCommand("""
            SELECT p.tipo_fisico,
                   COALESCE((SELECT cantidad FROM existencia
                             WHERE id_producto = @idProducto AND id_deposito = @idDeposito), 0)
            FROM producto p WHERE p.id_producto = @idProducto;
            """);
        datos.Parameters.AddWithValue("idProducto", idProducto);
        datos.Parameters.AddWithValue("idDeposito", idDeposito);

        string tipoFisico;
        decimal cantidadBase;
        await using (var reader = await datos.ExecuteReaderAsync(cancellationToken))
        {
            if (!await reader.ReadAsync(cancellationToken))
            {
                return null;
            }

            tipoFisico = reader.GetString(0);
            cantidadBase = reader.GetDecimal(1);
        }

        var empaques = new List<EmpaqueEnDeposito>();
        await using (var command = dataSource.CreateCommand("""
            SELECT e.id_presentacion, p.sku, p.nombre, p.factor_base, e.estado, e.cantidad
            FROM existencia_empaque e
            INNER JOIN presentacion p ON p.id_presentacion = e.id_presentacion
            WHERE e.id_producto = @idProducto AND e.id_deposito = @idDeposito AND e.cantidad > 0
            ORDER BY p.factor_base DESC;
            """))
        {
            command.Parameters.AddWithValue("idProducto", idProducto);
            command.Parameters.AddWithValue("idDeposito", idDeposito);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                empaques.Add(new EmpaqueEnDeposito(
                    reader.GetInt32(0), reader.GetString(1), reader.GetString(2),
                    reader.GetDecimal(3), reader.GetString(4), reader.GetDecimal(5)));
            }
        }

        var contenedores = new List<ContenedorEnDeposito>();
        await using (var command = dataSource.CreateCommand("""
            SELECT c.id_contenedor, c.id_presentacion, p.sku, c.contenido_inicial, c.remanente, c.estado
            FROM contenedor_granel c
            INNER JOIN presentacion p ON p.id_presentacion = c.id_presentacion
            WHERE c.id_producto = @idProducto AND c.id_deposito = @idDeposito AND c.estado <> 'VACIO'
            ORDER BY c.id_contenedor;
            """))
        {
            command.Parameters.AddWithValue("idProducto", idProducto);
            command.Parameters.AddWithValue("idDeposito", idDeposito);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                contenedores.Add(new ContenedorEnDeposito(
                    reader.GetInt64(0), reader.GetInt32(1), reader.GetString(2),
                    reader.GetDecimal(3), reader.GetDecimal(4), reader.GetString(5)));
            }
        }

        var compuesta = empaques.Sum(e => e.Cantidad * e.FactorBase) + contenedores.Sum(c => c.Remanente);

        return new ComposicionFisica(
            idProducto, idDeposito, tipoFisico, cantidadBase, compuesta, empaques, contenedores);
    }

    public async Task<decimal> ObtenerExistenciaAsync(
        int idProducto,
        int idDeposito,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT COALESCE(
                (SELECT cantidad FROM existencia
                 WHERE id_producto = @idProducto AND id_deposito = @idDeposito), 0);
            """);
        command.Parameters.AddWithValue("idProducto", idProducto);
        command.Parameters.AddWithValue("idDeposito", idDeposito);

        return (decimal)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    public async Task<IReadOnlyList<Existencia>> ListarExistenciasAsync(
        int? idDeposito,
        int? idProducto,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT e.id_producto, p.codigo, p.nombre, e.id_deposito, d.codigo,
                   e.cantidad, u.codigo, u.simbolo
            FROM existencia e
            INNER JOIN producto p ON p.id_producto = e.id_producto
            INNER JOIN deposito d ON d.id_deposito = e.id_deposito
            INNER JOIN unidad_medida u ON u.id_unidad = p.id_unidad_base
            WHERE (@idDeposito IS NULL OR e.id_deposito = @idDeposito)
              AND (@idProducto IS NULL OR e.id_producto = @idProducto)
            ORDER BY p.nombre, d.codigo;
            """);
        Agregar(command, "idDeposito", NpgsqlTypes.NpgsqlDbType.Integer, idDeposito);
        Agregar(command, "idProducto", NpgsqlTypes.NpgsqlDbType.Integer, idProducto);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var existencias = new List<Existencia>();
        while (await reader.ReadAsync(cancellationToken))
        {
            existencias.Add(new Existencia(
                reader.GetInt32(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetInt32(3),
                reader.GetString(4),
                reader.GetDecimal(5),
                reader.GetString(6),
                reader.GetString(7)));
        }

        return existencias;
    }

    public async Task<IReadOnlyList<Movimiento>> ListarMovimientosAsync(
        int idProducto,
        int? idDeposito,
        int limite,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT id_movimiento, id_producto, id_deposito, id_sucursal, tipo,
                   cantidad_base, saldo_resultante, id_presentacion, cantidad_original,
                   factor_aplicado, id_motivo_ajuste, observacion, tipo_referencia,
                   id_referencia, fecha_documento, fecha_confirmacion, id_usuario
            FROM movimiento_inventario
            WHERE id_producto = @idProducto
              AND (@idDeposito IS NULL OR id_deposito = @idDeposito)
            ORDER BY id_movimiento DESC
            LIMIT @limite;
            """);
        command.Parameters.AddWithValue("idProducto", idProducto);
        Agregar(command, "idDeposito", NpgsqlTypes.NpgsqlDbType.Integer, idDeposito);
        command.Parameters.AddWithValue("limite", limite);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var movimientos = new List<Movimiento>();
        while (await reader.ReadAsync(cancellationToken))
        {
            movimientos.Add(new Movimiento(
                reader.GetInt64(0),
                reader.GetInt32(1),
                reader.GetInt32(2),
                reader.GetInt32(3),
                reader.GetString(4),
                reader.GetDecimal(5),
                reader.GetDecimal(6),
                reader.IsDBNull(7) ? null : reader.GetInt32(7),
                reader.IsDBNull(8) ? null : reader.GetDecimal(8),
                reader.IsDBNull(9) ? null : reader.GetDecimal(9),
                reader.IsDBNull(10) ? null : reader.GetInt32(10),
                reader.IsDBNull(11) ? null : reader.GetString(11),
                reader.IsDBNull(12) ? null : reader.GetString(12),
                reader.IsDBNull(13) ? null : reader.GetString(13),
                reader.GetFieldValue<DateTimeOffset>(14),
                reader.GetFieldValue<DateTimeOffset>(15),
                reader.GetInt32(16)));
        }

        return movimientos;
    }

    private static void Agregar(
        NpgsqlCommand command,
        string nombre,
        NpgsqlTypes.NpgsqlDbType tipo,
        object? valor)
    {
        command.Parameters.Add(new NpgsqlParameter(nombre, tipo) { Value = valor ?? DBNull.Value });
    }
}
