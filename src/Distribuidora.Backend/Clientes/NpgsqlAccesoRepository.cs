using Npgsql;
using NpgsqlTypes;

namespace Distribuidora.Backend.Clientes;

public interface IAccesoRepository
{
    /// <summary>
    /// Crea la cuenta inactiva y su solicitud pendiente en una sola transacción.
    /// Una cuenta sin solicitud sería un usuario que nadie va a revisar nunca.
    /// </summary>
    Task<(AltaCliente Estado, int? IdSolicitud)> RegistrarAsync(
        string nombreUsuario,
        string email,
        string hash,
        string comercio,
        string? identificacion,
        string? contacto,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SolicitudAcceso>> ListarSolicitudesAsync(
        EstadoSolicitud? estado,
        CancellationToken cancellationToken = default);

    Task<SolicitudAcceso?> ObtenerSolicitudAsync(
        int idSolicitud,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Aprueba la solicitud, activa la cuenta y crea el vínculo, todo junto. Si
    /// la cuenta ya estaba vinculada con otro comercio lo rechaza el índice del
    /// motor, no una consulta previa.
    /// </summary>
    Task<AltaCliente> AprobarAsync(
        int idSolicitud,
        int idCliente,
        int idUsuarioReviso,
        string? motivo,
        CancellationToken cancellationToken = default);

    Task<AltaCliente> RechazarAsync(
        int idSolicitud,
        int idUsuarioReviso,
        string? motivo,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<VinculoCliente>> ListarVinculosAsync(
        int? idCliente,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Cambia el estado del vínculo. Suspender o revocar deja la cuenta sin
    /// acceso comercial; la cuenta de usuario no se borra.
    /// </summary>
    Task<AltaCliente> CambiarEstadoVinculoAsync(
        int idClienteUsuario,
        EstadoVinculo estado,
        int idUsuarioReviso,
        string? motivo,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Cliente vigente de una cuenta de portal, o <c>null</c> si no tiene
    /// vínculo aprobado. Es la única forma en que el portal sabe para qué
    /// comercio opera.
    /// </summary>
    Task<int?> ResolverClienteAsync(int idUsuario, CancellationToken cancellationToken = default);
}

public sealed class NpgsqlAccesoRepository : IAccesoRepository
{
    private const string ViolacionUnicidad = "23505";
    private const string ViolacionClaveForanea = "23503";

    private const string ColumnasSolicitud = """
        s.id_solicitud, s.id_usuario, u.nombre_usuario, u.email,
        s.comercio_declarado, s.identificacion_declarada, s.contacto_declarado,
        s.estado, s.id_usuario_reviso, revisor.nombre_usuario,
        s.fecha_solicitud, s.fecha_estado, s.motivo
        """;

    private readonly NpgsqlDataSource dataSource;

    public NpgsqlAccesoRepository(NpgsqlDataSource dataSource)
    {
        this.dataSource = dataSource;
    }

    public async Task<(AltaCliente Estado, int? IdSolicitud)> RegistrarAsync(
        string nombreUsuario,
        string email,
        string hash,
        string comercio,
        string? identificacion,
        string? contacto,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        int idUsuario;
        await using (var alta = connection.CreateCommand())
        {
            alta.Transaction = transaction;
            // La cuenta nace inactiva: existe, no puede iniciar sesión y no
            // accede a nada comercial hasta que alguien la apruebe.
            alta.CommandText = """
                INSERT INTO usuarios (id_rol, email, nombre_usuario, password_hash, activo)
                SELECT r.id_rol, @email, @nombreUsuario, @hash, FALSE
                FROM roles r WHERE r.codigo = 'CLIENTE' AND r.activo
                RETURNING id_usuario;
                """;
            alta.Parameters.AddWithValue("email", email);
            alta.Parameters.AddWithValue("nombreUsuario", nombreUsuario);
            alta.Parameters.AddWithValue("hash", hash);

            try
            {
                var resultado = await alta.ExecuteScalarAsync(cancellationToken);
                if (resultado is null)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    return (AltaCliente.ReferenciaInvalida, null);
                }

                idUsuario = (int)resultado;
            }
            catch (PostgresException exception) when (exception.SqlState == ViolacionUnicidad)
            {
                await transaction.RollbackAsync(cancellationToken);
                return (AltaCliente.CodigoDuplicado, null);
            }
        }

        await using var solicitud = connection.CreateCommand();
        solicitud.Transaction = transaction;
        solicitud.CommandText = """
            INSERT INTO solicitud_acceso (
                id_usuario, comercio_declarado, identificacion_declarada, contacto_declarado)
            VALUES (@idUsuario, @comercio, @identificacion, @contacto)
            RETURNING id_solicitud;
            """;
        solicitud.Parameters.AddWithValue("idUsuario", idUsuario);
        solicitud.Parameters.AddWithValue("comercio", comercio);
        Agregar(solicitud, "identificacion", NpgsqlDbType.Varchar, identificacion);
        Agregar(solicitud, "contacto", NpgsqlDbType.Varchar, contacto);

        var idSolicitud = (int)(await solicitud.ExecuteScalarAsync(cancellationToken))!;
        await transaction.CommitAsync(cancellationToken);
        return (AltaCliente.Confirmada, idSolicitud);
    }

    public async Task<IReadOnlyList<SolicitudAcceso>> ListarSolicitudesAsync(
        EstadoSolicitud? estado,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand($"""
            SELECT {ColumnasSolicitud}
            FROM solicitud_acceso s
            INNER JOIN usuarios u ON u.id_usuario = s.id_usuario
            LEFT JOIN usuarios revisor ON revisor.id_usuario = s.id_usuario_reviso
            WHERE (@estado IS NULL OR s.estado = @estado)
            ORDER BY s.fecha_solicitud DESC;
            """);
        Agregar(command, "estado", NpgsqlDbType.Varchar, estado?.ToString().ToUpperInvariant());

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var solicitudes = new List<SolicitudAcceso>();
        while (await reader.ReadAsync(cancellationToken))
        {
            solicitudes.Add(LeerSolicitud(reader));
        }

        return solicitudes;
    }

    public async Task<SolicitudAcceso?> ObtenerSolicitudAsync(
        int idSolicitud,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand($"""
            SELECT {ColumnasSolicitud}
            FROM solicitud_acceso s
            INNER JOIN usuarios u ON u.id_usuario = s.id_usuario
            LEFT JOIN usuarios revisor ON revisor.id_usuario = s.id_usuario_reviso
            WHERE s.id_solicitud = @id;
            """);
        command.Parameters.AddWithValue("id", idSolicitud);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? LeerSolicitud(reader) : null;
    }

    public async Task<AltaCliente> AprobarAsync(
        int idSolicitud,
        int idCliente,
        int idUsuarioReviso,
        string? motivo,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        int idUsuario;
        await using (var cierre = connection.CreateCommand())
        {
            cierre.Transaction = transaction;
            // Solo se aprueba lo pendiente: la condición viaja en la sentencia
            // para que dos revisiones simultáneas no apliquen las dos.
            cierre.CommandText = """
                UPDATE solicitud_acceso
                SET estado = 'APROBADA', id_usuario_reviso = @revisor,
                    fecha_estado = NOW(), motivo = @motivo
                WHERE id_solicitud = @id AND estado = 'PENDIENTE'
                RETURNING id_usuario;
                """;
            cierre.Parameters.AddWithValue("id", idSolicitud);
            cierre.Parameters.AddWithValue("revisor", idUsuarioReviso);
            Agregar(cierre, "motivo", NpgsqlDbType.Varchar, motivo);

            var resultado = await cierre.ExecuteScalarAsync(cancellationToken);
            if (resultado is null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return AltaCliente.NoEncontrado;
            }

            idUsuario = (int)resultado;
        }

        await using (var vinculo = connection.CreateCommand())
        {
            vinculo.Transaction = transaction;
            vinculo.CommandText = """
                INSERT INTO cliente_usuario (id_cliente, id_usuario, id_usuario_reviso, motivo)
                VALUES (@idCliente, @idUsuario, @revisor, @motivo);
                """;
            vinculo.Parameters.AddWithValue("idCliente", idCliente);
            vinculo.Parameters.AddWithValue("idUsuario", idUsuario);
            vinculo.Parameters.AddWithValue("revisor", idUsuarioReviso);
            Agregar(vinculo, "motivo", NpgsqlDbType.Varchar, motivo);

            try
            {
                await vinculo.ExecuteNonQueryAsync(cancellationToken);
            }
            catch (PostgresException exception) when (exception.SqlState == ViolacionUnicidad)
            {
                await transaction.RollbackAsync(cancellationToken);
                return AltaCliente.IdentificacionDuplicada;
            }
            catch (PostgresException exception) when (exception.SqlState == ViolacionClaveForanea)
            {
                await transaction.RollbackAsync(cancellationToken);
                return AltaCliente.ReferenciaInvalida;
            }
        }

        await using (var activacion = connection.CreateCommand())
        {
            activacion.Transaction = transaction;
            activacion.CommandText = """
                UPDATE usuarios SET activo = TRUE, fecha_baja = NULL, fecha_modificacion = NOW()
                WHERE id_usuario = @id;
                """;
            activacion.Parameters.AddWithValue("id", idUsuario);
            await activacion.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return AltaCliente.Confirmada;
    }

    public async Task<AltaCliente> RechazarAsync(
        int idSolicitud,
        int idUsuarioReviso,
        string? motivo,
        CancellationToken cancellationToken = default)
    {
        // La cuenta queda como estaba: inactiva. No se borra porque el rechazo
        // tiene que poder consultarse después.
        await using var command = dataSource.CreateCommand("""
            UPDATE solicitud_acceso
            SET estado = 'RECHAZADA', id_usuario_reviso = @revisor,
                fecha_estado = NOW(), motivo = @motivo
            WHERE id_solicitud = @id AND estado = 'PENDIENTE';
            """);
        command.Parameters.AddWithValue("id", idSolicitud);
        command.Parameters.AddWithValue("revisor", idUsuarioReviso);
        Agregar(command, "motivo", NpgsqlDbType.Varchar, motivo);

        return await command.ExecuteNonQueryAsync(cancellationToken) > 0
            ? AltaCliente.Confirmada
            : AltaCliente.NoEncontrado;
    }

    public async Task<IReadOnlyList<VinculoCliente>> ListarVinculosAsync(
        int? idCliente,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT cu.id_cliente_usuario, cu.id_cliente, c.razon_social,
                   cu.id_usuario, u.nombre_usuario, u.email,
                   cu.estado, cu.id_usuario_reviso, cu.fecha_estado, cu.motivo
            FROM cliente_usuario cu
            INNER JOIN cliente c ON c.id_cliente = cu.id_cliente
            INNER JOIN usuarios u ON u.id_usuario = cu.id_usuario
            WHERE (@idCliente IS NULL OR cu.id_cliente = @idCliente)
            ORDER BY cu.fecha_estado DESC;
            """);
        Agregar(command, "idCliente", NpgsqlDbType.Integer, idCliente);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var vinculos = new List<VinculoCliente>();
        while (await reader.ReadAsync(cancellationToken))
        {
            vinculos.Add(new VinculoCliente(
                reader.GetInt32(0),
                reader.GetInt32(1),
                reader.GetString(2),
                reader.GetInt32(3),
                reader.GetString(4),
                reader.GetString(5),
                Enum.Parse<EstadoVinculo>(reader.GetString(6), true),
                reader.GetInt32(7),
                reader.GetFieldValue<DateTimeOffset>(8),
                reader.IsDBNull(9) ? null : reader.GetString(9)));
        }

        return vinculos;
    }

    public async Task<AltaCliente> CambiarEstadoVinculoAsync(
        int idClienteUsuario,
        EstadoVinculo estado,
        int idUsuarioReviso,
        string? motivo,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            UPDATE cliente_usuario
            SET estado = @estado, id_usuario_reviso = @revisor, fecha_estado = NOW(), motivo = @motivo
            WHERE id_cliente_usuario = @id AND estado <> @estado;
            """);
        command.Parameters.AddWithValue("id", idClienteUsuario);
        command.Parameters.AddWithValue("estado", estado.ToString().ToUpperInvariant());
        command.Parameters.AddWithValue("revisor", idUsuarioReviso);
        Agregar(command, "motivo", NpgsqlDbType.Varchar, motivo);

        try
        {
            return await command.ExecuteNonQueryAsync(cancellationToken) > 0
                ? AltaCliente.Confirmada
                : AltaCliente.NoEncontrado;
        }
        catch (PostgresException exception) when (exception.SqlState == ViolacionUnicidad)
        {
            // Reaprobar cuando la cuenta ya se vinculó con otro comercio.
            return AltaCliente.IdentificacionDuplicada;
        }
    }

    public async Task<int?> ResolverClienteAsync(
        int idUsuario,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT cu.id_cliente
            FROM cliente_usuario cu
            WHERE cu.id_usuario = @id AND cu.estado = 'APROBADA';
            """);
        command.Parameters.AddWithValue("id", idUsuario);

        var resultado = await command.ExecuteScalarAsync(cancellationToken);
        return resultado is null ? null : (int)resultado;
    }

    private static SolicitudAcceso LeerSolicitud(NpgsqlDataReader reader)
    {
        return new SolicitudAcceso(
            reader.GetInt32(0),
            reader.GetInt32(1),
            reader.GetString(2),
            reader.GetString(3),
            reader.GetString(4),
            reader.IsDBNull(5) ? null : reader.GetString(5),
            reader.IsDBNull(6) ? null : reader.GetString(6),
            Enum.Parse<EstadoSolicitud>(reader.GetString(7), true),
            reader.IsDBNull(8) ? null : reader.GetInt32(8),
            reader.IsDBNull(9) ? null : reader.GetString(9),
            reader.GetFieldValue<DateTimeOffset>(10),
            reader.IsDBNull(11) ? null : reader.GetFieldValue<DateTimeOffset>(11),
            reader.IsDBNull(12) ? null : reader.GetString(12));
    }

    private static void Agregar(NpgsqlCommand command, string nombre, NpgsqlDbType tipo, object? valor)
    {
        command.Parameters.Add(new NpgsqlParameter(nombre, tipo) { Value = valor ?? DBNull.Value });
    }
}
