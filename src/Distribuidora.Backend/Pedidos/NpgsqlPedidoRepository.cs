using Distribuidora.Backend.Catalogo;
using Distribuidora.Backend.Precios;
using Npgsql;
using NpgsqlTypes;

namespace Distribuidora.Backend.Pedidos;

public enum AltaPedido
{
    Confirmada,
    NoEncontrado,

    /// <summary>
    /// El pedido dejó de estar en el estado que la operación necesitaba entre la
    /// validación y la escritura. La condición viaja dentro de la sentencia, así
    /// que dos operaciones simultáneas no aplican las dos.
    /// </summary>
    EstadoInvalido,

    ReferenciaInvalida
}

public interface IPedidoRepository
{
    Task<Pagina<Pedido>> BuscarAsync(FiltroPedidos filtro, CancellationToken cancellationToken = default);

    /// <summary>Cabecera con sus renglones tal como están guardados.</summary>
    Task<Pedido?> ObtenerAsync(int idPedido, CancellationToken cancellationToken = default);

    /// <summary>
    /// Borrador abierto de esa combinación, si lo hay. Es lo que hace que "nuevo
    /// pedido" devuelva el que ya estaba empezado en lugar de crear otro.
    /// </summary>
    Task<int?> BuscarBorradorAsync(
        int idCliente,
        int idSucursal,
        int idUsuario,
        CancellationToken cancellationToken = default);

    Task<(AltaPedido Estado, int? IdPedido)> CrearBorradorAsync(
        SolicitudPedido solicitud,
        int idLista,
        string moneda,
        int idUsuarioCreador,
        int? idVendedor,
        int? idPreventista,
        CancellationToken cancellationToken = default);

    Task<AltaPedido> ActualizarBorradorAsync(
        int idPedido,
        int? idDomicilioEntrega,
        DateOnly? fechaPrometida,
        string? observacion,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Agrega o reemplaza el renglón de una modalidad. El índice único de V018
    /// admite uno solo por modalidad, así que volver a agregar la misma pisa la
    /// cantidad en lugar de crear una segunda línea.
    /// </summary>
    Task<AltaPedido> GuardarRenglonAsync(
        int idPedido,
        RenglonPedido renglon,
        CancellationToken cancellationToken = default);

    Task<AltaPedido> QuitarRenglonAsync(
        int idPedido,
        int idRenglon,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Confirma el pedido en una sola transacción: escribe los importes
    /// recalculados, toma el número de la secuencia, copia la instantánea del
    /// cliente, del domicilio y de cada renglón, y cambia el estado.
    ///
    /// La instantánea se arma en SQL y no en memoria: son datos que ya están en
    /// la base y traerlos para volver a mandarlos solo agrega una ventana en la
    /// que podrían cambiar.
    /// </summary>
    Task<(AltaPedido Estado, string? Numero)> ConfirmarAsync(
        int idPedido,
        decimal total,
        IReadOnlyList<RenglonPedido> renglones,
        CancellationToken cancellationToken = default);

    Task<AltaPedido> CancelarAsync(
        int idPedido,
        int idUsuario,
        string motivo,
        CancellationToken cancellationToken = default);
}

public sealed class NpgsqlPedidoRepository : IPedidoRepository
{
    private const string ViolacionClaveForanea = "23503";

    private const string Cabecera = """
        p.id_pedido, p.numero, p.id_cliente, c.razon_social, p.id_sucursal, s.nombre,
        p.id_lista, p.canal, p.estado, p.id_usuario_creador, u.nombre_usuario,
        p.id_vendedor, p.id_preventista, p.id_domicilio_entrega, p.moneda, p.total,
        p.observacion, p.fecha_documento, p.fecha_prometida, p.fecha_confirmacion,
        p.fecha_cancelacion, p.motivo_cancelacion,
        p.razon_social_cliente, p.identificacion_cliente, p.domicilio_entrega,
        p.id_deposito_preparacion
        """;

    private const string DesdeCabecera = """
        FROM pedido p
        INNER JOIN cliente c ON c.id_cliente = p.id_cliente
        INNER JOIN sucursal s ON s.id_sucursal = p.id_sucursal
        INNER JOIN usuarios u ON u.id_usuario = p.id_usuario_creador
        """;

    private readonly NpgsqlDataSource dataSource;

    public NpgsqlPedidoRepository(NpgsqlDataSource dataSource)
    {
        this.dataSource = dataSource;
    }

    public async Task<Pagina<Pedido>> BuscarAsync(
        FiltroPedidos filtro,
        CancellationToken cancellationToken = default)
    {
        const string Condiciones = """
            WHERE (@numero IS NULL OR p.numero ILIKE '%' || @numero || '%')
              AND (@idCliente IS NULL OR p.id_cliente = @idCliente)
              AND (@idVendedor IS NULL OR p.id_vendedor = @idVendedor)
              AND (@idSucursal IS NULL OR p.id_sucursal = @idSucursal)
              AND (@canal IS NULL OR p.canal = @canal)
              AND (@estados IS NULL OR p.estado = ANY(@estados))
              AND (@desde IS NULL OR p.fecha_documento >= @desde)
              AND (@hasta IS NULL OR p.fecha_documento <= @hasta)
              AND (@permitidos IS NULL OR p.id_cliente = ANY(@permitidos))
            """;

        var pagina = Math.Max(filtro.Pagina, 1);
        var tamano = Math.Clamp(filtro.Tamano, 1, 200);

        await using var conteo = dataSource.CreateCommand($"SELECT count(*) {DesdeCabecera} {Condiciones};");
        Filtrar(conteo, filtro);
        var total = Convert.ToInt32(await conteo.ExecuteScalarAsync(cancellationToken));

        await using var command = dataSource.CreateCommand($"""
            SELECT {Cabecera}
            {DesdeCabecera}
            {Condiciones}
            ORDER BY p.fecha_documento DESC, p.id_pedido DESC
            LIMIT @tamano OFFSET @salto;
            """);
        Filtrar(command, filtro);
        command.Parameters.AddWithValue("tamano", tamano);
        command.Parameters.AddWithValue("salto", (pagina - 1) * tamano);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var pedidos = new List<Pedido>();
        while (await reader.ReadAsync(cancellationToken))
        {
            // La búsqueda no trae renglones: una bandeja de doscientos pedidos
            // con sus líneas es una consulta que nadie necesita.
            pedidos.Add(LeerCabecera(reader, Array.Empty<RenglonPedido>()));
        }

        return new Pagina<Pedido>(pedidos, total, pagina, tamano);
    }

    public async Task<Pedido?> ObtenerAsync(int idPedido, CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);

        Pedido cabecera;
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = $"SELECT {Cabecera} {DesdeCabecera} WHERE p.id_pedido = @id;";
            command.Parameters.AddWithValue("id", idPedido);

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                return null;
            }

            cabecera = LeerCabecera(reader, Array.Empty<RenglonPedido>());
        }

