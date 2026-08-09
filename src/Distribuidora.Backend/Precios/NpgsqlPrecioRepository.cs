using Distribuidora.Backend.Catalogo;
using Npgsql;
using NpgsqlTypes;

namespace Distribuidora.Backend.Precios;

public sealed class NpgsqlPrecioRepository : IPrecioRepository
{
    private const string ViolacionUnicidad = "23505";
    private const string ViolacionExclusion = "23P01";
    private const string ViolacionClaveForanea = "23503";

    /// <summary>
    /// Un <c>hasta</c> nulo se guarda como <c>'infinity'</c> y se lee de vuelta
    /// como nulo. La conversión vive en las dos expresiones de abajo y en ningún
    /// otro lado: el dominio nunca ve un instante infinito.
    /// </summary>
    private const string Desde = "lower(vigencia)";

    private const string Hasta =
        "CASE WHEN upper(vigencia) = 'infinity' THEN NULL ELSE upper(vigencia) END";

    private const string Rango = "tstzrange(@desde, COALESCE(@hasta, 'infinity'::timestamptz), '[)')";

    private readonly NpgsqlDataSource dataSource;

    public NpgsqlPrecioRepository(NpgsqlDataSource dataSource)
    {
        this.dataSource = dataSource;
    }

    public async Task<Pagina<PrecioDeLista>> BuscarAsync(
        FiltroPrecios filtro,
        CancellationToken cancellationToken = default)
    {
        const string Condiciones = """
            FROM precio_lista pl
            INNER JOIN producto p ON p.id_producto = pl.id_producto
            LEFT JOIN presentacion pr ON pr.id_presentacion = pl.id_presentacion
            WHERE pl.id_lista = @idLista
              AND (@idProducto IS NULL OR pl.id_producto = @idProducto)
              AND (@idCategoria IS NULL OR p.id_categoria = @idCategoria)
              AND (@texto IS NULL
                   OR p.nombre ILIKE '%' || @texto || '%'
                   OR p.codigo ILIKE '%' || @texto || '%'
                   OR pr.sku ILIKE '%' || @texto || '%')
              AND (@estado IS NULL
                   OR (@estado = 'VIGENTE' AND pl.vigencia @> @referencia)
                   OR (@estado = 'FUTURA' AND lower(pl.vigencia) > @referencia)
                   OR (@estado = 'VENCIDA' AND upper(pl.vigencia) <= @referencia))
            """;

        var numero = Math.Max(filtro.Numero, 1);
        var tamano = Math.Clamp(filtro.Tamano, 1, 200);

        await using var conteo = dataSource.CreateCommand($"SELECT count(*) {Condiciones};");
        Filtrar(conteo, filtro);
        var total = Convert.ToInt32(await conteo.ExecuteScalarAsync(cancellationToken));

        await using var command = dataSource.CreateCommand($"""
            SELECT pl.id_precio, pl.id_lista, pl.id_producto, pl.id_presentacion, pl.importe,
                   lower(pl.vigencia),
                   CASE WHEN upper(pl.vigencia) = 'infinity' THEN NULL ELSE upper(pl.vigencia) END,
                   pl.id_usuario, pl.fecha_alta,
                   p.codigo, p.nombre, pr.sku, pr.nombre
            {Condiciones}
            ORDER BY p.nombre, COALESCE(pl.id_presentacion, 0), lower(pl.vigencia) DESC
            LIMIT @tamano OFFSET @salto;
            """);
        Filtrar(command, filtro);
        command.Parameters.AddWithValue("tamano", tamano);
        command.Parameters.AddWithValue("salto", (numero - 1) * tamano);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var precios = new List<PrecioDeLista>();
        while (await reader.ReadAsync(cancellationToken))
        {
            precios.Add(new PrecioDeLista(
                LeerGlobal(reader),
                reader.GetString(9),
                reader.GetString(10),
                reader.IsDBNull(11) ? null : reader.GetString(11),
                reader.IsDBNull(12) ? null : reader.GetString(12)));
        }

        return new Pagina<PrecioDeLista>(precios, total, numero, tamano);
    }

