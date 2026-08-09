using Npgsql;

namespace Distribuidora.Backend.Identity;

public sealed class NpgsqlUserAuthenticationRepository : IUserAuthenticationRepository
{
    private readonly NpgsqlDataSource dataSource;

    public NpgsqlUserAuthenticationRepository(NpgsqlDataSource dataSource)
    {
        this.dataSource = dataSource;
    }

    public async Task<AuthenticatedUser?> FindByIdentifierAsync(
        string identifier,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT u.id_usuario,
                   u.nombre_usuario,
                   u.email,
                   u.password_hash,
                   u.activo,
                   r.codigo,
                   r.activo,
                   u.password_temporal,
                   u.password_expira
            FROM usuarios u
            INNER JOIN roles r ON r.id_rol = u.id_rol
            WHERE LOWER(u.email) = LOWER(@identifier)
               OR LOWER(u.nombre_usuario) = LOWER(@identifier)
            LIMIT 1;
            """;
        command.Parameters.AddWithValue("identifier", identifier);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return new AuthenticatedUser(
            reader.GetInt32(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.IsDBNull(3) ? null : reader.GetString(3),
            reader.GetBoolean(4),
            reader.GetString(5),
            reader.GetBoolean(6),
            reader.GetBoolean(7),
            reader.IsDBNull(8) ? null : reader.GetFieldValue<DateTimeOffset>(8));
    }
}