        await using var renglones = connection.CreateCommand();
        renglones.CommandText = """
            SELECT id_renglon, id_pedido, id_producto, id_presentacion, cantidad,
                   precio_unitario, subtotal, codigo_producto, nombre_producto,
                   sku_presentacion, nombre_presentacion, unidad, factor_aplicado, origen_precio
            FROM pedido_renglon
            WHERE id_pedido = @id
            ORDER BY id_renglon;
            """;
        renglones.Parameters.AddWithValue("id", idPedido);

        await using var lector = await renglones.ExecuteReaderAsync(cancellationToken);
        var lineas = new List<RenglonPedido>();
        while (await lector.ReadAsync(cancellationToken))
        {
            lineas.Add(new RenglonPedido(
                lector.GetInt32(0),
                lector.GetInt32(1),
                lector.GetInt32(2),
                lector.IsDBNull(3) ? null : lector.GetInt32(3),
                lector.GetDecimal(4),
                lector.GetDecimal(5),
                lector.GetDecimal(6),
                lector.IsDBNull(7) ? null : lector.GetString(7),
                lector.IsDBNull(8) ? null : lector.GetString(8),
                lector.IsDBNull(9) ? null : lector.GetString(9),
                lector.IsDBNull(10) ? null : lector.GetString(10),
                lector.IsDBNull(11) ? null : lector.GetString(11),
                lector.IsDBNull(12) ? null : lector.GetDecimal(12),
                lector.IsDBNull(13) ? null : Enum.Parse<OrigenPrecio>(lector.GetString(13), true),
                null));
        }