    public async Task<IReadOnlyList<PrecioLista>> ListarVigenciasAsync(
        int idLista,
        int idProducto,
        int? idPresentacion,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand($"""
            SELECT id_precio, id_lista, id_producto, id_presentacion, importe,
                   {Desde}, {Hasta}, id_usuario, fecha_alta
            FROM precio_lista
            WHERE id_lista = @idLista
              AND id_producto = @idProducto
              AND COALESCE(id_presentacion, 0) = COALESCE(@idPresentacion, 0)
            ORDER BY lower(vigencia) DESC;
            """);
        command.Parameters.AddWithValue("idLista", idLista);
        command.Parameters.AddWithValue("idProducto", idProducto);
        Agregar(command, "idPresentacion", NpgsqlDbType.Integer, idPresentacion);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var precios = new List<PrecioLista>();
        while (await reader.ReadAsync(cancellationToken))
        {
            precios.Add(LeerGlobal(reader));
        }

        return precios;
    }

    public async Task<PrecioLista?> ObtenerAsync(long idPrecio, CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand($"""
            SELECT id_precio, id_lista, id_producto, id_presentacion, importe,
                   {Desde}, {Hasta}, id_usuario, fecha_alta
            FROM precio_lista WHERE id_precio = @id;
            """);
        command.Parameters.AddWithValue("id", idPrecio);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? LeerGlobal(reader) : null;
    }

    public async Task<(AltaPrecio Estado, long? IdPrecio)> CrearAsync(
        PrecioLista precio,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand($"""
            INSERT INTO precio_lista (
                id_lista, id_producto, id_presentacion, importe, vigencia, id_usuario)
            VALUES (@idLista, @idProducto, @idPresentacion, @importe, {Rango}, @idUsuario)
            RETURNING id_precio;
            """);
        Parametrizar(command, precio);

        return await InsertarAsync(command, cancellationToken);
    }

