using Distribuidora.Backend.Catalogo;
using Npgsql;
using NpgsqlTypes;

namespace Distribuidora.Backend.Clientes;

public sealed class NpgsqlClienteRepository : IClienteRepository
{
    private const string ViolacionUnicidad = "23505";
    private const string ViolacionClaveForanea = "23503";
    private const string IndiceIdentificacion = "idx_cliente_identificacion_activa";

    private const string Columnas = """
        c.id_cliente, c.codigo, c.razon_social, c.nombre_comercial,
        c.tipo_identificacion, c.numero_identificacion, c.numero_normalizado,
        c.id_lista, c.activo, c.fecha_alta
        """;

    private readonly NpgsqlDataSource dataSource;

    public NpgsqlClienteRepository(NpgsqlDataSource dataSource)
    {
        this.dataSource = dataSource;
    }

    public async Task<Pagina<ClienteDeGrilla>> BuscarAsync(
        FiltroClientes filtro,
        CancellationToken cancellationToken = default)
    {
        // El vendedor vigente sale de una subconsulta lateral y no de un JOIN:
        // un cliente puede tener varias asignaciones históricas y un JOIN
        // duplicaría la fila por cada una.
        const string Condiciones = """
            FROM cliente c
            INNER JOIN lista_precios l ON l.id_lista = c.id_lista
            LEFT JOIN LATERAL (
                SELECT u.id_usuario, u.nombre_usuario, u.activo
                FROM cliente_vendedor cv
                INNER JOIN usuarios u ON u.id_usuario = cv.id_usuario
                WHERE cv.id_cliente = c.id_cliente AND cv.vigencia @> NOW()
                LIMIT 1) vendedor ON TRUE
            LEFT JOIN LATERAL (
                SELECT s.nombre
                FROM cliente_sucursal cs
                INNER JOIN sucursal s ON s.id_sucursal = cs.id_sucursal
                WHERE cs.id_cliente = c.id_cliente AND cs.es_principal AND cs.activo
                LIMIT 1) principal ON TRUE
            WHERE (@texto IS NULL
                   OR c.razon_social ILIKE '%' || @texto || '%'
                   OR c.codigo ILIKE '%' || @texto || '%'
                   OR COALESCE(c.nombre_comercial, '') ILIKE '%' || @texto || '%'
                   OR COALESCE(c.numero_identificacion, '') ILIKE '%' || @texto || '%'
                   OR EXISTS (
                        SELECT 1 FROM contacto_cliente ct
                        WHERE ct.id_cliente = c.id_cliente AND ct.activo
                          AND (ct.nombre ILIKE '%' || @texto || '%'
                               OR COALESCE(ct.email, '') ILIKE '%' || @texto || '%')))
              AND (@idVendedor IS NULL OR vendedor.id_usuario = @idVendedor)
              AND (@idSucursal IS NULL OR EXISTS (
                    SELECT 1 FROM cliente_sucursal cs
                    WHERE cs.id_cliente = c.id_cliente AND cs.id_sucursal = @idSucursal AND cs.activo))
              AND (@activo IS NULL OR c.activo = @activo)
            """;

        var numero = Math.Max(filtro.Numero, 1);
        var tamano = Math.Clamp(filtro.Tamano, 1, 200);

        await using var conteo = dataSource.CreateCommand($"SELECT count(*) {Condiciones};");
        Filtrar(conteo, filtro);
        var total = Convert.ToInt32(await conteo.ExecuteScalarAsync(cancellationToken));

        await using var command = dataSource.CreateCommand($"""
            SELECT {Columnas},
                   l.codigo, l.nombre, l.activo,
                   principal.nombre,
                   (SELECT count(*) FROM cliente_sucursal cs
                    WHERE cs.id_cliente = c.id_cliente AND cs.activo),
                   vendedor.nombre_usuario,
                   vendedor.activo
            {Condiciones}
            ORDER BY c.razon_social
            LIMIT @tamano OFFSET @salto;
            """);
        Filtrar(command, filtro);
        command.Parameters.AddWithValue("tamano", tamano);
        command.Parameters.AddWithValue("salto", (numero - 1) * tamano);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var clientes = new List<ClienteDeGrilla>();
        while (await reader.ReadAsync(cancellationToken))
        {
            clientes.Add(new ClienteDeGrilla(
                Leer(reader),
                reader.GetString(10),
                reader.GetString(11),
                reader.GetBoolean(12),
                reader.IsDBNull(13) ? null : reader.GetString(13),
                Convert.ToInt32(reader.GetInt64(14)),
                reader.IsDBNull(15) ? null : reader.GetString(15),
                !reader.IsDBNull(16) && !reader.GetBoolean(16)));
        }

        return new Pagina<ClienteDeGrilla>(clientes, total, numero, tamano);
    }

