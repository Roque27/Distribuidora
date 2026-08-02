using Npgsql;

namespace Distribuidora.Backend.Catalogo;

public sealed class NpgsqlCategoriaRepository : ICategoriaRepository
{
    /// <summary>
    /// Clave lógica del advisory lock que serializa las reasignaciones de padre.
    /// Es pública para que una prueba pueda tomarla y comprobar que la
    /// reasignación efectivamente se bloquea.
    /// </summary>
    public const string ClaveJerarquia = "distribuidora.categoria_jerarquia";
    private const string ViolacionUnicidad = "23505";
    private const string ViolacionClaveForanea = "23503";

    private readonly NpgsqlDataSource dataSource;

    public NpgsqlCategoriaRepository(NpgsqlDataSource dataSource)
    {
        this.dataSource = dataSource;
    }

    public async Task<IReadOnlyList<Categoria>> ListarAsync(
        bool soloActivas,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT id_categoria, codigo, nombre, id_categoria_padre, activo
            FROM categoria
            WHERE (@soloActivas = FALSE OR activo = TRUE)
            ORDER BY nombre;
            """);
        command.Parameters.AddWithValue("soloActivas", soloActivas);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        var categorias = new List<Categoria>();
        while (await reader.ReadAsync(cancellationToken))
        {
            categorias.Add(Leer(reader));
        }

        return categorias;
    }

    public async Task<Categoria?> ObtenerAsync(
        int idCategoria,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT id_categoria, codigo, nombre, id_categoria_padre, activo
            FROM categoria
            WHERE id_categoria = @idCategoria;
            """);
        command.Parameters.AddWithValue("idCategoria", idCategoria);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        return await reader.ReadAsync(cancellationToken) ? Leer(reader) : null;
    }

    public async Task<int?> CrearAsync(
        string codigo,
        string nombre,
        int? idCategoriaPadre,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            INSERT INTO categoria (codigo, nombre, id_categoria_padre)
            VALUES (@codigo, @nombre, @idPadre)
            RETURNING id_categoria;
            """);
        command.Parameters.AddWithValue("codigo", codigo);
        command.Parameters.AddWithValue("nombre", nombre);
        command.Parameters.AddWithValue("idPadre", (object?)idCategoriaPadre ?? DBNull.Value);

        try
        {
            var id = await command.ExecuteScalarAsync(cancellationToken);
            return id is int valor ? valor : null;
        }
        catch (PostgresException exception)
            when (exception.SqlState is ViolacionUnicidad or ViolacionClaveForanea)
        {
            return null;
        }
    }

    public async Task<ActualizacionCategoria> ActualizarAsync(
        int idCategoria,
        string codigo,
        string nombre,
        int? idCategoriaPadre,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        // Serializa las reasignaciones de padre. Sin este bloqueo, dos cambios
        // concurrentes pueden validar cada uno contra el estado previo y formar
        // un ciclo al confirmar.
        await using (var bloqueo = connection.CreateCommand())
        {
            bloqueo.Transaction = transaction;
            bloqueo.CommandText = "SELECT pg_advisory_xact_lock(hashtext(@clave));";
            bloqueo.Parameters.AddWithValue("clave", ClaveJerarquia);
            await bloqueo.ExecuteNonQueryAsync(cancellationToken);
        }

        if (idCategoriaPadre is not null)
        {
            if (idCategoriaPadre == idCategoria)
            {
                return ActualizacionCategoria.Ciclo;
            }

            await using var deteccion = connection.CreateCommand();
            deteccion.Transaction = transaction;
            deteccion.CommandText = """
                WITH RECURSIVE ancestros AS (
                    SELECT id_categoria, id_categoria_padre
                    FROM categoria
                    WHERE id_categoria = @idPadre
                    UNION ALL
                    SELECT c.id_categoria, c.id_categoria_padre
                    FROM categoria c
                    INNER JOIN ancestros a ON c.id_categoria = a.id_categoria_padre
                )
                SELECT EXISTS (SELECT 1 FROM ancestros WHERE id_categoria = @idCategoria);
                """;
            deteccion.Parameters.AddWithValue("idPadre", idCategoriaPadre.Value);
            deteccion.Parameters.AddWithValue("idCategoria", idCategoria);

            var resultado = await deteccion.ExecuteScalarAsync(cancellationToken);
            if (resultado is bool hayCiclo && hayCiclo)
            {
                return ActualizacionCategoria.Ciclo;
            }
        }

        await using var actualizacion = connection.CreateCommand();
        actualizacion.Transaction = transaction;
        actualizacion.CommandText = """
            UPDATE categoria
            SET codigo = @codigo,
                nombre = @nombre,
                id_categoria_padre = @idPadre,
                fecha_modificacion = NOW()
            WHERE id_categoria = @idCategoria;
            """;
        actualizacion.Parameters.AddWithValue("codigo", codigo);
        actualizacion.Parameters.AddWithValue("nombre", nombre);
        actualizacion.Parameters.AddWithValue("idPadre", (object?)idCategoriaPadre ?? DBNull.Value);
        actualizacion.Parameters.AddWithValue("idCategoria", idCategoria);

        try
        {
            var filas = await actualizacion.ExecuteNonQueryAsync(cancellationToken);
            if (filas == 0)
            {
                return ActualizacionCategoria.NoEncontrada;
            }

            await transaction.CommitAsync(cancellationToken);
            return ActualizacionCategoria.Actualizada;
        }
        catch (PostgresException exception) when (exception.SqlState == ViolacionUnicidad)
        {
            return ActualizacionCategoria.CodigoDuplicado;
        }
        catch (PostgresException exception) when (exception.SqlState == ViolacionClaveForanea)
        {
            return ActualizacionCategoria.PadreInexistente;
        }
    }

    public async Task<bool> CambiarEstadoAsync(
        int idCategoria,
        bool activo,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            UPDATE categoria
            SET activo = @activo,
                fecha_modificacion = NOW()
            WHERE id_categoria = @idCategoria;
            """);
        command.Parameters.AddWithValue("activo", activo);
        command.Parameters.AddWithValue("idCategoria", idCategoria);

        return await command.ExecuteNonQueryAsync(cancellationToken) > 0;
    }

    private static Categoria Leer(NpgsqlDataReader reader)
    {
        return new Categoria(
            reader.GetInt32(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.IsDBNull(3) ? null : reader.GetInt32(3),
            reader.GetBoolean(4));
    }
}
