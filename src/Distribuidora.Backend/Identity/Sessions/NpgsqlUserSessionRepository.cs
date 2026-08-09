using Npgsql;
using NpgsqlTypes;

namespace Distribuidora.Backend.Identity.Sessions;

public sealed class NpgsqlUserSessionRepository : IUserSessionRepository
{
    private const long SessionCleanupAdvisoryLock = 8_739_104_221;

    private readonly NpgsqlDataSource dataSource;

    public NpgsqlUserSessionRepository(NpgsqlDataSource dataSource)
    {
        this.dataSource = dataSource;
    }

    public async Task CreateAsync(
        UserSession session,
        byte[] refreshTokenHash,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO sesiones_usuario (
                id_sesion,
                id_usuario,
                familia_token,
                refresh_token_hash,
                fecha_creacion,
                fecha_expiracion_inactividad,
                fecha_expiracion_absoluta)
            VALUES (
                @id_sesion,
                @id_usuario,
                @familia_token,
                @refresh_token_hash,
                @fecha_creacion,
                @fecha_expiracion_inactividad,
                @fecha_expiracion_absoluta);
            """;
        Add(command, "id_sesion", NpgsqlDbType.Uuid, session.IdSesion);
        Add(command, "id_usuario", NpgsqlDbType.Integer, session.IdUsuario);
        Add(command, "familia_token", NpgsqlDbType.Uuid, session.FamiliaToken);
        Add(command, "refresh_token_hash", NpgsqlDbType.Bytea, refreshTokenHash);
        Add(command, "fecha_creacion", NpgsqlDbType.TimestampTz, session.FechaCreacion);
        Add(command, "fecha_expiracion_inactividad", NpgsqlDbType.TimestampTz, session.FechaExpiracionInactividad);
        Add(command, "fecha_expiracion_absoluta", NpgsqlDbType.TimestampTz, session.FechaExpiracionAbsoluta);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<SessionRotationResult> RotateAsync(
        byte[] currentRefreshTokenHash,
        Guid replacementSessionId,
        byte[] replacementRefreshTokenHash,
        DateTimeOffset now,
        DateTimeOffset requestedInactivityExpiry,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var current = await FindForUpdateAsync(
            connection,
            transaction,
            currentRefreshTokenHash,
            cancellationToken);

        if (current is null)
        {
            await transaction.CommitAsync(cancellationToken);
            return new SessionRotationResult(SessionRotationStatus.Missing, null, null);
        }

        if (current.FechaUso is not null || current.ReemplazadaPor is not null)
        {
            await RevokeFamilyAsync(
                connection,
                transaction,
                current.FamiliaToken,
                now,
                "reuso",
                cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new SessionRotationResult(SessionRotationStatus.Reused, null, null);
        }

        if (current.FechaRevocacion is not null)
        {
            await transaction.CommitAsync(cancellationToken);
            return new SessionRotationResult(SessionRotationStatus.Invalid, null, null);
        }

        if (now >= current.FechaExpiracionInactividad
            || now >= current.FechaExpiracionAbsoluta)
        {
            await RevokeSessionAsync(
                connection,
                transaction,
                current.IdSesion,
                now,
                "expirada",
                cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new SessionRotationResult(SessionRotationStatus.Invalid, null, null);
        }

        if (!current.User!.UsuarioActivo || !current.User.RolActivo)
        {
            await RevokeFamilyAsync(
                connection,
                transaction,
                current.FamiliaToken,
                now,
                "usuario_inactivo",
                cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new SessionRotationResult(SessionRotationStatus.Invalid, null, null);
        }

        var replacementInactivityExpiry = requestedInactivityExpiry < current.FechaExpiracionAbsoluta
            ? requestedInactivityExpiry
            : current.FechaExpiracionAbsoluta;
        await InsertReplacementAsync(
            connection,
            transaction,
            replacementSessionId,
            current,
            replacementRefreshTokenHash,
            now,
            replacementInactivityExpiry,
            cancellationToken);
        await MarkAsUsedAsync(
            connection,
            transaction,
            current.IdSesion,
            replacementSessionId,
            now,
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new SessionRotationResult(
            SessionRotationStatus.Rotated,
            current.User,
            replacementInactivityExpiry);
    }

    public async Task RevokeByRefreshTokenHashAsync(
        byte[] refreshTokenHash,
        DateTimeOffset now,
        string reason,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE sesiones_usuario
            SET fecha_revocacion = @fecha_revocacion,
                motivo_revocacion = @motivo_revocacion
            WHERE refresh_token_hash = @refresh_token_hash
              AND fecha_revocacion IS NULL;
            """;
        Add(command, "fecha_revocacion", NpgsqlDbType.TimestampTz, now);
        Add(command, "motivo_revocacion", NpgsqlDbType.Varchar, reason);
        Add(command, "refresh_token_hash", NpgsqlDbType.Bytea, refreshTokenHash);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task RevokeAllForUserAsync(
        int idUsuario,
        DateTimeOffset now,
        string reason,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE sesiones_usuario
            SET fecha_revocacion = @fecha_revocacion,
                motivo_revocacion = @motivo_revocacion
            WHERE id_usuario = @id_usuario
              AND fecha_revocacion IS NULL;
            """;
        Add(command, "fecha_revocacion", NpgsqlDbType.TimestampTz, now);
        Add(command, "motivo_revocacion", NpgsqlDbType.Varchar, reason);
        Add(command, "id_usuario", NpgsqlDbType.Integer, idUsuario);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task RevokeAllForUserExceptAsync(
        int idUsuario,
        byte[] refreshTokenHashConservado,
        DateTimeOffset now,
        string reason,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE sesiones_usuario
            SET fecha_revocacion = @fecha_revocacion,
                motivo_revocacion = @motivo_revocacion
            WHERE id_usuario = @id_usuario
              AND fecha_revocacion IS NULL
              AND refresh_token_hash <> @refresh_token_hash;
            """;
        Add(command, "fecha_revocacion", NpgsqlDbType.TimestampTz, now);
        Add(command, "motivo_revocacion", NpgsqlDbType.Varchar, reason);
        Add(command, "id_usuario", NpgsqlDbType.Integer, idUsuario);
        Add(command, "refresh_token_hash", NpgsqlDbType.Bytea, refreshTokenHashConservado);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<int> DeleteExpiredAsync(
        DateTimeOffset retentionCutoff,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        await using var lockCommand = connection.CreateCommand();
        lockCommand.Transaction = transaction;
        lockCommand.CommandText = "SELECT pg_try_advisory_xact_lock(@lock_key);";
        Add(lockCommand, "lock_key", NpgsqlDbType.Bigint, SessionCleanupAdvisoryLock);
        var lockAcquired = Convert.ToBoolean(await lockCommand.ExecuteScalarAsync(cancellationToken));
        if (!lockAcquired)
        {
            await transaction.RollbackAsync(cancellationToken);
            return 0;
        }

        await using var clearReferences = connection.CreateCommand();
        clearReferences.Transaction = transaction;
        clearReferences.CommandText = """
            UPDATE sesiones_usuario
            SET reemplazada_por = NULL
            WHERE reemplazada_por IN (
                SELECT id_sesion
                FROM sesiones_usuario
                WHERE COALESCE(fecha_revocacion, fecha_expiracion_inactividad) < @retention_cutoff);
            """;
        Add(clearReferences, "retention_cutoff", NpgsqlDbType.TimestampTz, retentionCutoff);
        await clearReferences.ExecuteNonQueryAsync(cancellationToken);

        await using var delete = connection.CreateCommand();
        delete.Transaction = transaction;
        delete.CommandText = """
            DELETE FROM sesiones_usuario
            WHERE COALESCE(fecha_revocacion, fecha_expiracion_inactividad) < @retention_cutoff;
            """;
        Add(delete, "retention_cutoff", NpgsqlDbType.TimestampTz, retentionCutoff);
        var deleted = await delete.ExecuteNonQueryAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return deleted;
    }

    private static async Task<UserSession?> FindForUpdateAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        byte[] refreshTokenHash,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT s.id_sesion,
                   s.id_usuario,
                   s.familia_token,
                   s.fecha_creacion,
                   s.fecha_expiracion_inactividad,
                   s.fecha_expiracion_absoluta,
                   s.fecha_uso,
                   s.fecha_revocacion,
                   s.motivo_revocacion,
                   s.reemplazada_por,
                   u.nombre_usuario,
                   u.email,
                   u.activo,
                   r.codigo,
                   r.activo,
                   u.password_temporal
            FROM sesiones_usuario s
            INNER JOIN usuarios u ON u.id_usuario = s.id_usuario
            INNER JOIN roles r ON r.id_rol = u.id_rol
            WHERE s.refresh_token_hash = @refresh_token_hash
            FOR UPDATE OF s;
            """;
        Add(command, "refresh_token_hash", NpgsqlDbType.Bytea, refreshTokenHash);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return new UserSession(
            reader.GetGuid(0),
            reader.GetInt32(1),
            reader.GetGuid(2),
            reader.GetFieldValue<DateTimeOffset>(3),
            reader.GetFieldValue<DateTimeOffset>(4),
            reader.GetFieldValue<DateTimeOffset>(5),
            reader.IsDBNull(6) ? null : reader.GetFieldValue<DateTimeOffset>(6),
            reader.IsDBNull(7) ? null : reader.GetFieldValue<DateTimeOffset>(7),
            reader.IsDBNull(8) ? null : reader.GetString(8),
            reader.IsDBNull(9) ? null : reader.GetGuid(9),
            new SessionUser(
                reader.GetInt32(1),
                reader.GetString(10),
                reader.GetString(11),
                reader.GetString(13),
                reader.GetBoolean(12),
                reader.GetBoolean(14),
                reader.GetBoolean(15)));
    }

    private static async Task InsertReplacementAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid replacementSessionId,
        UserSession current,
        byte[] replacementRefreshTokenHash,
        DateTimeOffset now,
        DateTimeOffset replacementInactivityExpiry,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO sesiones_usuario (
                id_sesion,
                id_usuario,
                familia_token,
                refresh_token_hash,
                fecha_creacion,
                fecha_expiracion_inactividad,
                fecha_expiracion_absoluta)
            VALUES (
                @id_sesion,
                @id_usuario,
                @familia_token,
                @refresh_token_hash,
                @fecha_creacion,
                @fecha_expiracion_inactividad,
                @fecha_expiracion_absoluta);
            """;
        Add(command, "id_sesion", NpgsqlDbType.Uuid, replacementSessionId);
        Add(command, "id_usuario", NpgsqlDbType.Integer, current.IdUsuario);
        Add(command, "familia_token", NpgsqlDbType.Uuid, current.FamiliaToken);
        Add(command, "refresh_token_hash", NpgsqlDbType.Bytea, replacementRefreshTokenHash);
        Add(command, "fecha_creacion", NpgsqlDbType.TimestampTz, now);
        Add(command, "fecha_expiracion_inactividad", NpgsqlDbType.TimestampTz, replacementInactivityExpiry);
        Add(command, "fecha_expiracion_absoluta", NpgsqlDbType.TimestampTz, current.FechaExpiracionAbsoluta);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task MarkAsUsedAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid sessionId,
        Guid replacementSessionId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            UPDATE sesiones_usuario
            SET fecha_uso = @fecha_uso,
                reemplazada_por = @reemplazada_por
            WHERE id_sesion = @id_sesion;
            """;
        Add(command, "fecha_uso", NpgsqlDbType.TimestampTz, now);
        Add(command, "reemplazada_por", NpgsqlDbType.Uuid, replacementSessionId);
        Add(command, "id_sesion", NpgsqlDbType.Uuid, sessionId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task RevokeSessionAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid sessionId,
        DateTimeOffset now,
        string reason,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            UPDATE sesiones_usuario
            SET fecha_revocacion = @fecha_revocacion,
                motivo_revocacion = @motivo_revocacion
            WHERE id_sesion = @id_sesion
              AND fecha_revocacion IS NULL;
            """;
        Add(command, "fecha_revocacion", NpgsqlDbType.TimestampTz, now);
        Add(command, "motivo_revocacion", NpgsqlDbType.Varchar, reason);
        Add(command, "id_sesion", NpgsqlDbType.Uuid, sessionId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task RevokeFamilyAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid familyToken,
        DateTimeOffset now,
        string reason,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            UPDATE sesiones_usuario
            SET fecha_revocacion = @fecha_revocacion,
                motivo_revocacion = @motivo_revocacion
            WHERE familia_token = @familia_token
              AND fecha_revocacion IS NULL;
            """;
        Add(command, "fecha_revocacion", NpgsqlDbType.TimestampTz, now);
        Add(command, "motivo_revocacion", NpgsqlDbType.Varchar, reason);
        Add(command, "familia_token", NpgsqlDbType.Uuid, familyToken);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static void Add<T>(NpgsqlCommand command, string name, NpgsqlDbType type, T value)
    {
        command.Parameters.AddWithValue(name, type, value!);
    }
}