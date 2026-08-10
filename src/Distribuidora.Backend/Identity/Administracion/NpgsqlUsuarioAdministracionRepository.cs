using Distribuidora.Backend.Catalogo;
using Npgsql;
using NpgsqlTypes;

namespace Distribuidora.Backend.Identity.Administracion;

public sealed class NpgsqlUsuarioAdministracionRepository : IUsuarioAdministracionRepository
{
    private const string ViolacionUnicidad = "23505";

    private const string Columnas = """
        u.id_usuario, u.nombre_usuario, u.email, u.nombre, u.apellido,
        u.id_rol, r.codigo, u.activo,
        u.password_hash IS NOT NULL, u.password_temporal, u.password_expira,
        u.fecha_alta
        """;

    /// <summary>
    /// Queda otro administrador activo distinto del que se está tocando. Va
    /// dentro del <c>UPDATE</c> para que dos operaciones simultáneas no validen
    /// las dos contra el mismo estado previo.
    /// </summary>
    private const string QuedaOtroAdministrador = """
        EXISTS (
            SELECT 1 FROM usuarios otro
            INNER JOIN roles rol_otro ON rol_otro.id_rol = otro.id_rol
            WHERE otro.activo
              AND rol_otro.codigo = 'ADMINISTRADOR'
              AND otro.id_usuario <> @id)
        """;

    /// <summary>
    /// Bloquea a los administradores activos antes de que la sentencia cuente
    /// cuántos quedan.
    ///
    /// Sin esto la protección no se sostiene bajo concurrencia. En READ COMMITTED
    /// PostgreSQL reevalúa la condición sobre la fila que la sentencia modifica,
    /// pero no sobre las filas ajenas que mira la subconsulta: dos inactivaciones
    /// simultáneas de los dos últimos administradores ven cada una al otro
    /// todavía activo, las dos pasan la guarda y la instalación se queda sin
    /// ninguno. Con el bloqueo, la segunda espera a que la primera confirme y
    /// entonces cuenta bien.
    ///
    /// Se toma siempre y no solo cuando el usuario es administrador. Distinguir
    /// exigiría leer el rol antes de bloquear, que es justamente la lectura sin
    /// protección que este bloqueo existe para evitar. El costo es que dos bajas
    /// o dos cambios de rol simultáneos se serializan, y son operaciones de
    /// administración que ocurren de a una.
    /// </summary>
    private const string BloquearAdministradores = """
        SELECT u.id_usuario
        FROM usuarios u
        INNER JOIN roles r ON r.id_rol = u.id_rol
        WHERE u.activo AND r.codigo = 'ADMINISTRADOR'
        ORDER BY u.id_usuario
        FOR UPDATE OF u;
        """;

    private readonly NpgsqlDataSource dataSource;

    public NpgsqlUsuarioAdministracionRepository(NpgsqlDataSource dataSource)
    {
        this.dataSource = dataSource;
    }

    public async Task<Pagina<UsuarioInterno>> BuscarAsync(
        FiltroUsuarios filtro,
        CancellationToken cancellationToken = default)
    {
        const string Condiciones = """
            FROM usuarios u
            INNER JOIN roles r ON r.id_rol = u.id_rol
            WHERE (@texto IS NULL
                   OR u.nombre_usuario ILIKE '%' || @texto || '%'
                   OR u.email ILIKE '%' || @texto || '%'
                   OR COALESCE(u.nombre, '') ILIKE '%' || @texto || '%'
                   OR COALESCE(u.apellido, '') ILIKE '%' || @texto || '%')
              AND (@codigoRol IS NULL OR r.codigo = @codigoRol)
              AND (@activo IS NULL OR u.activo = @activo)
            """;

        var numero = Math.Max(filtro.Numero, 1);
        var tamano = Math.Clamp(filtro.Tamano, 1, 200);

        await using var conteo = dataSource.CreateCommand($"SELECT count(*) {Condiciones};");
        Filtrar(conteo, filtro);
        var total = Convert.ToInt32(await conteo.ExecuteScalarAsync(cancellationToken));

        await using var command = dataSource.CreateCommand($"""
            SELECT {Columnas}
            {Condiciones}
            ORDER BY u.nombre_usuario
            LIMIT @tamano OFFSET @salto;
            """);
        Filtrar(command, filtro);
        command.Parameters.AddWithValue("tamano", tamano);
        command.Parameters.AddWithValue("salto", (numero - 1) * tamano);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var usuarios = new List<UsuarioInterno>();
        while (await reader.ReadAsync(cancellationToken))
        {
            usuarios.Add(Leer(reader));
        }

        return new Pagina<UsuarioInterno>(usuarios, total, numero, tamano);
    }

