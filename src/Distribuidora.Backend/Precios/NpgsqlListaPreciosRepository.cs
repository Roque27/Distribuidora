using Npgsql;

namespace Distribuidora.Backend.Precios;

public sealed class NpgsqlListaPreciosRepository : IListaPreciosRepository
{
    private const string ViolacionUnicidad = "23505";

    private readonly NpgsqlDataSource dataSource;

    public NpgsqlListaPreciosRepository(NpgsqlDataSource dataSource)
    {
        this.dataSource = dataSource;
    }

    public async Task<IReadOnlyList<ListaPrecios>> ListarAsync(
        bool soloActivas,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT id_lista, codigo, nombre, es_predeterminada, activo
            FROM lista_precios
            WHERE (NOT @soloActivas OR activo)
            ORDER BY es_predeterminada DESC, nombre;
            """);
        command.Parameters.AddWithValue("soloActivas", soloActivas);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var listas = new List<ListaPrecios>();
        while (await reader.ReadAsync(cancellationToken))
        {
            listas.Add(Leer(reader));
        }

        return listas;
    }

    public async Task<ListaPrecios?> ObtenerAsync(int idLista, CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT id_lista, codigo, nombre, es_predeterminada, activo
            FROM lista_precios WHERE id_lista = @id;
            """);
        command.Parameters.AddWithValue("id", idLista);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? Leer(reader) : null;
    }

    public async Task<ListaPrecios?> ObtenerPredeterminadaAsync(CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT id_lista, codigo, nombre, es_predeterminada, activo
            FROM lista_precios WHERE es_predeterminada AND activo;
            """);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? Leer(reader) : null;
    }

    public async Task<(AltaLista Estado, int? IdLista)> CrearAsync(
        ListaPrecios lista,
        CancellationToken cancellationToken = default)
    {
        // La lista nace sin la marca de predeterminada. Ponérsela es una
        // operación aparte porque tiene que retirarle la marca a la anterior, y
        // eso no cabe en una inserción.
        await using var command = dataSource.CreateCommand("""
            INSERT INTO lista_precios (codigo, nombre, es_predeterminada, activo)
            VALUES (@codigo, @nombre, FALSE, @activo)
            RETURNING id_lista;
            """);
        command.Parameters.AddWithValue("codigo", lista.Codigo);
        command.Parameters.AddWithValue("nombre", lista.Nombre);
        command.Parameters.AddWithValue("activo", lista.Activo);

        try
        {
            return (AltaLista.Confirmada, (int)(await command.ExecuteScalarAsync(cancellationToken))!);
        }
        catch (PostgresException exception) when (exception.SqlState == ViolacionUnicidad)
        {
            return (AltaLista.CodigoDuplicado, null);
        }
    }

    public async Task<AltaLista> ActualizarAsync(
        ListaPrecios lista,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            UPDATE lista_precios
            SET codigo = @codigo, nombre = @nombre, fecha_modificacion = NOW()
            WHERE id_lista = @id;
            """);
        command.Parameters.AddWithValue("id", lista.IdLista);
        command.Parameters.AddWithValue("codigo", lista.Codigo);
        command.Parameters.AddWithValue("nombre", lista.Nombre);

        try
        {
            return await command.ExecuteNonQueryAsync(cancellationToken) > 0
                ? AltaLista.Confirmada
                : AltaLista.NoEncontrada;
        }
        catch (PostgresException exception) when (exception.SqlState == ViolacionUnicidad)
        {
            return AltaLista.CodigoDuplicado;
        }
    }

    public async Task<AltaLista> CambiarEstadoAsync(
        int idLista,
        bool activo,
        CancellationToken cancellationToken = default)
    {
        // Inactivar una lista predeterminada le retira la marca: el índice
        // parcial solo alcanza a las activas, así que dejarla marcada permitiría
        // que otra tomara la marca y que al reactivar la primera hubiera dos.
        await using var command = dataSource.CreateCommand("""
            UPDATE lista_precios
            SET activo = @activo,
                es_predeterminada = es_predeterminada AND @activo,
                fecha_modificacion = NOW()
            WHERE id_lista = @id;
            """);
        command.Parameters.AddWithValue("activo", activo);
        command.Parameters.AddWithValue("id", idLista);

        return await command.ExecuteNonQueryAsync(cancellationToken) > 0
            ? AltaLista.Confirmada
            : AltaLista.NoEncontrada;
    }

    public async Task<AltaLista> MarcarPredeterminadaAsync(
        int idLista,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        await using (var retiro = connection.CreateCommand())
        {
            retiro.Transaction = transaction;
            retiro.CommandText = """
                UPDATE lista_precios SET es_predeterminada = FALSE, fecha_modificacion = NOW()
                WHERE es_predeterminada AND id_lista <> @id;
                """;
            retiro.Parameters.AddWithValue("id", idLista);
            await retiro.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var marca = connection.CreateCommand();
        marca.Transaction = transaction;
        marca.CommandText = """
            UPDATE lista_precios SET es_predeterminada = TRUE, fecha_modificacion = NOW()
            WHERE id_lista = @id AND activo;
            """;
        marca.Parameters.AddWithValue("id", idLista);

        if (await marca.ExecuteNonQueryAsync(cancellationToken) == 0)
        {
            await transaction.RollbackAsync(cancellationToken);
            return AltaLista.NoEncontrada;
        }

        await transaction.CommitAsync(cancellationToken);
        return AltaLista.Confirmada;
    }

    private static ListaPrecios Leer(NpgsqlDataReader reader)
    {
        return new ListaPrecios(
            reader.GetInt32(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetBoolean(3),
            reader.GetBoolean(4));
    }
}
