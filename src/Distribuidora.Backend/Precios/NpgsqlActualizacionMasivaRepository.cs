using Npgsql;
using NpgsqlTypes;

namespace Distribuidora.Backend.Precios;

public sealed class NpgsqlActualizacionMasivaRepository : IActualizacionMasivaRepository
{
    private const string ViolacionExclusion = "23P01";

    private const string SeleccionVigentes = """
        SELECT pl.id_precio, pl.id_producto, p.codigo, p.nombre,
               pl.id_presentacion, pr.sku, pl.importe
        FROM precio_lista pl
        INNER JOIN producto p ON p.id_producto = pl.id_producto
        LEFT JOIN presentacion pr ON pr.id_presentacion = pl.id_presentacion
        WHERE pl.id_lista = @idLista AND pl.vigencia @> @fecha
        """;

    private readonly NpgsqlDataSource dataSource;

    public NpgsqlActualizacionMasivaRepository(NpgsqlDataSource dataSource)
    {
        this.dataSource = dataSource;
    }

    public async Task<IReadOnlyList<PrecioVigente>> ListarVigentesAsync(
        int idLista,
        DateTimeOffset fecha,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand($"""
            {SeleccionVigentes}
            ORDER BY p.nombre, COALESCE(pl.id_presentacion, 0);
            """);
        command.Parameters.AddWithValue("idLista", idLista);
        Agregar(command, "fecha", NpgsqlDbType.TimestampTz, fecha);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await LeerAsync(reader, cancellationToken);
    }

    public async Task<(int Afectados, ActualizacionMasiva? Auditoria)> AplicarAsync(
        int idLista,
        decimal porcentaje,
        DateTimeOffset desde,
        int idUsuario,
        Func<decimal, decimal> calcular,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        List<PrecioVigente> vigentes;
        await using (var lectura = connection.CreateCommand())
        {
            lectura.Transaction = transaction;
            // FOR UPDATE OF pl: el bloqueo va sobre los precios, no sobre el
            // catálogo. Bloquear producto y presentación frenaría altas de
            // catálogo que no tienen nada que ver con la actualización.
            lectura.CommandText = $"""
                {SeleccionVigentes}
                ORDER BY pl.id_precio
                FOR UPDATE OF pl;
                """;
            lectura.Parameters.AddWithValue("idLista", idLista);
            Agregar(lectura, "fecha", NpgsqlDbType.TimestampTz, desde);

            await using var reader = await lectura.ExecuteReaderAsync(cancellationToken);
            vigentes = await LeerAsync(reader, cancellationToken);
        }

        if (vigentes.Count == 0)
        {
            await transaction.RollbackAsync(cancellationToken);
            return (0, null);
        }

        foreach (var vigente in vigentes)
        {
            // Cerrar y abrir, nunca editar. El precio anterior conserva su
            // importe y termina en el instante en que arranca el nuevo.
            await using var cierre = connection.CreateCommand();
            cierre.Transaction = transaction;
            cierre.CommandText = """
                UPDATE precio_lista
                SET vigencia = tstzrange(lower(vigencia), @desde, '[)')
                WHERE id_precio = @idPrecio AND lower(vigencia) < @desde;
                """;
            cierre.Parameters.AddWithValue("idPrecio", vigente.IdPrecio);
            Agregar(cierre, "desde", NpgsqlDbType.TimestampTz, desde);

            // Un precio que arranca exactamente en @desde no se puede cerrar sin
            // dejar un rango vacío. Se lo actualiza en el lugar: no hay historia
            // que preservar porque no llegó a regir ni un instante.
            if (await cierre.ExecuteNonQueryAsync(cancellationToken) == 0)
            {
                await using var enElLugar = connection.CreateCommand();
                enElLugar.Transaction = transaction;
                enElLugar.CommandText = "UPDATE precio_lista SET importe = @importe WHERE id_precio = @idPrecio;";
                enElLugar.Parameters.AddWithValue("importe", calcular(vigente.Importe));
                enElLugar.Parameters.AddWithValue("idPrecio", vigente.IdPrecio);
                await enElLugar.ExecuteNonQueryAsync(cancellationToken);
                continue;
            }

            await using var insercion = connection.CreateCommand();
            insercion.Transaction = transaction;
            insercion.CommandText = """
                INSERT INTO precio_lista (
                    id_lista, id_producto, id_presentacion, importe, vigencia, id_usuario)
                SELECT id_lista, id_producto, id_presentacion, @importe,
                       tstzrange(@desde, 'infinity'::timestamptz, '[)'), @idUsuario
                FROM precio_lista WHERE id_precio = @idPrecio;
                """;
            insercion.Parameters.AddWithValue("importe", calcular(vigente.Importe));
            Agregar(insercion, "desde", NpgsqlDbType.TimestampTz, desde);
            insercion.Parameters.AddWithValue("idUsuario", idUsuario);
            insercion.Parameters.AddWithValue("idPrecio", vigente.IdPrecio);

            try
            {
                await insercion.ExecuteNonQueryAsync(cancellationToken);
            }
            catch (PostgresException exception) when (exception.SqlState == ViolacionExclusion)
            {
                // Hay un precio futuro que la vigencia nueva pisaría. La
                // actualización entera se descarta: aplicar una parte dejaría la
                // lista con unos importes actualizados y otros no, y la auditoría
                // diría que se actualizó todo.
                await transaction.RollbackAsync(cancellationToken);
                return (0, null);
            }
        }

        await using var auditoria = connection.CreateCommand();
        auditoria.Transaction = transaction;
        auditoria.CommandText = """
            INSERT INTO actualizacion_masiva (id_lista, porcentaje, precios_afectados, id_usuario)
            VALUES (@idLista, @porcentaje, @afectados, @idUsuario)
            RETURNING id_actualizacion, id_lista, porcentaje, precios_afectados, id_usuario, fecha;
            """;
        auditoria.Parameters.AddWithValue("idLista", idLista);
        auditoria.Parameters.AddWithValue("porcentaje", porcentaje);
        auditoria.Parameters.AddWithValue("afectados", vigentes.Count);
        auditoria.Parameters.AddWithValue("idUsuario", idUsuario);

        ActualizacionMasiva registro;
        await using (var reader = await auditoria.ExecuteReaderAsync(cancellationToken))
        {
            await reader.ReadAsync(cancellationToken);
            registro = LeerAuditoria(reader);
        }

        await transaction.CommitAsync(cancellationToken);
        return (vigentes.Count, registro);
    }