    public async Task<(AltaPrecio Estado, long? IdPrecio)> ReemplazarAsync(
        PrecioLista precio,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        // Solo se cierra lo que empezó antes. Un precio que arranca en el mismo
        // instante que el nuevo no se puede terminar sin dejar un rango vacío, y
        // ese caso lo rechaza la restricción de exclusión al insertar, que es
        // donde corresponde: son dos vigencias que se pisan.
        await using (var cierre = connection.CreateCommand())
        {
            cierre.Transaction = transaction;
            cierre.CommandText = """
                UPDATE precio_lista
                SET vigencia = tstzrange(lower(vigencia), @desde, '[)')
                WHERE id_lista = @idLista
                  AND id_producto = @idProducto
                  AND COALESCE(id_presentacion, 0) = COALESCE(@idPresentacion, 0)
                  AND vigencia @> @desde
                  AND lower(vigencia) < @desde;
                """;
            cierre.Parameters.AddWithValue("idLista", precio.IdLista);
            cierre.Parameters.AddWithValue("idProducto", precio.IdProducto);
            Agregar(cierre, "idPresentacion", NpgsqlDbType.Integer, precio.IdPresentacion);
            Agregar(cierre, "desde", NpgsqlDbType.TimestampTz, precio.Vigencia.Desde);
            await cierre.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var insercion = connection.CreateCommand();
        insercion.Transaction = transaction;
        insercion.CommandText = $"""
            INSERT INTO precio_lista (
                id_lista, id_producto, id_presentacion, importe, vigencia, id_usuario)
            VALUES (@idLista, @idProducto, @idPresentacion, @importe, {Rango}, @idUsuario)
            RETURNING id_precio;
            """;
        Parametrizar(insercion, precio);

        var resultado = await InsertarAsync(insercion, cancellationToken);
        if (resultado.Estado != AltaPrecio.Confirmado)
        {
            await transaction.RollbackAsync(cancellationToken);
            return resultado;
        }

        await transaction.CommitAsync(cancellationToken);
        return resultado;
    }

    public Task<AltaPrecio> CerrarAsync(
        long idPrecio,
        DateTimeOffset hasta,
        CancellationToken cancellationToken = default)
    {
        return CerrarVigenciaAsync("precio_lista", "id_precio", idPrecio, hasta, cancellationToken);
    }

    public async Task<IReadOnlyList<PrecioDeSucursal>> ListarOverridesAsync(
        int idLista,
        int idSucursal,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand($"""
            SELECT s.id_precio_sucursal, s.id_lista, s.id_sucursal, s.id_producto, s.id_presentacion,
                   s.importe, lower(s.vigencia),
                   CASE WHEN upper(s.vigencia) = 'infinity' THEN NULL ELSE upper(s.vigencia) END,
                   s.id_usuario, s.fecha_alta,
                   p.codigo, p.nombre, pr.sku, pr.nombre
            FROM precio_lista_sucursal s
            INNER JOIN producto p ON p.id_producto = s.id_producto
            LEFT JOIN presentacion pr ON pr.id_presentacion = s.id_presentacion
            WHERE s.id_lista = @idLista AND s.id_sucursal = @idSucursal
            ORDER BY p.nombre, COALESCE(s.id_presentacion, 0), lower(s.vigencia) DESC;
            """);
        command.Parameters.AddWithValue("idLista", idLista);
        command.Parameters.AddWithValue("idSucursal", idSucursal);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var precios = new List<PrecioDeSucursal>();
        while (await reader.ReadAsync(cancellationToken))
        {
            precios.Add(new PrecioDeSucursal(
                LeerSucursal(reader),
                reader.GetString(10),
                reader.GetString(11),
                reader.IsDBNull(12) ? null : reader.GetString(12),
                reader.IsDBNull(13) ? null : reader.GetString(13)));
        }

        return precios;
    }

    public async Task<PrecioSucursal?> ObtenerOverrideAsync(
        long idPrecioSucursal,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand($"""
            SELECT id_precio_sucursal, id_lista, id_sucursal, id_producto, id_presentacion,
                   importe, {Desde}, {Hasta}, id_usuario, fecha_alta
            FROM precio_lista_sucursal WHERE id_precio_sucursal = @id;
            """);
        command.Parameters.AddWithValue("id", idPrecioSucursal);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? LeerSucursal(reader) : null;
    }

    public async Task<(AltaPrecio Estado, long? IdPrecio)> ReemplazarOverrideAsync(
        PrecioSucursal precio,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        await using (var cierre = connection.CreateCommand())
        {
            cierre.Transaction = transaction;
            cierre.CommandText = """
                UPDATE precio_lista_sucursal
                SET vigencia = tstzrange(lower(vigencia), @desde, '[)')
                WHERE id_lista = @idLista
                  AND id_sucursal = @idSucursal
                  AND id_producto = @idProducto
                  AND COALESCE(id_presentacion, 0) = COALESCE(@idPresentacion, 0)
                  AND vigencia @> @desde
                  AND lower(vigencia) < @desde;
                """;
            cierre.Parameters.AddWithValue("idLista", precio.IdLista);
            cierre.Parameters.AddWithValue("idSucursal", precio.IdSucursal);
            cierre.Parameters.AddWithValue("idProducto", precio.IdProducto);
            Agregar(cierre, "idPresentacion", NpgsqlDbType.Integer, precio.IdPresentacion);
            Agregar(cierre, "desde", NpgsqlDbType.TimestampTz, precio.Vigencia.Desde);
            await cierre.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var insercion = connection.CreateCommand();
        insercion.Transaction = transaction;
        insercion.CommandText = $"""
            INSERT INTO precio_lista_sucursal (
                id_lista, id_sucursal, id_producto, id_presentacion, importe, vigencia, id_usuario)
            VALUES (@idLista, @idSucursal, @idProducto, @idPresentacion, @importe, {Rango}, @idUsuario)
            RETURNING id_precio_sucursal;
            """;
        insercion.Parameters.AddWithValue("idSucursal", precio.IdSucursal);
        Parametrizar(
            insercion,
            precio.IdLista,
            precio.IdProducto,
            precio.IdPresentacion,
            precio.Importe,
            precio.Vigencia,
            precio.IdUsuario);

        var resultado = await InsertarAsync(insercion, cancellationToken);
        if (resultado.Estado != AltaPrecio.Confirmado)
        {
            await transaction.RollbackAsync(cancellationToken);
            return resultado;
        }

        await transaction.CommitAsync(cancellationToken);
        return resultado;
    }

    public Task<AltaPrecio> CerrarOverrideAsync(
        long idPrecioSucursal,
        DateTimeOffset hasta,
        CancellationToken cancellationToken = default)
    {
        return CerrarVigenciaAsync(
            "precio_lista_sucursal", "id_precio_sucursal", idPrecioSucursal, hasta, cancellationToken);
    }

    public async Task<IReadOnlyList<ExclusionDeSurtido>> ListarExclusionesAsync(
        int idSucursal,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT e.id_sucursal, e.id_producto, e.id_presentacion, e.motivo, e.id_usuario, e.fecha_alta,
                   p.codigo, p.nombre, pr.sku, pr.nombre
            FROM exclusion_surtido_sucursal e
            INNER JOIN producto p ON p.id_producto = e.id_producto
            LEFT JOIN presentacion pr ON pr.id_presentacion = e.id_presentacion
            WHERE e.id_sucursal = @idSucursal
            ORDER BY p.nombre, COALESCE(e.id_presentacion, 0);
            """);
        command.Parameters.AddWithValue("idSucursal", idSucursal);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var exclusiones = new List<ExclusionDeSurtido>();
        while (await reader.ReadAsync(cancellationToken))
        {
            exclusiones.Add(new ExclusionDeSurtido(
                new ExclusionSurtido(
                    reader.GetInt32(0),
                    reader.GetInt32(1),
                    reader.IsDBNull(2) ? null : reader.GetInt32(2),
                    reader.IsDBNull(3) ? null : reader.GetString(3),
                    reader.GetInt32(4),
                    reader.GetFieldValue<DateTimeOffset>(5)),
                reader.GetString(6),
                reader.GetString(7),
                reader.IsDBNull(8) ? null : reader.GetString(8),
                reader.IsDBNull(9) ? null : reader.GetString(9)));
        }

        return exclusiones;
    }

    public async Task<bool> ExcluirAsync(
        ExclusionSurtido exclusion,
        CancellationToken cancellationToken = default)
    {
        // El índice de unicidad es funcional sobre COALESCE(id_presentacion, 0),
        // así que ON CONFLICT no puede nombrarlo por columnas: reexcluir se
        // resuelve borrando la fila equivalente antes de insertar.
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        await using (var limpieza = connection.CreateCommand())
        {
            limpieza.Transaction = transaction;
            limpieza.CommandText = """
                DELETE FROM exclusion_surtido_sucursal
                WHERE id_sucursal = @idSucursal
                  AND id_producto = @idProducto
                  AND COALESCE(id_presentacion, 0) = COALESCE(@idPresentacion, 0);
                """;
            limpieza.Parameters.AddWithValue("idSucursal", exclusion.IdSucursal);
            limpieza.Parameters.AddWithValue("idProducto", exclusion.IdProducto);
            Agregar(limpieza, "idPresentacion", NpgsqlDbType.Integer, exclusion.IdPresentacion);
            await limpieza.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var insercion = connection.CreateCommand();
        insercion.Transaction = transaction;
        insercion.CommandText = """
            INSERT INTO exclusion_surtido_sucursal (
                id_sucursal, id_producto, id_presentacion, motivo, id_usuario)
            VALUES (@idSucursal, @idProducto, @idPresentacion, @motivo, @idUsuario);
            """;
        insercion.Parameters.AddWithValue("idSucursal", exclusion.IdSucursal);
        insercion.Parameters.AddWithValue("idProducto", exclusion.IdProducto);
        Agregar(insercion, "idPresentacion", NpgsqlDbType.Integer, exclusion.IdPresentacion);
        Agregar(insercion, "motivo", NpgsqlDbType.Varchar, exclusion.Motivo);
        insercion.Parameters.AddWithValue("idUsuario", exclusion.IdUsuario);

        try
        {
            await insercion.ExecuteNonQueryAsync(cancellationToken);
        }
        catch (PostgresException exception)
            when (exception.SqlState is ViolacionClaveForanea or ViolacionUnicidad)
        {
            await transaction.RollbackAsync(cancellationToken);
            return false;
        }

        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public async Task<bool> IncluirAsync(
        int idSucursal,
        int idProducto,
        int? idPresentacion,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            DELETE FROM exclusion_surtido_sucursal
            WHERE id_sucursal = @idSucursal
              AND id_producto = @idProducto
              AND COALESCE(id_presentacion, 0) = COALESCE(@idPresentacion, 0);
            """);
        command.Parameters.AddWithValue("idSucursal", idSucursal);
        command.Parameters.AddWithValue("idProducto", idProducto);
        Agregar(command, "idPresentacion", NpgsqlDbType.Integer, idPresentacion);

        return await command.ExecuteNonQueryAsync(cancellationToken) > 0;
    }

    public async Task<CandidatosPrecio> ResolverAsync(
        int idLista,
        int idSucursal,
        int idProducto,
        int? idPresentacion,
        DateTimeOffset fecha,
        CancellationToken cancellationToken = default)
    {
        // La restricción de exclusión de V013 garantiza que ninguna de las dos
        // subconsultas de precio devuelva más de una fila: nunca hay dos
        // vigencias aplicables al mismo instante, así que no hay que desempatar.
        await using var command = dataSource.CreateCommand("""
            WITH prod AS (
                SELECT id_producto, estado, vendible, venta_granel
                FROM producto WHERE id_producto = @idProducto
            ),
            pres AS (
                SELECT id_presentacion, id_producto, activo, habilitada_venta
                FROM presentacion
                WHERE @idPresentacion IS NOT NULL AND id_presentacion = @idPresentacion
            ),
            precio_global AS (
                SELECT id_precio, importe, lower(vigencia) AS desde,
                       CASE WHEN upper(vigencia) = 'infinity' THEN NULL ELSE upper(vigencia) END AS hasta,
                       id_usuario, fecha_alta
                FROM precio_lista
                WHERE id_lista = @idLista
                  AND id_producto = @idProducto
                  AND COALESCE(id_presentacion, 0) = COALESCE(@idPresentacion, 0)
                  AND vigencia @> @fecha
            ),
            precio_sucursal AS (
                SELECT id_precio_sucursal, importe, lower(vigencia) AS desde,
                       CASE WHEN upper(vigencia) = 'infinity' THEN NULL ELSE upper(vigencia) END AS hasta,
                       id_usuario, fecha_alta
                FROM precio_lista_sucursal
                WHERE id_lista = @idLista
                  AND id_sucursal = @idSucursal
                  AND id_producto = @idProducto
                  AND COALESCE(id_presentacion, 0) = COALESCE(@idPresentacion, 0)
                  AND vigencia @> @fecha
            )
            SELECT
                EXISTS (SELECT 1 FROM prod),
                CASE
                    WHEN @idPresentacion IS NULL THEN
                        (SELECT venta_granel AND vendible AND estado = 'ACTIVO' FROM prod)
                    ELSE
                        (SELECT pr.activo AND pr.habilitada_venta AND p.vendible AND p.estado = 'ACTIVO'
                         FROM pres pr INNER JOIN prod p ON p.id_producto = pr.id_producto)
                END,
                EXISTS (
                    SELECT 1 FROM exclusion_surtido_sucursal e
                    WHERE e.id_sucursal = @idSucursal
                      AND e.id_producto = @idProducto
                      AND (e.id_presentacion IS NULL OR e.id_presentacion = @idPresentacion)),
                (SELECT id_precio FROM precio_global),
                (SELECT importe FROM precio_global),
                (SELECT desde FROM precio_global),
                (SELECT hasta FROM precio_global),
                (SELECT id_usuario FROM precio_global),
                (SELECT fecha_alta FROM precio_global),
                (SELECT id_precio_sucursal FROM precio_sucursal),
                (SELECT importe FROM precio_sucursal),
                (SELECT desde FROM precio_sucursal),
                (SELECT hasta FROM precio_sucursal),
                (SELECT id_usuario FROM precio_sucursal),
                (SELECT fecha_alta FROM precio_sucursal);
            """);
        command.Parameters.AddWithValue("idLista", idLista);
        command.Parameters.AddWithValue("idSucursal", idSucursal);
        command.Parameters.AddWithValue("idProducto", idProducto);
        Agregar(command, "idPresentacion", NpgsqlDbType.Integer, idPresentacion);
        Agregar(command, "fecha", NpgsqlDbType.TimestampTz, fecha);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return new CandidatosPrecio(false, false, false, null, null);
        }

        var global = reader.IsDBNull(3)
            ? null
            : new PrecioLista(
                reader.GetInt64(3),
                idLista,
                idProducto,
                idPresentacion,
                reader.GetDecimal(4),
                new Vigencia(
                    reader.GetFieldValue<DateTimeOffset>(5),
                    reader.IsDBNull(6) ? null : reader.GetFieldValue<DateTimeOffset>(6)),
                reader.GetInt32(7),
                reader.GetFieldValue<DateTimeOffset>(8));

        var sucursal = reader.IsDBNull(9)
            ? null
            : new PrecioSucursal(
                reader.GetInt64(9),
                idLista,
                idSucursal,
                idProducto,
                idPresentacion,
                reader.GetDecimal(10),
                new Vigencia(
                    reader.GetFieldValue<DateTimeOffset>(11),
                    reader.IsDBNull(12) ? null : reader.GetFieldValue<DateTimeOffset>(12)),
                reader.GetInt32(13),
                reader.GetFieldValue<DateTimeOffset>(14));

        return new CandidatosPrecio(
            reader.GetBoolean(0),
            !reader.IsDBNull(1) && reader.GetBoolean(1),
            reader.GetBoolean(2),
            global,
            sucursal);
    }

