using Npgsql;

namespace Distribuidora.Backend.Catalogo;

public sealed class NpgsqlUnidadRepository : IUnidadRepository
{
    private const string SeleccionUnidad = """
        SELECT u.id_unidad,
               u.id_tipo_medicion,
               t.codigo,
               u.codigo,
               u.nombre,
               u.simbolo,
               u.factor,
               u.decimales,
               u.es_referencia,
               u.activo
        FROM unidad_medida u
        INNER JOIN tipo_medicion t ON t.id_tipo_medicion = u.id_tipo_medicion
        """;

    private readonly NpgsqlDataSource dataSource;

    public NpgsqlUnidadRepository(NpgsqlDataSource dataSource)
    {
        this.dataSource = dataSource;
    }

    public async Task<IReadOnlyList<TipoMedicion>> ListarTiposAsync(CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT id_tipo_medicion, codigo, nombre, activo
            FROM tipo_medicion
            ORDER BY codigo;
            """);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        var tipos = new List<TipoMedicion>();
        while (await reader.ReadAsync(cancellationToken))
        {
            tipos.Add(new TipoMedicion(
                reader.GetInt32(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetBoolean(3)));
        }

        return tipos;
    }

    public async Task<IReadOnlyList<UnidadMedida>> ListarUnidadesAsync(CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand($"{SeleccionUnidad} ORDER BY t.codigo, u.factor DESC;");
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        var unidades = new List<UnidadMedida>();
        while (await reader.ReadAsync(cancellationToken))
        {
            unidades.Add(Leer(reader));
        }

        return unidades;
    }

    public async Task<UnidadMedida?> ObtenerUnidadAsync(int idUnidad, CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand($"{SeleccionUnidad} WHERE u.id_unidad = @idUnidad;");
        command.Parameters.AddWithValue("idUnidad", idUnidad);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        return await reader.ReadAsync(cancellationToken) ? Leer(reader) : null;
    }

    private static UnidadMedida Leer(NpgsqlDataReader reader)
    {
        return new UnidadMedida(
            reader.GetInt32(0),
            reader.GetInt32(1),
            reader.GetString(2),
            reader.GetString(3),
            reader.GetString(4),
            reader.GetString(5),
            reader.GetDecimal(6),
            reader.GetInt16(7),
            reader.GetBoolean(8),
            reader.GetBoolean(9));
    }
}