    public async Task<IReadOnlyList<ActualizacionMasiva>> ListarAsync(
        int idLista,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT id_actualizacion, id_lista, porcentaje, precios_afectados, id_usuario, fecha
            FROM actualizacion_masiva
            WHERE id_lista = @idLista
            ORDER BY fecha DESC;
            """);
        command.Parameters.AddWithValue("idLista", idLista);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var actualizaciones = new List<ActualizacionMasiva>();
        while (await reader.ReadAsync(cancellationToken))
        {
            actualizaciones.Add(LeerAuditoria(reader));
        }

        return actualizaciones;
    }

    private static async Task<List<PrecioVigente>> LeerAsync(
        NpgsqlDataReader reader,
        CancellationToken cancellationToken)
    {
        var precios = new List<PrecioVigente>();
        while (await reader.ReadAsync(cancellationToken))
        {
            precios.Add(new PrecioVigente(
                reader.GetInt64(0),
                reader.GetInt32(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetInt32(4),
                reader.IsDBNull(5) ? null : reader.GetString(5),
                reader.GetDecimal(6)));
        }

        return precios;
    }

    private static ActualizacionMasiva LeerAuditoria(NpgsqlDataReader reader)
    {
        return new ActualizacionMasiva(
            reader.GetInt32(0),
            reader.GetInt32(1),
            reader.GetDecimal(2),
            reader.GetInt32(3),
            reader.GetInt32(4),
            reader.GetFieldValue<DateTimeOffset>(5));
    }

    private static void Agregar(NpgsqlCommand command, string nombre, NpgsqlDbType tipo, object? valor)
    {
        command.Parameters.Add(new NpgsqlParameter(nombre, tipo) { Value = valor ?? DBNull.Value });
    }
}