    public async Task<UsuarioInterno?> ObtenerAsync(
        int idUsuario,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand($"""
            SELECT {Columnas}
            FROM usuarios u
            INNER JOIN roles r ON r.id_rol = u.id_rol
            WHERE u.id_usuario = @id;
            """);
        command.Parameters.AddWithValue("id", idUsuario);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? Leer(reader) : null;
    }

    public async Task<IReadOnlyList<Rol>> ListarRolesAsync(CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT id_rol, codigo, nombre, activo FROM roles ORDER BY nombre;");

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var roles = new List<Rol>();
        while (await reader.ReadAsync(cancellationToken))
        {
            roles.Add(new Rol(
                reader.GetInt32(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetBoolean(3)));
        }

        return roles;
    }

    public async Task<(AltaUsuario Estado, int? IdUsuario)> CrearAsync(
        SolicitudUsuario solicitud,
        int idUsuarioEjecutor,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        int idUsuario;
        await using (var alta = connection.CreateCommand())
        {
            alta.Transaction = transaction;
            // El rol se resuelve por código y solo si está activo: un SELECT que
            // no devuelve filas hace que el INSERT no inserte nada, y eso se
            // distingue de un duplicado por la excepción que no llega.
            alta.CommandText = """
                INSERT INTO usuarios (id_rol, email, nombre_usuario, password_hash, nombre, apellido)
                SELECT r.id_rol, @email, @nombreUsuario, NULL, @nombre, @apellido
                FROM roles r WHERE r.codigo = @codigoRol AND r.activo
                RETURNING id_usuario;
                """;
            alta.Parameters.AddWithValue("email", solicitud.Email);
            alta.Parameters.AddWithValue("nombreUsuario", solicitud.NombreUsuario);
            Agregar(alta, "nombre", NpgsqlDbType.Varchar, solicitud.Nombre);
            Agregar(alta, "apellido", NpgsqlDbType.Varchar, solicitud.Apellido);
            alta.Parameters.AddWithValue("codigoRol", solicitud.CodigoRol);

            object? resultado;
            try
            {
                resultado = await alta.ExecuteScalarAsync(cancellationToken);
            }
            catch (PostgresException exception) when (exception.SqlState == ViolacionUnicidad)
            {
                await transaction.RollbackAsync(cancellationToken);
                return (Traducir(exception), null);
            }

            if (resultado is null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return (AltaUsuario.RolInvalido, null);
            }

            idUsuario = (int)resultado;
        }

        await AuditarAsync(
            connection,
            transaction,
            idUsuario,
            TiposEventoUsuario.Alta,
            idUsuarioEjecutor,
            null,
            solicitud.CodigoRol,
            cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return (AltaUsuario.Confirmada, idUsuario);
    }

    public async Task<AltaUsuario> ActualizarAsync(
        int idUsuario,
        string email,
        string? nombre,
        string? apellido,
        string emailAnterior,
        int idUsuarioEjecutor,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            // El nombre de usuario no se cambia: es el identificador con el que
            // la persona aparece en los documentos que ya firmó.
            command.CommandText = """
                UPDATE usuarios
                SET email = @email, nombre = @nombre, apellido = @apellido, fecha_modificacion = NOW()
                WHERE id_usuario = @id;
                """;
            command.Parameters.AddWithValue("id", idUsuario);
            command.Parameters.AddWithValue("email", email);
            Agregar(command, "nombre", NpgsqlDbType.Varchar, nombre);
            Agregar(command, "apellido", NpgsqlDbType.Varchar, apellido);

            try
            {
                if (await command.ExecuteNonQueryAsync(cancellationToken) == 0)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    return AltaUsuario.NoEncontrado;
                }
            }
            catch (PostgresException exception) when (exception.SqlState == ViolacionUnicidad)
            {
                await transaction.RollbackAsync(cancellationToken);
                return Traducir(exception);
            }
        }

        await AuditarAsync(
            connection,
            transaction,
            idUsuario,
            TiposEventoUsuario.Modificacion,
            idUsuarioEjecutor,
            emailAnterior,
            email,
            cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return AltaUsuario.Confirmada;
    }

    public async Task<AltaUsuario> CambiarRolAsync(
        int idUsuario,
        string codigoRol,
        string codigoRolAnterior,
        int idUsuarioEjecutor,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        await BloquearAdministradoresAsync(connection, transaction, cancellationToken);

        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            // Sacarle el rol de administrador al último administrador activo deja
            // la instalación sin ninguno, así que la condición es la misma que la
            // de la inactivación y viaja igual: dentro de la sentencia.
            command.CommandText = $"""
                UPDATE usuarios
                SET id_rol = (SELECT id_rol FROM roles WHERE codigo = @codigoRol AND activo),
                    fecha_modificacion = NOW()
                WHERE id_usuario = @id
                  AND EXISTS (SELECT 1 FROM roles WHERE codigo = @codigoRol AND activo)
                  AND (@codigoRol = 'ADMINISTRADOR'
                       OR id_rol <> (SELECT id_rol FROM roles WHERE codigo = 'ADMINISTRADOR')
                       OR {QuedaOtroAdministrador});
                """;
            command.Parameters.AddWithValue("id", idUsuario);
            command.Parameters.AddWithValue("codigoRol", codigoRol);

            if (await command.ExecuteNonQueryAsync(cancellationToken) == 0)
            {
                await transaction.RollbackAsync(cancellationToken);
                return await DistinguirAsync(idUsuario, codigoRol, cancellationToken);
            }
        }

        await AuditarAsync(
            connection,
            transaction,
            idUsuario,
            TiposEventoUsuario.CambioRol,
            idUsuarioEjecutor,
            codigoRolAnterior,
            codigoRol,
            cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return AltaUsuario.Confirmada;
    }

    public async Task<AltaUsuario> InactivarAsync(
        int idUsuario,
        int idUsuarioEjecutor,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        await BloquearAdministradoresAsync(connection, transaction, cancellationToken);

        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = $"""
                UPDATE usuarios u
                SET activo = FALSE, fecha_baja = NOW(), fecha_modificacion = NOW()
                WHERE u.id_usuario = @id
                  AND u.activo
                  AND (u.id_rol <> (SELECT id_rol FROM roles WHERE codigo = 'ADMINISTRADOR')
                       OR {QuedaOtroAdministrador});
                """;
            command.Parameters.AddWithValue("id", idUsuario);

            if (await command.ExecuteNonQueryAsync(cancellationToken) == 0)
            {
                await transaction.RollbackAsync(cancellationToken);
                return await DistinguirAsync(idUsuario, null, cancellationToken);
            }
        }

        await AuditarAsync(
            connection,
            transaction,
            idUsuario,
            TiposEventoUsuario.Inactivacion,
            idUsuarioEjecutor,
            null,
            null,
            cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return AltaUsuario.Confirmada;
    }

    public async Task<AltaUsuario> ReactivarAsync(
        int idUsuario,
        int idUsuarioEjecutor,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            // El hash se borra: la cuenta vuelve al estado de recién creada y
            // necesita una credencial nueva antes de poder operar.
            command.CommandText = """
                UPDATE usuarios
                SET activo = TRUE,
                    fecha_baja = NULL,
                    password_hash = NULL,
                    password_temporal = FALSE,
                    password_expira = NULL,
                    fecha_modificacion = NOW()
                WHERE id_usuario = @id AND NOT activo;
                """;
            command.Parameters.AddWithValue("id", idUsuario);

            if (await command.ExecuteNonQueryAsync(cancellationToken) == 0)
            {
                await transaction.RollbackAsync(cancellationToken);
                return AltaUsuario.NoEncontrado;
            }
        }

        await AuditarAsync(
            connection,
            transaction,
            idUsuario,
            TiposEventoUsuario.Reactivacion,
            idUsuarioEjecutor,
            null,
            null,
            cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return AltaUsuario.Confirmada;
    }

    public async Task<AltaUsuario> GuardarCredencialTemporalAsync(
        int idUsuario,
        string hash,
        DateTimeOffset expira,
        string tipoEvento,
        int idUsuarioEjecutor,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                UPDATE usuarios
                SET password_hash = @hash,
                    password_temporal = TRUE,
                    password_expira = @expira,
                    fecha_modificacion = NOW()
                WHERE id_usuario = @id AND activo;
                """;
            command.Parameters.AddWithValue("id", idUsuario);
            command.Parameters.AddWithValue("hash", hash);
            Agregar(command, "expira", NpgsqlDbType.TimestampTz, expira);

            if (await command.ExecuteNonQueryAsync(cancellationToken) == 0)
            {
                await transaction.RollbackAsync(cancellationToken);
                return AltaUsuario.NoEncontrado;
            }
        }

        await AuditarAsync(
            connection, transaction, idUsuario, tipoEvento, idUsuarioEjecutor, null, null, cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return AltaUsuario.Confirmada;
    }

    public async Task<AltaUsuario> GuardarCredencialPropiaAsync(
        int idUsuario,
        string hash,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                UPDATE usuarios
                SET password_hash = @hash,
                    password_temporal = FALSE,
                    password_expira = NULL,
                    fecha_modificacion = NOW()
                WHERE id_usuario = @id AND activo;
                """;
            command.Parameters.AddWithValue("id", idUsuario);
            command.Parameters.AddWithValue("hash", hash);

            if (await command.ExecuteNonQueryAsync(cancellationToken) == 0)
            {
                await transaction.RollbackAsync(cancellationToken);
                return AltaUsuario.NoEncontrado;
            }
        }

        // El ejecutor es el propio usuario: nadie más participó del cambio.
        await AuditarAsync(
            connection,
            transaction,
            idUsuario,
            TiposEventoUsuario.CambioPropio,
            idUsuario,
            null,
            null,
            cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return AltaUsuario.Confirmada;
    }

    public async Task<IReadOnlyList<EventoUsuario>> ListarEventosAsync(
        int idUsuario,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT e.id_evento, e.id_usuario, e.tipo, e.id_usuario_ejecutor, ejecutor.nombre_usuario,
                   e.valor_anterior, e.valor_nuevo, e.motivo, e.fecha
            FROM evento_usuario e
            LEFT JOIN usuarios ejecutor ON ejecutor.id_usuario = e.id_usuario_ejecutor
            WHERE e.id_usuario = @id
            ORDER BY e.fecha DESC, e.id_evento DESC;
            """);
        command.Parameters.AddWithValue("id", idUsuario);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var eventos = new List<EventoUsuario>();
        while (await reader.ReadAsync(cancellationToken))
        {
            eventos.Add(new EventoUsuario(
                reader.GetInt64(0),
                reader.GetInt32(1),
                reader.GetString(2),
                reader.GetInt32(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.IsDBNull(5) ? null : reader.GetString(5),
                reader.IsDBNull(6) ? null : reader.GetString(6),
                reader.IsDBNull(7) ? null : reader.GetString(7),
                reader.GetFieldValue<DateTimeOffset>(8)));
        }

        return eventos;
    }

    /// <summary>
    /// Cero filas afectadas puede ser "no existe", "rol inexistente o inactivo"
    /// o "era el último administrador". Se distingue después, sobre el estado ya
    /// confirmado, y solo para elegir el mensaje: la decisión de rechazar ya la
    /// tomó el motor.
    /// </summary>
    private async Task<AltaUsuario> DistinguirAsync(
        int idUsuario,
        string? codigoRol,
        CancellationToken cancellationToken)
    {
        if (await ObtenerAsync(idUsuario, cancellationToken) is null)
        {
            return AltaUsuario.NoEncontrado;
        }

        if (codigoRol is not null)
        {
            var roles = await ListarRolesAsync(cancellationToken);
            if (!roles.Any(rol => rol.Activo && string.Equals(rol.Codigo, codigoRol, StringComparison.Ordinal)))
            {
                return AltaUsuario.RolInvalido;
            }
        }

        return AltaUsuario.UltimoAdministrador;
    }

    private static async Task BloquearAdministradoresAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = BloquearAdministradores;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task AuditarAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        int idUsuario,
        string tipo,
        int idUsuarioEjecutor,
        string? valorAnterior,
        string? valorNuevo,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO evento_usuario (
                id_usuario, tipo, id_usuario_ejecutor, valor_anterior, valor_nuevo)
            VALUES (@idUsuario, @tipo, @ejecutor, @anterior, @nuevo);
            """;
        command.Parameters.AddWithValue("idUsuario", idUsuario);
        command.Parameters.AddWithValue("tipo", tipo);
        command.Parameters.AddWithValue("ejecutor", idUsuarioEjecutor);
        Agregar(command, "anterior", NpgsqlDbType.Varchar, valorAnterior);
        Agregar(command, "nuevo", NpgsqlDbType.Varchar, valorNuevo);

        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>
    /// El email choca contra dos índices —el <c>UNIQUE</c> de la columna en V003
    /// y el funcional de V006— y los dos lo nombran. El nombre de usuario es el
    /// único otro candidato, así que el resto cae ahí.
    /// </summary>
    private static AltaUsuario Traducir(PostgresException exception)
    {
        return exception.ConstraintName?.Contains("email", StringComparison.OrdinalIgnoreCase) == true
            ? AltaUsuario.EmailDuplicado
            : AltaUsuario.NombreUsuarioDuplicado;
    }

    private static void Filtrar(NpgsqlCommand command, FiltroUsuarios filtro)
    {
        Agregar(
            command,
            "texto",
            NpgsqlDbType.Varchar,
            string.IsNullOrWhiteSpace(filtro.Texto) ? null : filtro.Texto.Trim());
        Agregar(command, "codigoRol", NpgsqlDbType.Varchar, filtro.CodigoRol);
        Agregar(command, "activo", NpgsqlDbType.Boolean, filtro.Activo);
    }

    private static UsuarioInterno Leer(NpgsqlDataReader reader)
    {
        return new UsuarioInterno(
            reader.GetInt32(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.IsDBNull(3) ? null : reader.GetString(3),
            reader.IsDBNull(4) ? null : reader.GetString(4),
            reader.GetInt32(5),
            reader.GetString(6),
            reader.GetBoolean(7),
            reader.GetBoolean(8),
            reader.GetBoolean(9),
            reader.IsDBNull(10) ? null : reader.GetFieldValue<DateTimeOffset>(10),
            // usuarios.fecha_alta viene de V003 como TIMESTAMP sin zona y llega
            // con Kind=Unspecified. Se lee como UTC porque eso es lo que escribió
            // NOW() con la zona del servidor; corregir la columna reescribiría
            // una migración ya aplicada.
            new DateTimeOffset(
                DateTime.SpecifyKind(reader.GetFieldValue<DateTime>(11), DateTimeKind.Utc)));
    }

    private static void Agregar(NpgsqlCommand command, string nombre, NpgsqlDbType tipo, object? valor)
    {
        command.Parameters.Add(new NpgsqlParameter(nombre, tipo) { Value = valor ?? DBNull.Value });
    }
}