    public async Task<IReadOnlyList<ModalidadSinPrecio>> ListarFaltantesAsync(
        int idLista,
        DateTimeOffset fecha,
        CancellationToken cancellationToken = default)
    {
        // Las dos ramas del UNION son las dos formas de modalidad vendible: una
        // presentación habilitada, o el granel por unidad base. Un precio cero es
        // un precio y por eso el faltante se define por ausencia de fila.
        await using var command = dataSource.CreateCommand("""
            WITH modalidades AS (
                SELECT p.id_producto, p.codigo, p.nombre,
                       pr.id_presentacion, pr.sku, pr.nombre AS nombre_presentacion, FALSE AS es_granel
                FROM producto p
                INNER JOIN presentacion pr ON pr.id_producto = p.id_producto
                WHERE p.estado = 'ACTIVO' AND p.vendible AND pr.activo AND pr.habilitada_venta
                UNION ALL
                SELECT p.id_producto, p.codigo, p.nombre, NULL, NULL, NULL, TRUE
                FROM producto p
                WHERE p.estado = 'ACTIVO' AND p.vendible AND p.venta_granel
            )
            SELECT m.id_producto, m.codigo, m.nombre,
                   m.id_presentacion, m.sku, m.nombre_presentacion, m.es_granel
            FROM modalidades m
            WHERE NOT EXISTS (
                SELECT 1 FROM precio_lista pl
                WHERE pl.id_lista = @idLista
                  AND pl.id_producto = m.id_producto
                  AND COALESCE(pl.id_presentacion, 0) = COALESCE(m.id_presentacion, 0)
                  AND pl.vigencia @> @fecha)
            ORDER BY m.nombre, COALESCE(m.id_presentacion, 0);
            """);
        command.Parameters.AddWithValue("idLista", idLista);
        Agregar(command, "fecha", NpgsqlDbType.TimestampTz, fecha);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var faltantes = new List<ModalidadSinPrecio>();
        while (await reader.ReadAsync(cancellationToken))
        {
            faltantes.Add(new ModalidadSinPrecio(
                reader.GetInt32(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.IsDBNull(3) ? null : reader.GetInt32(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.IsDBNull(5) ? null : reader.GetString(5),
                reader.GetBoolean(6)));
        }

        return faltantes;
    }

    private async Task<AltaPrecio> CerrarVigenciaAsync(
        string tabla,
        string clave,
        long identificador,
        DateTimeOffset hasta,
        CancellationToken cancellationToken)
    {
        // Adelantar el fin nunca genera un solapamiento, pero atrasarlo sí puede
        // pisar la vigencia siguiente. Esa decisión la toma el motor.
        await using var command = dataSource.CreateCommand($"""
            UPDATE {tabla}
            SET vigencia = tstzrange(lower(vigencia), @hasta, '[)')
            WHERE {clave} = @id AND lower(vigencia) < @hasta;
            """);
        command.Parameters.AddWithValue("id", identificador);
        Agregar(command, "hasta", NpgsqlDbType.TimestampTz, hasta);

        try
        {
            return await command.ExecuteNonQueryAsync(cancellationToken) > 0
                ? AltaPrecio.Confirmado
                : AltaPrecio.NoEncontrado;
        }
        catch (PostgresException exception) when (exception.SqlState == ViolacionExclusion)
        {
            return AltaPrecio.VigenciaSolapada;
        }
    }

    private static async Task<(AltaPrecio Estado, long? IdPrecio)> InsertarAsync(
        NpgsqlCommand command,
        CancellationToken cancellationToken)
    {
        try
        {
            return (AltaPrecio.Confirmado, (long)(await command.ExecuteScalarAsync(cancellationToken))!);
        }
        catch (PostgresException exception) when (exception.SqlState == ViolacionExclusion)
        {
            return (AltaPrecio.VigenciaSolapada, null);
        }
        catch (PostgresException exception) when (exception.SqlState == ViolacionClaveForanea)
        {
            return (AltaPrecio.ReferenciaInvalida, null);
        }
    }

    private static void Filtrar(NpgsqlCommand command, FiltroPrecios filtro)
    {
        command.Parameters.AddWithValue("idLista", filtro.IdLista);
        Agregar(command, "idProducto", NpgsqlDbType.Integer, filtro.IdProducto);
        Agregar(command, "idCategoria", NpgsqlDbType.Integer, filtro.IdCategoria);
        Agregar(
            command,
            "texto",
            NpgsqlDbType.Varchar,
            string.IsNullOrWhiteSpace(filtro.Texto) ? null : filtro.Texto.Trim());
        Agregar(
            command,
            "estado",
            NpgsqlDbType.Varchar,
            filtro.Estado?.ToString().ToUpperInvariant());
        Agregar(command, "referencia", NpgsqlDbType.TimestampTz, filtro.Referencia);
    }

    private static void Parametrizar(NpgsqlCommand command, PrecioLista precio)
    {
        Parametrizar(
            command,
            precio.IdLista,
            precio.IdProducto,
            precio.IdPresentacion,
            precio.Importe,
            precio.Vigencia,
            precio.IdUsuario);
    }

    private static void Parametrizar(
        NpgsqlCommand command,
        int idLista,
        int idProducto,
        int? idPresentacion,
        decimal importe,
        Vigencia vigencia,
        int idUsuario)
    {
        command.Parameters.AddWithValue("idLista", idLista);
        command.Parameters.AddWithValue("idProducto", idProducto);
        Agregar(command, "idPresentacion", NpgsqlDbType.Integer, idPresentacion);
        command.Parameters.AddWithValue("importe", importe);
        Agregar(command, "desde", NpgsqlDbType.TimestampTz, vigencia.Desde);
        Agregar(command, "hasta", NpgsqlDbType.TimestampTz, vigencia.Hasta);
        command.Parameters.AddWithValue("idUsuario", idUsuario);
    }

    private static PrecioLista LeerGlobal(NpgsqlDataReader reader)
    {
        return new PrecioLista(
            reader.GetInt64(0),
            reader.GetInt32(1),
            reader.GetInt32(2),
            reader.IsDBNull(3) ? null : reader.GetInt32(3),
            reader.GetDecimal(4),
            new Vigencia(
                reader.GetFieldValue<DateTimeOffset>(5),
                reader.IsDBNull(6) ? null : reader.GetFieldValue<DateTimeOffset>(6)),
            reader.GetInt32(7),
            reader.GetFieldValue<DateTimeOffset>(8));
    }

    private static PrecioSucursal LeerSucursal(NpgsqlDataReader reader)
    {
        return new PrecioSucursal(
            reader.GetInt64(0),
            reader.GetInt32(1),
            reader.GetInt32(2),
            reader.GetInt32(3),
            reader.IsDBNull(4) ? null : reader.GetInt32(4),
            reader.GetDecimal(5),
            new Vigencia(
                reader.GetFieldValue<DateTimeOffset>(6),
                reader.IsDBNull(7) ? null : reader.GetFieldValue<DateTimeOffset>(7)),
            reader.GetInt32(8),
            reader.GetFieldValue<DateTimeOffset>(9));
    }

    private static void Agregar(NpgsqlCommand command, string nombre, NpgsqlDbType tipo, object? valor)
    {
        command.Parameters.Add(new NpgsqlParameter(nombre, tipo) { Value = valor ?? DBNull.Value });
    }
}