    public async Task<Cliente?> ObtenerAsync(int idCliente, CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand($"""
            SELECT {Columnas} FROM cliente c WHERE c.id_cliente = @id;
            """);
        command.Parameters.AddWithValue("id", idCliente);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? Leer(reader) : null;
    }

    public async Task<Cliente?> BuscarPorIdentificacionAsync(
        string tipoIdentificacion,
        string numeroIdentificacion,
        CancellationToken cancellationToken = default)
    {
        // La comparación usa la misma expresión que la columna generada, para
        // que buscar y detectar el duplicado no puedan dar respuestas distintas.
        await using var command = dataSource.CreateCommand($"""
            SELECT {Columnas}
            FROM cliente c
            WHERE c.activo
              AND c.tipo_identificacion = @tipo
              AND c.numero_normalizado = UPPER(REGEXP_REPLACE(@numero, '[^a-zA-Z0-9]', '', 'g'));
            """);
        command.Parameters.AddWithValue("tipo", tipoIdentificacion);
        command.Parameters.AddWithValue("numero", numeroIdentificacion);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? Leer(reader) : null;
    }

    public async Task<(AltaCliente Estado, int? IdCliente)> CrearAsync(
        Cliente cliente,
        int idSucursalPrincipal,
        int idUsuario,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        int idCliente;
        await using (var alta = connection.CreateCommand())
        {
            alta.Transaction = transaction;
            alta.CommandText = """
                INSERT INTO cliente (
                    codigo, razon_social, nombre_comercial,
                    tipo_identificacion, numero_identificacion, id_lista)
                VALUES (@codigo, @razonSocial, @nombreComercial, @tipo, @numero, @idLista)
                RETURNING id_cliente;
                """;
            Parametrizar(alta, cliente);

            try
            {
                idCliente = (int)(await alta.ExecuteScalarAsync(cancellationToken))!;
            }
            catch (PostgresException exception)
                when (exception.SqlState is ViolacionUnicidad or ViolacionClaveForanea)
            {
                await transaction.RollbackAsync(cancellationToken);
                return (Traducir(exception), null);
            }
        }

        await using (var sucursal = connection.CreateCommand())
        {
            sucursal.Transaction = transaction;
            sucursal.CommandText = """
                INSERT INTO cliente_sucursal (id_cliente, id_sucursal, es_principal, id_usuario)
                VALUES (@idCliente, @idSucursal, TRUE, @idUsuario);
                """;
            sucursal.Parameters.AddWithValue("idCliente", idCliente);
            sucursal.Parameters.AddWithValue("idSucursal", idSucursalPrincipal);
            sucursal.Parameters.AddWithValue("idUsuario", idUsuario);

            try
            {
                await sucursal.ExecuteNonQueryAsync(cancellationToken);
            }
            catch (PostgresException exception) when (exception.SqlState == ViolacionClaveForanea)
            {
                await transaction.RollbackAsync(cancellationToken);
                return (AltaCliente.ReferenciaInvalida, null);
            }
        }

        await transaction.CommitAsync(cancellationToken);
        return (AltaCliente.Confirmada, idCliente);
    }

    public async Task<AltaCliente> ActualizarAsync(
        Cliente cliente,
        CancellationToken cancellationToken = default)
    {
        // El código no se toca: es el identificador interno con el que el
        // cliente ya aparece en los documentos anteriores.
        await using var command = dataSource.CreateCommand("""
            UPDATE cliente
            SET razon_social = @razonSocial,
                nombre_comercial = @nombreComercial,
                tipo_identificacion = @tipo,
                numero_identificacion = @numero,
                id_lista = @idLista,
                fecha_modificacion = NOW()
            WHERE id_cliente = @id;
            """);
        command.Parameters.AddWithValue("id", cliente.IdCliente);
        Parametrizar(command, cliente);

        try
        {
            return await command.ExecuteNonQueryAsync(cancellationToken) > 0
                ? AltaCliente.Confirmada
                : AltaCliente.NoEncontrado;
        }
        catch (PostgresException exception)
            when (exception.SqlState is ViolacionUnicidad or ViolacionClaveForanea)
        {
            return Traducir(exception);
        }
    }

