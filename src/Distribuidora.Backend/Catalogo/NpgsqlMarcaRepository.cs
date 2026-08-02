using Npgsql;

namespace Distribuidora.Backend.Catalogo;

public sealed class NpgsqlMarcaRepository : IMarcaRepository
{
    private const string ViolacionUnicidad = "23505";

    private readonly NpgsqlDataSource dataSource;

    public NpgsqlMarcaRepository(NpgsqlDataSource dataSource)
    {
        this.dataSource = dataSource;
    }

    public async Task<IReadOnlyList<Marca>> ListarAsync(
        bool soloActivas,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT id_marca, codigo, nombre, activo
            FROM marca
            WHERE (@soloActivas = FALSE OR activo = TRUE)
            ORDER BY nombre;
            """);
        command.Parameters.AddWithValue("soloActivas", soloActivas);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        var marcas = new List<Marca>();
        while (await reader.ReadAsync(cancellationToken))
        {
            marcas.Add(Leer(reader));
        }

        return marcas;
    }

    public async Task<Marca?> ObtenerAsync(int idMarca, CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT id_marca, codigo, nombre, activo
            FROM marca
            WHERE id_marca = @idMarca;
            """);
        command.Parameters.AddWithValue("idMarca", idMarca);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        return await reader.ReadAsync(cancellationToken) ? Leer(reader) : null;
    }

    public async Task<int?> CrearAsync(
        string codigo,
        string nombre,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            INSERT INTO marca (codigo, nombre)
            VALUES (@codigo, @nombre)
            RETURNING id_marca;
            """);
        command.Parameters.AddWithValue("codigo", codigo);
        command.Parameters.AddWithValue("nombre", nombre);

        try
        {
            var id = await command.ExecuteScalarAsync(cancellationToken);
            return id is int valor ? valor : null;
        }
        catch (PostgresException exception) when (exception.SqlState == ViolacionUnicidad)
        {
            return null;
        }
    }

    public async Task<bool> ActualizarAsync(
        int idMarca,
        string codigo,
        string nombre,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            UPDATE marca
            SET codigo = @codigo,
                nombre = @nombre,
                fecha_modificacion = NOW()
            WHERE id_marca = @idMarca;
            """);
        command.Parameters.AddWithValue("codigo", codigo);
        command.Parameters.AddWithValue("nombre", nombre);
        command.Parameters.AddWithValue("idMarca", idMarca);

        return await command.ExecuteNonQueryAsync(cancellationToken) > 0;
    }

    public async Task<bool> CambiarEstadoAsync(
        int idMarca,
        bool activo,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            UPDATE marca
            SET activo = @activo,
                fecha_modificacion = NOW()
            WHERE id_marca = @idMarca;
            """);
        command.Parameters.AddWithValue("activo", activo);
        command.Parameters.AddWithValue("idMarca", idMarca);

        return await command.ExecuteNonQueryAsync(cancellationToken) > 0;
    }

    private static Marca Leer(NpgsqlDataReader reader)
    {
        return new Marca(
            reader.GetInt32(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetBoolean(3));
    }
}
