using Distribuidora.Backend.Catalogo;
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
    StockInsuficiente,

    /// <summary>
    /// El egreso del despacho no encontró la mercadería en un estado físico
    /// consumible: por ejemplo, packs cerrados donde hacían falta unidades
    /// sueltas. Abrir el mínimo necesario durante la preparación es la tercera
    /// entrega; hasta entonces el despacho lo informa en lugar de improvisarlo.
    /// </summary>
    ComposicionInsuficiente,

    /// <summary>
    /// Ningún renglón se puede cumplir, ni siquiera reducido. No hay propuesta
    /// que ofrecer: el pedido se cancela por falta de stock.
    /// </summary>
    SinStock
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

    /// <summary>
    /// Cambia el estado del pedido dentro del ciclo logístico sin tocar
    /// inventario. Sirve para arrancar y confirmar la preparación, que son
    /// transiciones puras: lo que se separa físicamente se registra en la tercera
    /// entrega.
    /// </summary>
    Task<AltaLogistica> TransicionarAsync(
        int idPedido,
        string estadoDestino,
        IReadOnlyCollection<string> estadosOrigen,
        int idUsuario,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Confirma la preparación separando físicamente cada renglón: abre en
    /// cascada los empaques mínimos necesarios para que el depósito quede con la
    /// mercadería en la forma que el despacho necesita.
    ///
    /// O se separa el pedido entero o no se abre nada. Abrir es irreversible, así
    /// que una preparación a medias dejaría cajas rotas para un pedido que nunca
    /// salió.
    /// </summary>
    Task<(AltaLogistica Estado, IReadOnlyList<Apertura> Aperturas)> PrepararAsync(
        int idPedido,
        int idUsuario,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Qué se separó realmente. Es lo que el despacho egresa: cuando hubo
    /// sustitución por equivalencia, no coincide con lo que el pedido pidió.
    /// </summary>
    Task<IReadOnlyList<PreparacionRenglon>> ListarPreparacionAsync(
        int idPedido,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Cancela un pedido del ciclo logístico y libera sus reservas activas. La
    /// existencia física no cambia: liberar es dejar de prometer, no devolver.
    /// </summary>
    Task<AltaLogistica> CancelarAsync(
        int idPedido,
        int idUsuario,
        string motivo,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Despacha el pedido: consume sus reservas y genera los egresos, todo en una
    /// transacción. Si falla el egreso de un renglón no se despacha ninguno ni se
    /// libera nada, que es lo que la historia pide.
    /// </summary>
    Task<(AltaLogistica Estado, IReadOnlyList<long> Movimientos)> DespacharAsync(
        int idPedido,
        int idUsuario,
        IReadOnlyList<(SolicitudMovimiento Solicitud, EfectoComposicion Efecto)> egresos,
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
    private readonly IAplicadorMovimientos aplicador;

    public NpgsqlReservaRepository(NpgsqlDataSource dataSource, IAplicadorMovimientos aplicador)
    {
        this.dataSource = dataSource;
        this.aplicador = aplicador;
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

    public async Task<AltaLogistica> TransicionarAsync(
        int idPedido,
        string estadoDestino,
        IReadOnlyCollection<string> estadosOrigen,
        int idUsuario,
        CancellationToken cancellationToken = default)
    {
        // La preparación registra quién la arrancó y cuándo se confirmó. Solo se
        // escribe al confirmar: mientras está en curso, la fecha diría cuándo
        // empezó y la columna se llama fecha_preparacion.
        var sello = estadoDestino == EstadosLogisticos.Preparado
            ? ", fecha_preparacion = NOW(), id_usuario_prepara = @idUsuario"
            : string.Empty;

        await using var command = dataSource.CreateCommand($"""
            UPDATE pedido
            SET estado = @destino{sello}
            WHERE id_pedido = @idPedido AND estado = ANY(@origenes);
            """);
        command.Parameters.AddWithValue("idPedido", idPedido);
        command.Parameters.AddWithValue("destino", estadoDestino);
        command.Parameters.AddWithValue("origenes", estadosOrigen.ToArray());

        if (sello.Length > 0)
        {
            command.Parameters.AddWithValue("idUsuario", idUsuario);
        }

        return await command.ExecuteNonQueryAsync(cancellationToken) == 0
            ? AltaLogistica.EstadoInvalido
            : AltaLogistica.Confirmada;
    }

    public async Task<(AltaLogistica Estado, IReadOnlyList<Apertura> Aperturas)> PrepararAsync(
        int idPedido,
        int idUsuario,
        CancellationToken cancellationToken = default)
    {
        var sinAperturas = Array.Empty<Apertura>();

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        int idDeposito;
        await using (var transicion = connection.CreateCommand())
        {
            transicion.Transaction = transaction;
            transicion.CommandText = """
                UPDATE pedido
                SET estado = 'PREPARADO',
                    fecha_preparacion = NOW(),
                    id_usuario_prepara = @idUsuario
                WHERE id_pedido = @idPedido AND estado = 'EN_PREPARACION'
                RETURNING id_deposito_preparacion;
                """;
            transicion.Parameters.AddWithValue("idPedido", idPedido);
            transicion.Parameters.AddWithValue("idUsuario", idUsuario);

            if (await transicion.ExecuteScalarAsync(cancellationToken) is not int deposito)
            {
                await transaction.RollbackAsync(cancellationToken);
                return (AltaLogistica.EstadoInvalido, sinAperturas);
            }

            idDeposito = deposito;
        }

        var renglones = await LeerRenglonesAsync(connection, transaction, idPedido, cancellationToken);
        var ejecutadas = new List<Apertura>();

        // Los productos se resuelven de a uno, pero la disponibilidad se lleva por
        // producto a lo largo de todos sus renglones: lo que sobra al abrir para
        // el primero alcanza para el segundo, y así no se abren dos cajas donde
        // alcanzaba una.
        foreach (var grupo in renglones.GroupBy(r => r.IdProducto))
        {
            var tipoFisico = await LeerTipoFisicoAsync(
                connection, transaction, grupo.Key, cancellationToken);

            // Un producto simple no tiene desglose físico: no hay nada que
            // separar, solo cantidad base. Se registra igual, para que el
            // despacho lea siempre de la misma tabla.
            if (tipoFisico == TiposFisicos.Simple)
            {
                foreach (var renglon in grupo)
                {
                    await RegistrarPreparacionAsync(
                        connection, transaction, renglon, idDeposito,
                        null, renglon.CantidadBase, false, idUsuario, cancellationToken);
                }

                continue;
            }

            if (tipoFisico == TiposFisicos.Granel)
            {
                var necesario = grupo.Sum(r => r.CantidadBase);
                if (!await PrepararGranelAsync(
                        connection, transaction, grupo.Key, idDeposito, necesario,
                        idUsuario, idPedido, cancellationToken))
                {
                    await transaction.RollbackAsync(cancellationToken);
                    return (AltaLogistica.ComposicionInsuficiente, sinAperturas);
                }

                foreach (var renglon in grupo)
                {
                    await RegistrarPreparacionAsync(
                        connection, transaction, renglon, idDeposito,
                        null, renglon.CantidadBase, false, idUsuario, cancellationToken);
                }

                continue;
            }

            var cadena = await LeerCadenaAsync(
                connection, transaction, grupo.Key, cancellationToken);

            if (cadena.Count == 0)
            {
                continue;
            }

            var disponible = await LeerComposicionAsync(
                connection, transaction, grupo.Key, idDeposito, cadena, cancellationToken);

            foreach (var renglon in grupo)
            {
                // Sin presentación es granel dentro de un producto que además
                // tiene empaques: no lo resuelve esta pasada.
                if (renglon.IdPresentacion is not { } idPresentacion)
                {
                    continue;
                }

                var plan = ResolutorSeparacion.Resolver(
                    cadena, disponible, idPresentacion, renglon.Cantidad);

                if (!plan.EsPosible)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    return (AltaLogistica.ComposicionInsuficiente, sinAperturas);
                }

                foreach (var apertura in plan.Aperturas)
                {
                    var estado = await aplicador.AbrirEmpaqueEnTransaccionAsync(
                        connection,
                        transaction,
                        SolicitudApertura(grupo.Key, idDeposito, apertura, cadena, idUsuario, idPedido),
                        apertura.IdPresentacionPadre,
                        apertura.CantidadPadre,
                        apertura.IdPresentacionHija,
                        apertura.CantidadHijaPorPadre,
                        apertura.HijaEsBase,
                        cancellationToken);

                    if (estado != ResultadoRegistro.Confirmado)
                    {
                        // Abrir es irreversible, así que una preparación a medias
                        // dejaría cajas rotas para un pedido que nunca salió.
                        await transaction.RollbackAsync(cancellationToken);
                        return (AltaLogistica.ComposicionInsuficiente, sinAperturas);
                    }

                    ejecutadas.Add(apertura);
                }

                await RegistrarPreparacionAsync(
                    connection, transaction, renglon, idDeposito,
                    plan.IdPresentacionEntregada, plan.CantidadEntregada,
                    plan.EsSustitucion, idUsuario, cancellationToken);
            }
        }

        await transaction.CommitAsync(cancellationToken);
        return (AltaLogistica.Confirmada, ejecutadas);
    }

    /// <summary>
    /// Separa un renglón de granel abriendo los contenedores mínimos.
    ///
    /// Se consume primero el remanente de lo ya abierto: un contenedor a medias es
    /// mercadería que se echa a perder si se la deja para después, y abrir otro
    /// teniendo uno empezado multiplica las puntas abiertas sin necesidad.
    ///
    /// El remanente se conserva por contenedor y no se junta en una bolsa común.
    /// Es lo que la historia pide y lo que US019 va a necesitar: dos contenedores
    /// abiertos pueden ser de lotes distintos.
    /// </summary>
    private async Task<bool> PrepararGranelAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        int idProducto,
        int idDeposito,
        decimal necesario,
        int idUsuario,
        int idPedido,
        CancellationToken cancellationToken)
    {
        decimal abierto;
        await using (var disponible = connection.CreateCommand())
        {
            disponible.Transaction = transaction;
            disponible.CommandText = """
                SELECT COALESCE(SUM(remanente), 0)
                FROM contenedor_granel
                WHERE id_producto = @idProducto AND id_deposito = @idDeposito
                  AND estado = 'ABIERTO';
                """;
            disponible.Parameters.AddWithValue("idProducto", idProducto);
            disponible.Parameters.AddWithValue("idDeposito", idDeposito);
            abierto = (decimal)(await disponible.ExecuteScalarAsync(cancellationToken))!;
        }

        var falta = necesario - abierto;
        if (falta <= 0)
        {
            return true;
        }

        var cerrados = new List<(long Id, decimal Contenido, int IdPresentacion)>();
        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            // FOR UPDATE: dos preparaciones simultáneas del mismo producto no
            // pueden elegir el mismo contenedor para abrir.
            command.CommandText = """
                SELECT id_contenedor, remanente, id_presentacion
                FROM contenedor_granel
                WHERE id_producto = @idProducto AND id_deposito = @idDeposito
                  AND estado = 'CERRADO'
                ORDER BY id_contenedor
                FOR UPDATE;
                """;
            command.Parameters.AddWithValue("idProducto", idProducto);
            command.Parameters.AddWithValue("idDeposito", idDeposito);

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                cerrados.Add((reader.GetInt64(0), reader.GetDecimal(1), reader.GetInt32(2)));
            }
        }

        foreach (var (id, contenido, idPresentacion) in cerrados)
        {
            if (falta <= 0)
            {
                break;
            }

            var (estado, remanente) = await aplicador.AbrirContenedorEnTransaccionAsync(
                connection,
                transaction,
                new SolicitudMovimiento(
                    idProducto,
                    idDeposito,
                    TiposMovimiento.Apertura,
                    contenido,
                    idPresentacion,
                    1m,
                    contenido,
                    null,
                    "Apertura automática de contenedor durante la preparación",
                    "PEDIDO",
                    idPedido.ToString(),
                    DateTimeOffset.UtcNow,
                    idUsuario),
                id,
                cancellationToken);

            if (estado != ResultadoRegistro.Confirmado)
            {
                return false;
            }

            falta -= remanente;
        }

        return falta <= 0;
    }

    private static async Task<string> LeerTipoFisicoAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        int idProducto,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT tipo_fisico FROM producto WHERE id_producto = @idProducto;";
        command.Parameters.AddWithValue("idProducto", idProducto);

        return (string)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    /// <summary>
    /// El movimiento que deja rastro de la apertura. La cantidad base no cambia
    /// -- abrir no crea ni destruye mercadería -- pero sin el movimiento nadie
    /// puede explicar después por qué la composición del depósito es distinta.
    /// </summary>
    private static SolicitudMovimiento SolicitudApertura(
        int idProducto,
        int idDeposito,
        Apertura apertura,
        IReadOnlyDictionary<int, NivelEmpaque> cadena,
        int idUsuario,
        int idPedido)
    {
        var factor = cadena[apertura.IdPresentacionPadre].FactorBase;

        return new SolicitudMovimiento(
            idProducto,
            idDeposito,
            TiposMovimiento.Apertura,
            apertura.CantidadPadre * factor,
            apertura.IdPresentacionPadre,
            apertura.CantidadPadre,
            factor,
            null,
            "Apertura automática durante la preparación",
            "PEDIDO",
            idPedido.ToString(),
            DateTimeOffset.UtcNow,
            idUsuario);
    }

    /// <summary>
    /// Un renglón a separar. <c>CantidadBase</c> viene con el factor congelado en
    /// la instantánea de US016, igual que la reserva: es lo que se le prometió al
    /// cliente y lo que el despacho tiene que egresar.
    /// </summary>
    private sealed record RenglonAPreparar(
        int IdRenglon,
        int IdProducto,
        int? IdPresentacion,
        decimal Cantidad,
        decimal CantidadBase);

    private static async Task<IReadOnlyList<RenglonAPreparar>> LeerRenglonesAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        int idPedido,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT id_renglon, id_producto, id_presentacion, cantidad,
                   cantidad * COALESCE(factor_aplicado, 1)
            FROM pedido_renglon
            WHERE id_pedido = @idPedido
            ORDER BY id_renglon;
            """;
        command.Parameters.AddWithValue("idPedido", idPedido);

        var renglones = new List<RenglonAPreparar>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            renglones.Add(new RenglonAPreparar(
                reader.GetInt32(0),
                reader.GetInt32(1),
                reader.IsDBNull(2) ? null : reader.GetInt32(2),
                reader.GetDecimal(3),
                reader.GetDecimal(4)));
        }

        return renglones;
    }

    /// <summary>
    /// Registra qué se separó realmente para un renglón. Lo pedido y lo entregado
    /// van lado a lado: con solo lo entregado, el comprobante no podría explicar
    /// por qué el cliente pidió un pack y recibió seis unidades.
    /// </summary>
    private static async Task RegistrarPreparacionAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        RenglonAPreparar renglon,
        int idDeposito,
        int? idPresentacionEntregada,
        decimal cantidadEntregada,
        bool esSustitucion,
        int idUsuario,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO preparacion_renglon (
                id_pedido, id_renglon, id_producto, id_deposito,
                id_presentacion_pedida, cantidad_pedida,
                id_presentacion_entregada, cantidad_entregada, cantidad_base,
                es_sustitucion, id_usuario)
            SELECT r.id_pedido, r.id_renglon, r.id_producto, @idDeposito,
                   r.id_presentacion, r.cantidad,
                   @entregada, @cantidadEntregada, @cantidadBase,
                   @esSustitucion, @idUsuario
            FROM pedido_renglon r
            WHERE r.id_renglon = @idRenglon;
            """;
        command.Parameters.AddWithValue("idRenglon", renglon.IdRenglon);
        command.Parameters.AddWithValue("idDeposito", idDeposito);
        command.Parameters.AddWithValue("cantidadEntregada", cantidadEntregada);
        command.Parameters.AddWithValue("cantidadBase", renglon.CantidadBase);
        command.Parameters.AddWithValue("esSustitucion", esSustitucion);
        command.Parameters.AddWithValue("idUsuario", idUsuario);
        command.Parameters.Add(new NpgsqlParameter("entregada", NpgsqlTypes.NpgsqlDbType.Integer)
        {
            Value = idPresentacionEntregada.HasValue
                ? idPresentacionEntregada.Value
                : DBNull.Value
        });

        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>
    /// La cadena de empaques del producto, de la unidad hacia arriba. Cada nivel
    /// sabe quién es su padre y cuántos hijos entrega abrirlo.
    /// </summary>
    private static async Task<IReadOnlyDictionary<int, NivelEmpaque>> LeerCadenaAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        int idProducto,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT pr.id_presentacion, pr.es_base, pr.factor_base,
                   cp.id_presentacion_padre, cp.cantidad, pr.controla_cerrada
            FROM presentacion pr
            LEFT JOIN composicion_presentacion cp
                   ON cp.id_presentacion_hija = pr.id_presentacion
            INNER JOIN producto p ON p.id_producto = pr.id_producto
            WHERE pr.id_producto = @idProducto
              AND pr.activo
              AND p.tipo_fisico = 'UNITARIO_EMPAQUETADO';
            """;
        command.Parameters.AddWithValue("idProducto", idProducto);

        var cadena = new Dictionary<int, NivelEmpaque>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var idPresentacion = reader.GetInt32(0);
            cadena[idPresentacion] = new NivelEmpaque(
                idPresentacion,
                reader.GetBoolean(1),
                reader.GetDecimal(2),
                reader.IsDBNull(3) ? null : reader.GetInt32(3),
                reader.IsDBNull(4) ? 0m : reader.GetDecimal(4),
                reader.GetBoolean(5));
        }

        return cadena;
    }

    /// <summary>
    /// Qué hay físicamente, en la forma que el resolutor entiende: la base cuenta
    /// lo suelto y el resto cuenta lo cerrado. Un empaque abierto dejó de existir
    /// como empaque cuando se lo abrió, así que no aparece por su cuenta.
    /// </summary>
    private static async Task<IDictionary<int, decimal>> LeerComposicionAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        int idProducto,
        int idDeposito,
        IReadOnlyDictionary<int, NivelEmpaque> cadena,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT id_presentacion, estado, cantidad
            FROM existencia_empaque
            WHERE id_producto = @idProducto AND id_deposito = @idDeposito AND cantidad > 0;
            """;
        command.Parameters.AddWithValue("idProducto", idProducto);
        command.Parameters.AddWithValue("idDeposito", idDeposito);

        var disponible = new Dictionary<int, decimal>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var idPresentacion = reader.GetInt32(0);
            var estado = reader.GetString(1);

            if (!cadena.TryGetValue(idPresentacion, out var nivel))
            {
                continue;
            }

            var esperado = nivel.EsBase ? EstadosEmpaque.Suelto : EstadosEmpaque.Cerrado;
            if (estado != esperado)
            {
                continue;
            }

            disponible[idPresentacion] = reader.GetDecimal(2);
        }

        return disponible;
    }

    public async Task<IReadOnlyList<PreparacionRenglon>> ListarPreparacionAsync(
        int idPedido,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT id_preparacion, id_pedido, id_renglon, id_producto, id_deposito,
                   id_presentacion_pedida, cantidad_pedida,
                   id_presentacion_entregada, cantidad_entregada, cantidad_base,
                   es_sustitucion
            FROM preparacion_renglon
            WHERE id_pedido = @idPedido
            ORDER BY id_preparacion;
            """);
        command.Parameters.AddWithValue("idPedido", idPedido);

        var filas = new List<PreparacionRenglon>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            filas.Add(new PreparacionRenglon(
                reader.GetInt32(0),
                reader.GetInt32(1),
                reader.GetInt32(2),
                reader.GetInt32(3),
                reader.GetInt32(4),
                reader.IsDBNull(5) ? null : reader.GetInt32(5),
                reader.GetDecimal(6),
                reader.IsDBNull(7) ? null : reader.GetInt32(7),
                reader.GetDecimal(8),
                reader.GetDecimal(9),
                reader.GetBoolean(10)));
        }

        return filas;
    }

    public async Task<AltaLogistica> CancelarAsync(
        int idPedido,
        int idUsuario,
        string motivo,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        await using (var cancelacion = connection.CreateCommand())
        {
            cancelacion.Transaction = transaction;
            // Un pedido despachado ya no se cancela: el egreso salió y revertirlo
            // es una devolución, que es otra historia.
            cancelacion.CommandText = """
                UPDATE pedido
                SET estado = 'CANCELADO',
                    fecha_cancelacion = NOW(),
                    id_usuario_cancela = @idUsuario,
                    motivo_cancelacion = @motivo
                WHERE id_pedido = @idPedido
                  AND estado IN ('APROBADO', 'EN_PREPARACION', 'PREPARADO');
                """;
            cancelacion.Parameters.AddWithValue("idPedido", idPedido);
            cancelacion.Parameters.AddWithValue("idUsuario", idUsuario);
            cancelacion.Parameters.AddWithValue("motivo", motivo);

            if (await cancelacion.ExecuteNonQueryAsync(cancellationToken) == 0)
            {
                await transaction.RollbackAsync(cancellationToken);
                return AltaLogistica.EstadoInvalido;
            }
        }

        await using (var liberacion = connection.CreateCommand())
        {
            liberacion.Transaction = transaction;
            liberacion.CommandText = """
                UPDATE reserva
                SET estado = 'LIBERADA', fecha_estado = NOW(), motivo_liberacion = @motivo
                WHERE id_pedido = @idPedido AND estado = 'ACTIVA';
                """;
            liberacion.Parameters.AddWithValue("idPedido", idPedido);
            liberacion.Parameters.AddWithValue("motivo", motivo);
            await liberacion.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return AltaLogistica.Confirmada;
    }

    public async Task<(AltaLogistica Estado, IReadOnlyList<long> Movimientos)> DespacharAsync(
        int idPedido,
        int idUsuario,
        IReadOnlyList<(SolicitudMovimiento Solicitud, EfectoComposicion Efecto)> egresos,
        CancellationToken cancellationToken = default)
    {
        var sinMovimientos = Array.Empty<long>();

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        // La transición va primero, como en la aprobación: de dos despachos
        // simultáneos solo uno encuentra el pedido preparado, y el otro sale sin
        // haber egresado nada.
        await using (var despacho = connection.CreateCommand())
        {
            despacho.Transaction = transaction;
            despacho.CommandText = """
                UPDATE pedido
                SET estado = 'DESPACHADO',
                    fecha_despacho = NOW(),
                    id_usuario_despacha = @idUsuario
                WHERE id_pedido = @idPedido AND estado = 'PREPARADO';
                """;
            despacho.Parameters.AddWithValue("idPedido", idPedido);
            despacho.Parameters.AddWithValue("idUsuario", idUsuario);

            if (await despacho.ExecuteNonQueryAsync(cancellationToken) == 0)
            {
                await transaction.RollbackAsync(cancellationToken);
                return (AltaLogistica.EstadoInvalido, sinMovimientos);
            }
        }

        // Las reservas se consumen **antes** de egresar, y eso no es cosmético:
        // el aplicador de US012 rechaza una salida que deje la existencia por
        // debajo de lo reservado. Si el pedido egresara con sus propias reservas
        // todavía activas, se bloquearía a sí mismo.
        await using (var consumo = connection.CreateCommand())
        {
            consumo.Transaction = transaction;
            consumo.CommandText = """
                UPDATE reserva
                SET estado = 'CONSUMIDA', fecha_estado = NOW()
                WHERE id_pedido = @idPedido AND estado = 'ACTIVA';
                """;
            consumo.Parameters.AddWithValue("idPedido", idPedido);
            await consumo.ExecuteNonQueryAsync(cancellationToken);
        }

        var movimientos = new List<long>();
        foreach (var (solicitud, efecto) in egresos)
        {
            var (estado, movimiento) = await aplicador.AplicarEnTransaccionAsync(
                connection, transaction, solicitud, efecto, cancellationToken);

            if (estado != ResultadoRegistro.Confirmado)
            {
                // Ni un renglón despachado ni una reserva liberada a medias.
                await transaction.RollbackAsync(cancellationToken);
                return (
                    estado == ResultadoRegistro.ComposicionInsuficiente
                        ? AltaLogistica.ComposicionInsuficiente
                        : AltaLogistica.StockInsuficiente,
                    sinMovimientos);
            }

            movimientos.Add(movimiento!.IdMovimiento);
        }

        await transaction.CommitAsync(cancellationToken);
        return (AltaLogistica.Confirmada, movimientos);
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