    public async Task<AltaCliente> CambiarEstadoAsync(
        int idCliente,
        bool activo,
        CancellationToken cancellationToken = default)
    {
        // Reactivar puede chocar contra otro cliente activo que haya tomado la
        // misma identificación mientras este estaba inactivo.
        await using var command = dataSource.CreateCommand("""
            UPDATE cliente SET activo = @activo, fecha_modificacion = NOW()
            WHERE id_cliente = @id;
            """);
        command.Parameters.AddWithValue("activo", activo);
        command.Parameters.AddWithValue("id", idCliente);

        try
        {
            return await command.ExecuteNonQueryAsync(cancellationToken) > 0
                ? AltaCliente.Confirmada
                : AltaCliente.NoEncontrado;
        }
        catch (PostgresException exception) when (exception.SqlState == ViolacionUnicidad)
        {
            return AltaCliente.IdentificacionDuplicada;
        }
    }

    public async Task<IReadOnlyList<ContactoCliente>> ListarContactosAsync(
        int idCliente,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT id_contacto, id_cliente, nombre, funcion, telefono, email,
                   es_predeterminado, activo
            FROM contacto_cliente
            WHERE id_cliente = @id
            ORDER BY es_predeterminado DESC, nombre;
            """);
        command.Parameters.AddWithValue("id", idCliente);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var contactos = new List<ContactoCliente>();
        while (await reader.ReadAsync(cancellationToken))
        {
            contactos.Add(new ContactoCliente(
                reader.GetInt32(0),
                reader.GetInt32(1),
                reader.GetString(2),
                reader.IsDBNull(3) ? null : reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.IsDBNull(5) ? null : reader.GetString(5),
                reader.GetBoolean(6),
                reader.GetBoolean(7)));
        }

        return contactos;
    }

    public async Task<(AltaCliente Estado, int? IdContacto)> GuardarContactoAsync(
        ContactoCliente contacto,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        if (contacto.EsPredeterminado)
        {
            await using var retiro = connection.CreateCommand();
            retiro.Transaction = transaction;
            // La comparación de función usa la misma expresión que el índice:
            // dos criterios distintos dejarían pasar un segundo predeterminado.
            retiro.CommandText = """
                UPDATE contacto_cliente
                SET es_predeterminado = FALSE, fecha_modificacion = NOW()
                WHERE id_cliente = @idCliente
                  AND es_predeterminado
                  AND COALESCE(UPPER(TRIM(funcion)), '') = COALESCE(UPPER(TRIM(@funcion)), '')
                  AND id_contacto <> @idContacto;
                """;
            retiro.Parameters.AddWithValue("idCliente", contacto.IdCliente);
            Agregar(retiro, "funcion", NpgsqlDbType.Varchar, contacto.Funcion);
            retiro.Parameters.AddWithValue("idContacto", contacto.IdContacto);
            await retiro.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var guardado = connection.CreateCommand();
        guardado.Transaction = transaction;
        guardado.CommandText = contacto.IdContacto == 0
            ? """
              INSERT INTO contacto_cliente (
                  id_cliente, nombre, funcion, telefono, email, es_predeterminado)
              VALUES (@idCliente, @nombre, @funcion, @telefono, @email, @predeterminado)
              RETURNING id_contacto;
              """
            : """
              UPDATE contacto_cliente
              SET nombre = @nombre, funcion = @funcion, telefono = @telefono,
                  email = @email, es_predeterminado = @predeterminado, fecha_modificacion = NOW()
              WHERE id_contacto = @idContacto
              RETURNING id_contacto;
              """;
        guardado.Parameters.AddWithValue("idCliente", contacto.IdCliente);
        guardado.Parameters.AddWithValue("nombre", contacto.Nombre);
        Agregar(guardado, "funcion", NpgsqlDbType.Varchar, contacto.Funcion);
        Agregar(guardado, "telefono", NpgsqlDbType.Varchar, contacto.Telefono);
        Agregar(guardado, "email", NpgsqlDbType.Varchar, contacto.Email);
        guardado.Parameters.AddWithValue("predeterminado", contacto.EsPredeterminado);
        guardado.Parameters.AddWithValue("idContacto", contacto.IdContacto);

        try
        {
            var resultado = await guardado.ExecuteScalarAsync(cancellationToken);
            if (resultado is null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return (AltaCliente.NoEncontrado, null);
            }

            await transaction.CommitAsync(cancellationToken);
            return (AltaCliente.Confirmada, (int)resultado);
        }
        catch (PostgresException exception)
            when (exception.SqlState is ViolacionUnicidad or ViolacionClaveForanea)
        {
            await transaction.RollbackAsync(cancellationToken);
            return (AltaCliente.ReferenciaInvalida, null);
        }
    }

    public async Task<AltaCliente> CambiarEstadoContactoAsync(
        int idContacto,
        bool activo,
        CancellationToken cancellationToken = default)
    {
        // Inactivar un contacto le retira la marca de predeterminado: dejarla
        // bloquearía al que venga a reemplazarlo, porque el índice parcial solo
        // alcanza a los activos y reactivarlo después crearía dos.
        await using var command = dataSource.CreateCommand("""
            UPDATE contacto_cliente
            SET activo = @activo,
                es_predeterminado = es_predeterminado AND @activo,
                fecha_modificacion = NOW()
            WHERE id_contacto = @id;
            """);
        command.Parameters.AddWithValue("activo", activo);
        command.Parameters.AddWithValue("id", idContacto);

        return await command.ExecuteNonQueryAsync(cancellationToken) > 0
            ? AltaCliente.Confirmada
            : AltaCliente.NoEncontrado;
    }

    public async Task<IReadOnlyList<DomicilioCliente>> ListarDomiciliosAsync(
        int idCliente,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT id_domicilio, id_cliente, calle, numero, piso, departamento,
                   localidad, provincia, codigo_postal, referencia,
                   es_comercial, es_facturacion, es_entrega, es_entrega_predeterminado, activo
            FROM domicilio_cliente
            WHERE id_cliente = @id
            ORDER BY es_entrega_predeterminado DESC, calle;
            """);
        command.Parameters.AddWithValue("id", idCliente);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var domicilios = new List<DomicilioCliente>();
        while (await reader.ReadAsync(cancellationToken))
        {
            domicilios.Add(new DomicilioCliente(
                reader.GetInt32(0),
                reader.GetInt32(1),
                reader.GetString(2),
                reader.IsDBNull(3) ? null : reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.IsDBNull(5) ? null : reader.GetString(5),
                reader.GetString(6),
                reader.IsDBNull(7) ? null : reader.GetString(7),
                reader.IsDBNull(8) ? null : reader.GetString(8),
                reader.IsDBNull(9) ? null : reader.GetString(9),
                reader.GetBoolean(10),
                reader.GetBoolean(11),
                reader.GetBoolean(12),
                reader.GetBoolean(13),
                reader.GetBoolean(14)));
        }