        return cabecera with { Renglones = lineas };
    }

    public async Task<int?> BuscarBorradorAsync(
        int idCliente,
        int idSucursal,
        int idUsuario,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT id_pedido FROM pedido
            WHERE id_cliente = @idCliente AND id_sucursal = @idSucursal
              AND id_usuario_creador = @idUsuario AND estado = 'BORRADOR';
            """);
        command.Parameters.AddWithValue("idCliente", idCliente);
        command.Parameters.AddWithValue("idSucursal", idSucursal);
        command.Parameters.AddWithValue("idUsuario", idUsuario);

        var resultado = await command.ExecuteScalarAsync(cancellationToken);
        return resultado is null ? null : (int)resultado;
    }

    public async Task<(AltaPedido Estado, int? IdPedido)> CrearBorradorAsync(
        SolicitudPedido solicitud,
        int idLista,
        string moneda,
        int idUsuarioCreador,
        int? idVendedor,
        int? idPreventista,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            INSERT INTO pedido (
                id_cliente, id_sucursal, id_lista, canal, id_usuario_creador,
                id_vendedor, id_preventista, id_domicilio_entrega, moneda,
                fecha_prometida, observacion)
            VALUES (@idCliente, @idSucursal, @idLista, @canal, @creador,
                    @vendedor, @preventista, @domicilio, @moneda, @prometida, @observacion)
            RETURNING id_pedido;
            """);
        command.Parameters.AddWithValue("idCliente", solicitud.IdCliente);
        command.Parameters.AddWithValue("idSucursal", solicitud.IdSucursal);
        command.Parameters.AddWithValue("idLista", idLista);
        command.Parameters.AddWithValue("canal", Canal(solicitud.Canal));
        command.Parameters.AddWithValue("creador", idUsuarioCreador);
        Agregar(command, "vendedor", NpgsqlDbType.Integer, idVendedor);
        Agregar(command, "preventista", NpgsqlDbType.Integer, idPreventista);
        Agregar(command, "domicilio", NpgsqlDbType.Integer, solicitud.IdDomicilioEntrega);
        command.Parameters.AddWithValue("moneda", moneda);
        Agregar(command, "prometida", NpgsqlDbType.Date, solicitud.FechaPrometida);
        Agregar(command, "observacion", NpgsqlDbType.Varchar, solicitud.Observacion);

        try
        {
            return (AltaPedido.Confirmada, (int)(await command.ExecuteScalarAsync(cancellationToken))!);
        }
        catch (PostgresException exception) when (exception.SqlState == ViolacionClaveForanea)
        {
            return (AltaPedido.ReferenciaInvalida, null);
        }
    }

    public async Task<AltaPedido> ActualizarBorradorAsync(
        int idPedido,
        int? idDomicilioEntrega,
        DateOnly? fechaPrometida,
        string? observacion,
        CancellationToken cancellationToken = default)
    {
        // Solo se edita lo que sigue en borrador: la condición va en la sentencia
        // para que una confirmación simultánea no quede pisada.
        await using var command = dataSource.CreateCommand("""
            UPDATE pedido
            SET id_domicilio_entrega = @domicilio,
                fecha_prometida = @prometida,
                observacion = @observacion
            WHERE id_pedido = @id AND estado = 'BORRADOR';
            """);
        command.Parameters.AddWithValue("id", idPedido);
        Agregar(command, "domicilio", NpgsqlDbType.Integer, idDomicilioEntrega);
        Agregar(command, "prometida", NpgsqlDbType.Date, fechaPrometida);
        Agregar(command, "observacion", NpgsqlDbType.Varchar, observacion);

        try
        {
            return await command.ExecuteNonQueryAsync(cancellationToken) > 0
                ? AltaPedido.Confirmada
                : AltaPedido.EstadoInvalido;
        }
        catch (PostgresException exception) when (exception.SqlState == ViolacionClaveForanea)
        {
            return AltaPedido.ReferenciaInvalida;
        }
    }

    public async Task<AltaPedido> GuardarRenglonAsync(
        int idPedido,
        RenglonPedido renglon,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        await using (var guarda = connection.CreateCommand())
        {
            guarda.Transaction = transaction;
            // El índice de unicidad es funcional sobre COALESCE(id_presentacion,
            // 0), así que ON CONFLICT no puede nombrarlo por columnas: se borra
            // la modalidad equivalente antes de insertar, igual que en
            // proveedor_producto de V012.
            guarda.CommandText = """
                DELETE FROM pedido_renglon
                WHERE id_pedido = @idPedido AND id_producto = @idProducto
                  AND COALESCE(id_presentacion, 0) = COALESCE(@idPresentacion, 0);

                INSERT INTO pedido_renglon (
                    id_pedido, id_producto, id_presentacion, cantidad, precio_unitario, subtotal)
                SELECT @idPedido, @idProducto, @idPresentacion, @cantidad, @precio, @subtotal
                WHERE EXISTS (
                    SELECT 1 FROM pedido WHERE id_pedido = @idPedido AND estado = 'BORRADOR');
                """;
            guarda.Parameters.AddWithValue("idPedido", idPedido);
            guarda.Parameters.AddWithValue("idProducto", renglon.IdProducto);
            Agregar(guarda, "idPresentacion", NpgsqlDbType.Integer, renglon.IdPresentacion);
            guarda.Parameters.AddWithValue("cantidad", renglon.Cantidad);
            guarda.Parameters.AddWithValue("precio", renglon.PrecioUnitario);
            guarda.Parameters.AddWithValue("subtotal", renglon.Subtotal);

            try
            {
                if (await guarda.ExecuteNonQueryAsync(cancellationToken) == 0)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    return AltaPedido.EstadoInvalido;
                }
            }
            catch (PostgresException exception) when (exception.SqlState == ViolacionClaveForanea)
            {
                await transaction.RollbackAsync(cancellationToken);
                return AltaPedido.ReferenciaInvalida;
            }
        }

        await ActualizarTotalAsync(connection, transaction, idPedido, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return AltaPedido.Confirmada;
    }

    public async Task<AltaPedido> QuitarRenglonAsync(
        int idPedido,
        int idRenglon,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        await using (var baja = connection.CreateCommand())
        {
            baja.Transaction = transaction;
            baja.CommandText = """
                DELETE FROM pedido_renglon r
                USING pedido p
                WHERE r.id_pedido = p.id_pedido
                  AND r.id_renglon = @idRenglon AND r.id_pedido = @idPedido
                  AND p.estado = 'BORRADOR';
                """;
            baja.Parameters.AddWithValue("idRenglon", idRenglon);
            baja.Parameters.AddWithValue("idPedido", idPedido);

            if (await baja.ExecuteNonQueryAsync(cancellationToken) == 0)
            {
                await transaction.RollbackAsync(cancellationToken);
                return AltaPedido.NoEncontrado;
            }
        }

        await ActualizarTotalAsync(connection, transaction, idPedido, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return AltaPedido.Confirmada;
    }

    public async Task<(AltaPedido Estado, string? Numero)> ConfirmarAsync(
        int idPedido,
        decimal total,
        IReadOnlyList<RenglonPedido> renglones,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        // Los importes recalculados se escriben antes de congelar: lo que queda
        // guardado es lo que el servidor resolvió, no lo que el borrador traía.
        foreach (var renglon in renglones)
        {
            await using var actualiza = connection.CreateCommand();
            actualiza.Transaction = transaction;
            actualiza.CommandText = """
                UPDATE pedido_renglon
                SET precio_unitario = @precio, subtotal = @subtotal, origen_precio = @origen
                WHERE id_renglon = @id;
                """;
            actualiza.Parameters.AddWithValue("id", renglon.IdRenglon);
            actualiza.Parameters.AddWithValue("precio", renglon.PrecioUnitario);
            actualiza.Parameters.AddWithValue("subtotal", renglon.Subtotal);
            Agregar(
                actualiza,
                "origen",
                NpgsqlDbType.Varchar,
                renglon.OrigenPrecio?.ToString().ToUpperInvariant());
            await actualiza.ExecuteNonQueryAsync(cancellationToken);
        }

        // Instantánea de cada renglón. La unidad y el factor salen del catálogo:
        // con presentación, de la presentación; a granel, de la unidad base del
        // producto con factor 1.
        //
        // La presentación se resuelve con subconsultas correlacionadas y no con
        // un LEFT JOIN en el FROM: PostgreSQL no deja referenciar la tabla que se
        // está actualizando dentro de una condición de join.
        await using (var instantanea = connection.CreateCommand())
        {
            instantanea.Transaction = transaction;
            instantanea.CommandText = """
                UPDATE pedido_renglon r
                SET codigo_producto = pr.codigo,
                    nombre_producto = pr.nombre,
                    sku_presentacion = (
                        SELECT sku FROM presentacion WHERE id_presentacion = r.id_presentacion),
                    nombre_presentacion = (
                        SELECT nombre FROM presentacion WHERE id_presentacion = r.id_presentacion),
                    unidad = COALESCE(
                        (SELECT um.codigo
                         FROM presentacion pres
                         INNER JOIN unidad_medida um ON um.id_unidad = pres.id_unidad_contenida
                         WHERE pres.id_presentacion = r.id_presentacion),
                        (SELECT um.codigo FROM unidad_medida um WHERE um.id_unidad = pr.id_unidad_base)),
                    factor_aplicado = COALESCE(
                        (SELECT factor_base FROM presentacion WHERE id_presentacion = r.id_presentacion),
                        1)
                FROM producto pr
                WHERE pr.id_producto = r.id_producto AND r.id_pedido = @id;
                """;
            instantanea.Parameters.AddWithValue("id", idPedido);
            await instantanea.ExecuteNonQueryAsync(cancellationToken);
        }

        string numero;
        await using (var confirma = connection.CreateCommand())
        {
            confirma.Transaction = transaction;
            // El número sale de la secuencia dentro de la misma sentencia que
            // cambia el estado, y la condición sobre BORRADOR impide que dos
            // confirmaciones simultáneas numeren el mismo pedido dos veces.
            confirma.CommandText = """
                UPDATE pedido p
                SET numero = 'PED-' || LPAD(nextval('seq_pedido')::text, 8, '0'),
                    estado = 'INGRESADO',
                    total = @total,
                    fecha_confirmacion = NOW(),
                    razon_social_cliente = c.razon_social,
                    identificacion_cliente = NULLIF(
                        TRIM(COALESCE(c.tipo_identificacion, '') || ' ' ||
                             COALESCE(c.numero_identificacion, '')), ''),
                    domicilio_entrega = TRIM(
                        d.calle || ' ' || COALESCE(d.numero, '') || ' ' ||
                        COALESCE(d.piso, '') || ' ' || COALESCE(d.departamento, '') || ', ' ||
                        d.localidad || COALESCE(', ' || d.provincia, '') ||
                        COALESCE(' (' || d.codigo_postal || ')', ''))
                FROM cliente c, domicilio_cliente d
                WHERE p.id_pedido = @id
                  AND p.estado = 'BORRADOR'
                  AND c.id_cliente = p.id_cliente
                  AND d.id_domicilio = p.id_domicilio_entrega
                RETURNING p.numero;
                """;
            confirma.Parameters.AddWithValue("id", idPedido);
            confirma.Parameters.AddWithValue("total", total);

            var resultado = await confirma.ExecuteScalarAsync(cancellationToken);
            if (resultado is null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return (AltaPedido.EstadoInvalido, null);
            }

            numero = (string)resultado;
        }

        await transaction.CommitAsync(cancellationToken);
        return (AltaPedido.Confirmada, numero);
    }

    public async Task<AltaPedido> CancelarAsync(
        int idPedido,
        int idUsuario,
        string motivo,
        CancellationToken cancellationToken = default)
    {
        // Un pedido ya cancelado no se vuelve a cancelar, y uno aprobado tampoco
        // se cancela por acá: eso es US017.
        await using var command = dataSource.CreateCommand("""
            UPDATE pedido
            SET estado = 'CANCELADO',
                fecha_cancelacion = NOW(),
                id_usuario_cancela = @idUsuario,
                motivo_cancelacion = @motivo
            WHERE id_pedido = @id AND estado IN ('BORRADOR', 'INGRESADO');
            """);
        command.Parameters.AddWithValue("id", idPedido);
        command.Parameters.AddWithValue("idUsuario", idUsuario);
        command.Parameters.AddWithValue("motivo", motivo);

        return await command.ExecuteNonQueryAsync(cancellationToken) > 0
            ? AltaPedido.Confirmada
            : AltaPedido.EstadoInvalido;
    }

    /// <summary>
    /// El total de un borrador es la suma de sus renglones y lo mantiene la base:
    /// calcularlo en el servicio abriría la puerta a que quede desalineado
    /// después de una operación que alguien olvidó cerrar.
    /// </summary>
    private static async Task ActualizarTotalAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        int idPedido,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            UPDATE pedido
            SET total = COALESCE(
                (SELECT SUM(subtotal) FROM pedido_renglon WHERE id_pedido = @id), 0)
            WHERE id_pedido = @id;
            """;
        command.Parameters.AddWithValue("id", idPedido);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static string Canal(CanalPedido canal)
    {
        return canal switch
        {
            CanalPedido.WebCore => "WEB_CORE",
            CanalPedido.WebB2B => "WEB_B2B",
            _ => "MOBILE"
        };
    }

    private static CanalPedido LeerCanal(string canal)
    {
        return canal switch
        {
            "WEB_CORE" => CanalPedido.WebCore,
            "WEB_B2B" => CanalPedido.WebB2B,
            _ => CanalPedido.Mobile
        };
    }

    private static void Filtrar(NpgsqlCommand command, FiltroPedidos filtro)
    {
        Agregar(
            command,
            "numero",
            NpgsqlDbType.Varchar,
            string.IsNullOrWhiteSpace(filtro.Numero) ? null : filtro.Numero.Trim());
        Agregar(command, "idCliente", NpgsqlDbType.Integer, filtro.IdCliente);
        Agregar(command, "idVendedor", NpgsqlDbType.Integer, filtro.IdVendedor);
        Agregar(command, "idSucursal", NpgsqlDbType.Integer, filtro.IdSucursal);
        Agregar(command, "canal", NpgsqlDbType.Varchar, filtro.Canal is null ? null : Canal(filtro.Canal.Value));
        // Vacío se trata como ausencia de filtro y no como "ningún estado": una
        // lista vacía llega de un formulario que no eligió nada, y devolver cero
        // pedidos ahí sería contestar a una pregunta que nadie hizo.
        Agregar(
            command,
            "estados",
            NpgsqlDbType.Array | NpgsqlDbType.Varchar,
            filtro.Estados is { Count: > 0 } estados ? estados.ToArray() : null);
        Agregar(command, "desde", NpgsqlDbType.TimestampTz, filtro.Desde);
        Agregar(command, "hasta", NpgsqlDbType.TimestampTz, filtro.Hasta);

        // Un arreglo vacío no cotiza contra nada, que es exactamente lo que tiene
        // que pasar con una cartera sin clientes. El nulo es la ausencia de
        // límite, y la condición lo distingue con IS NULL.
        Agregar(
            command,
            "permitidos",
            NpgsqlDbType.Array | NpgsqlDbType.Integer,
            filtro.ClientesPermitidos?.ToArray());
    }

    private static Pedido LeerCabecera(NpgsqlDataReader reader, IReadOnlyList<RenglonPedido> renglones)
    {
        return new Pedido(
            reader.GetInt32(0),
            reader.IsDBNull(1) ? null : reader.GetString(1),
            reader.GetInt32(2),
            reader.GetString(3),
            reader.GetInt32(4),
            reader.GetString(5),
            reader.GetInt32(6),
            LeerCanal(reader.GetString(7)),
            reader.GetString(8),
            reader.GetInt32(9),
            reader.GetString(10),
            reader.IsDBNull(11) ? null : reader.GetInt32(11),
            reader.IsDBNull(12) ? null : reader.GetInt32(12),
            reader.IsDBNull(13) ? null : reader.GetInt32(13),
            reader.GetString(14),
            reader.GetDecimal(15),
            reader.IsDBNull(16) ? null : reader.GetString(16),
            reader.GetFieldValue<DateTimeOffset>(17),
            reader.IsDBNull(18) ? null : DateOnly.FromDateTime(reader.GetDateTime(18)),
            reader.IsDBNull(19) ? null : reader.GetFieldValue<DateTimeOffset>(19),
            reader.IsDBNull(20) ? null : reader.GetFieldValue<DateTimeOffset>(20),
            reader.IsDBNull(21) ? null : reader.GetString(21),
            reader.IsDBNull(22) ? null : reader.GetString(22),
            reader.IsDBNull(23) ? null : reader.GetString(23),
            reader.IsDBNull(24) ? null : reader.GetString(24),
            reader.IsDBNull(25) ? null : reader.GetInt32(25),
            renglones);
    }

    private static void Agregar(NpgsqlCommand command, string nombre, NpgsqlDbType tipo, object? valor)
    {
        command.Parameters.Add(new NpgsqlParameter(nombre, tipo) { Value = valor ?? DBNull.Value });
    }
}