        return domicilios;
    }

    public async Task<(AltaCliente Estado, int? IdDomicilio)> GuardarDomicilioAsync(
        DomicilioCliente domicilio,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        if (domicilio.EsEntregaPredeterminado)
        {
            await using var retiro = connection.CreateCommand();
            retiro.Transaction = transaction;
            retiro.CommandText = """
                UPDATE domicilio_cliente
                SET es_entrega_predeterminado = FALSE, fecha_modificacion = NOW()
                WHERE id_cliente = @idCliente
                  AND es_entrega_predeterminado
                  AND id_domicilio <> @idDomicilio;
                """;
            retiro.Parameters.AddWithValue("idCliente", domicilio.IdCliente);
            retiro.Parameters.AddWithValue("idDomicilio", domicilio.IdDomicilio);
            await retiro.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var guardado = connection.CreateCommand();
        guardado.Transaction = transaction;
        guardado.CommandText = domicilio.IdDomicilio == 0
            ? """
              INSERT INTO domicilio_cliente (
                  id_cliente, calle, numero, piso, departamento, localidad, provincia,
                  codigo_postal, referencia, es_comercial, es_facturacion, es_entrega,
                  es_entrega_predeterminado)
              VALUES (@idCliente, @calle, @numero, @piso, @departamento, @localidad, @provincia,
                      @codigoPostal, @referencia, @comercial, @facturacion, @entrega, @predeterminado)
              RETURNING id_domicilio;
              """
            : """
              UPDATE domicilio_cliente
              SET calle = @calle, numero = @numero, piso = @piso, departamento = @departamento,
                  localidad = @localidad, provincia = @provincia, codigo_postal = @codigoPostal,
                  referencia = @referencia, es_comercial = @comercial, es_facturacion = @facturacion,
                  es_entrega = @entrega, es_entrega_predeterminado = @predeterminado,
                  fecha_modificacion = NOW()
              WHERE id_domicilio = @idDomicilio
              RETURNING id_domicilio;
              """;
        guardado.Parameters.AddWithValue("idCliente", domicilio.IdCliente);
        guardado.Parameters.AddWithValue("calle", domicilio.Calle);
        Agregar(guardado, "numero", NpgsqlDbType.Varchar, domicilio.Numero);
        Agregar(guardado, "piso", NpgsqlDbType.Varchar, domicilio.Piso);
        Agregar(guardado, "departamento", NpgsqlDbType.Varchar, domicilio.Departamento);
        guardado.Parameters.AddWithValue("localidad", domicilio.Localidad);
        Agregar(guardado, "provincia", NpgsqlDbType.Varchar, domicilio.Provincia);
        Agregar(guardado, "codigoPostal", NpgsqlDbType.Varchar, domicilio.CodigoPostal);
        Agregar(guardado, "referencia", NpgsqlDbType.Varchar, domicilio.Referencia);
        guardado.Parameters.AddWithValue("comercial", domicilio.EsComercial);
        guardado.Parameters.AddWithValue("facturacion", domicilio.EsFacturacion);
        guardado.Parameters.AddWithValue("entrega", domicilio.EsEntrega);
        guardado.Parameters.AddWithValue("predeterminado", domicilio.EsEntregaPredeterminado);
        guardado.Parameters.AddWithValue("idDomicilio", domicilio.IdDomicilio);

        try
        {
            var resultado = await guardado.ExecuteScalarAsync(cancellationToken);
            if (resultado is null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return (AltaCliente.NoEncontrado, null);
            }

            await transaction.CommitAsync(cancellationToken);
            return (AltaCliente.Confirmada, (int)resultado);
        }
        catch (PostgresException exception)
            when (exception.SqlState is ViolacionUnicidad or ViolacionClaveForanea)
        {
            await transaction.RollbackAsync(cancellationToken);
            return (AltaCliente.ReferenciaInvalida, null);
        }
    }

    public async Task<AltaCliente> CambiarEstadoDomicilioAsync(
        int idDomicilio,
        bool activo,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            UPDATE domicilio_cliente
            SET activo = @activo,
                es_entrega_predeterminado = es_entrega_predeterminado AND @activo,
                fecha_modificacion = NOW()
            WHERE id_domicilio = @id;
            """);
        command.Parameters.AddWithValue("activo", activo);
        command.Parameters.AddWithValue("id", idDomicilio);

        return await command.ExecuteNonQueryAsync(cancellationToken) > 0
            ? AltaCliente.Confirmada
            : AltaCliente.NoEncontrado;
    }

    private static AltaCliente Traducir(PostgresException exception)
    {
        if (exception.SqlState == ViolacionClaveForanea)
        {
            return AltaCliente.ReferenciaInvalida;
        }

        return exception.ConstraintName == IndiceIdentificacion
            ? AltaCliente.IdentificacionDuplicada
            : AltaCliente.CodigoDuplicado;
    }

    private static void Filtrar(NpgsqlCommand command, FiltroClientes filtro)
    {
        Agregar(
            command,
            "texto",
            NpgsqlDbType.Varchar,
            string.IsNullOrWhiteSpace(filtro.Texto) ? null : filtro.Texto.Trim());
        Agregar(command, "idVendedor", NpgsqlDbType.Integer, filtro.IdVendedor);
        Agregar(command, "idSucursal", NpgsqlDbType.Integer, filtro.IdSucursal);
        Agregar(command, "activo", NpgsqlDbType.Boolean, filtro.Activo);
    }

    private static void Parametrizar(NpgsqlCommand command, Cliente cliente)
    {
        command.Parameters.AddWithValue("codigo", cliente.Codigo);
        command.Parameters.AddWithValue("razonSocial", cliente.RazonSocial);
        Agregar(command, "nombreComercial", NpgsqlDbType.Varchar, cliente.NombreComercial);
        Agregar(command, "tipo", NpgsqlDbType.Varchar, cliente.TipoIdentificacion);
        Agregar(command, "numero", NpgsqlDbType.Varchar, cliente.NumeroIdentificacion);
        command.Parameters.AddWithValue("idLista", cliente.IdLista);
    }

    private static Cliente Leer(NpgsqlDataReader reader)
    {
        return new Cliente(
            reader.GetInt32(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.IsDBNull(3) ? null : reader.GetString(3),
            reader.IsDBNull(4) ? null : reader.GetString(4),
            reader.IsDBNull(5) ? null : reader.GetString(5),
            reader.IsDBNull(6) ? null : reader.GetString(6),
            reader.GetInt32(7),
            reader.GetBoolean(8),
            reader.GetFieldValue<DateTimeOffset>(9));
    }

    private static void Agregar(NpgsqlCommand command, string nombre, NpgsqlDbType tipo, object? valor)
    {
        command.Parameters.Add(new NpgsqlParameter(nombre, tipo) { Value = valor ?? DBNull.Value });
    }
}
