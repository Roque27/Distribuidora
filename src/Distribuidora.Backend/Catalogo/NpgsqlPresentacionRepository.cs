using Npgsql;

namespace Distribuidora.Backend.Catalogo;

public sealed class NpgsqlPresentacionRepository : IPresentacionRepository
{
    private const string ViolacionUnicidad = "23505";
    private const string ViolacionClaveForanea = "23503";
    private const string ViolacionRestriccion = "23514";

    private const string Columnas = """
        id_presentacion, id_producto, sku, nombre, nivel, cantidad_contenida,
        id_unidad_contenida, factor_base, habilitada_compra, habilitada_venta,
        es_base, contenedor_reposicion, controla_cerrada, permite_apertura, activo
        """;

    private readonly NpgsqlDataSource dataSource;

    public NpgsqlPresentacionRepository(NpgsqlDataSource dataSource)
    {
        this.dataSource = dataSource;
    }

    public async Task<IReadOnlyList<Presentacion>> ListarPorProductoAsync(
        int idProducto,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand($"""
            SELECT {Columnas}
            FROM presentacion
            WHERE id_producto = @idProducto
            ORDER BY factor_base;
            """);
        command.Parameters.AddWithValue("idProducto", idProducto);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        var presentaciones = new List<Presentacion>();
        while (await reader.ReadAsync(cancellationToken))
        {
            presentaciones.Add(Leer(reader));
        }

        return presentaciones;
    }

    public async Task<Presentacion?> ObtenerAsync(
        int idPresentacion,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand($"""
            SELECT {Columnas}
            FROM presentacion
            WHERE id_presentacion = @idPresentacion;
            """);
        command.Parameters.AddWithValue("idPresentacion", idPresentacion);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        return await reader.ReadAsync(cancellationToken) ? Leer(reader) : null;
    }

    public async Task<int?> CrearAsync(
        Presentacion presentacion,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            INSERT INTO presentacion (
                id_producto, sku, nombre, nivel, cantidad_contenida, id_unidad_contenida,
                factor_base, habilitada_compra, habilitada_venta, es_base,
                contenedor_reposicion, controla_cerrada, permite_apertura)
            VALUES (
                @idProducto, @sku, @nombre, @nivel, @cantidadContenida, @idUnidadContenida,
                @factorBase, @habilitadaCompra, @habilitadaVenta, @esBase,
                @contenedorReposicion, @controlaCerrada, @permiteApertura)
            RETURNING id_presentacion;
            """);
        command.Parameters.AddWithValue("idProducto", presentacion.IdProducto);
        command.Parameters.AddWithValue("sku", presentacion.Sku);
        command.Parameters.AddWithValue("nombre", presentacion.Nombre);
        command.Parameters.Add(new NpgsqlParameter("nivel", NpgsqlTypes.NpgsqlDbType.Varchar)
        {
            Value = (object?)presentacion.Nivel ?? DBNull.Value
        });
        command.Parameters.AddWithValue("cantidadContenida", presentacion.CantidadContenida);
        command.Parameters.AddWithValue("idUnidadContenida", presentacion.IdUnidadContenida);
        command.Parameters.AddWithValue("factorBase", presentacion.FactorBase);
        command.Parameters.AddWithValue("habilitadaCompra", presentacion.HabilitadaCompra);
        command.Parameters.AddWithValue("habilitadaVenta", presentacion.HabilitadaVenta);
        command.Parameters.AddWithValue("esBase", presentacion.EsBase);
        command.Parameters.AddWithValue("contenedorReposicion", presentacion.ContenedorReposicion);
        command.Parameters.AddWithValue("controlaCerrada", presentacion.ControlaCerrada);
        command.Parameters.AddWithValue("permiteApertura", presentacion.PermiteApertura);

        try
        {
            var id = await command.ExecuteScalarAsync(cancellationToken);
            return id is int valor ? valor : null;
        }
        catch (PostgresException exception)
            when (exception.SqlState is ViolacionUnicidad or ViolacionClaveForanea or ViolacionRestriccion)
        {
            return null;
        }
    }

    public async Task<bool> ActualizarAsync(
        int idPresentacion,
        string nombre,
        bool habilitadaCompra,
        bool habilitadaVenta,
        bool controlaCerrada,
        bool permiteApertura,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            UPDATE presentacion
            SET nombre = @nombre,
                habilitada_compra = @habilitadaCompra,
                habilitada_venta = @habilitadaVenta,
                controla_cerrada = @controlaCerrada,
                permite_apertura = @permiteApertura,
                fecha_modificacion = NOW()
            WHERE id_presentacion = @idPresentacion;
            """);
        command.Parameters.AddWithValue("nombre", nombre);
        command.Parameters.AddWithValue("habilitadaCompra", habilitadaCompra);
        command.Parameters.AddWithValue("habilitadaVenta", habilitadaVenta);
        command.Parameters.AddWithValue("controlaCerrada", controlaCerrada);
        command.Parameters.AddWithValue("permiteApertura", permiteApertura);
        command.Parameters.AddWithValue("idPresentacion", idPresentacion);

        return await command.ExecuteNonQueryAsync(cancellationToken) > 0;
    }

    public async Task<bool> CambiarEstadoAsync(
        int idPresentacion,
        bool activo,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            UPDATE presentacion
            SET activo = @activo,
                fecha_baja = CASE WHEN @activo THEN NULL ELSE NOW() END,
                fecha_modificacion = NOW()
            WHERE id_presentacion = @idPresentacion;
            """);
        command.Parameters.AddWithValue("activo", activo);
        command.Parameters.AddWithValue("idPresentacion", idPresentacion);

        return await command.ExecuteNonQueryAsync(cancellationToken) > 0;
    }

    public async Task<IReadOnlyList<CodigoBarras>> ListarCodigosAsync(
        int idPresentacion,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT id_codigo_barras, id_presentacion, codigo, activo
            FROM codigo_barras
            WHERE id_presentacion = @idPresentacion
            ORDER BY id_codigo_barras;
            """);
        command.Parameters.AddWithValue("idPresentacion", idPresentacion);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        var codigos = new List<CodigoBarras>();
        while (await reader.ReadAsync(cancellationToken))
        {
            codigos.Add(new CodigoBarras(
                reader.GetInt32(0),
                reader.GetInt32(1),
                reader.GetString(2),
                reader.GetBoolean(3)));
        }

        return codigos;
    }

    public async Task<int?> AgregarCodigoAsync(
        int idPresentacion,
        string codigo,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            INSERT INTO codigo_barras (id_presentacion, codigo)
            VALUES (@idPresentacion, @codigo)
            RETURNING id_codigo_barras;
            """);
        command.Parameters.AddWithValue("idPresentacion", idPresentacion);
        command.Parameters.AddWithValue("codigo", codigo);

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

    public async Task<bool> InactivarCodigoAsync(
        int idCodigoBarras,
        CancellationToken cancellationToken = default)
    {
        // El codigo permanece en la tabla: el indice unico alcanza a las filas
        // inactivas para que no pueda reasignarse a otra presentacion.
        await using var command = dataSource.CreateCommand("""
            UPDATE codigo_barras
            SET activo = FALSE,
                fecha_baja = NOW()
            WHERE id_codigo_barras = @idCodigoBarras;
            """);
        command.Parameters.AddWithValue("idCodigoBarras", idCodigoBarras);

        return await command.ExecuteNonQueryAsync(cancellationToken) > 0;
    }

    public async Task<(int? IdHija, decimal Cantidad)> ObtenerComposicionAsync(
        int idPresentacionPadre,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT id_presentacion_hija, cantidad
            FROM composicion_presentacion
            WHERE id_presentacion_padre = @idPadre;
            """);
        command.Parameters.AddWithValue("idPadre", idPresentacionPadre);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        if (!await reader.ReadAsync(cancellationToken))
        {
            return (null, 0m);
        }

        return (reader.GetInt32(0), reader.GetDecimal(1));
    }

    public async Task<bool> DefinirComposicionAsync(
        int idPadre,
        int idHija,
        decimal cantidad,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            INSERT INTO composicion_presentacion (id_presentacion_padre, id_presentacion_hija, cantidad)
            VALUES (@idPadre, @idHija, @cantidad)
            ON CONFLICT (id_presentacion_padre) DO UPDATE SET
                id_presentacion_hija = EXCLUDED.id_presentacion_hija,
                cantidad = EXCLUDED.cantidad,
                fecha_modificacion = NOW();
            """);
        command.Parameters.AddWithValue("idPadre", idPadre);
        command.Parameters.AddWithValue("idHija", idHija);
        command.Parameters.AddWithValue("cantidad", cantidad);

        try
        {
            return await command.ExecuteNonQueryAsync(cancellationToken) > 0;
        }
        catch (PostgresException exception)
            when (exception.SqlState is ViolacionClaveForanea or ViolacionRestriccion)
        {
            return false;
        }
    }

    private static Presentacion Leer(NpgsqlDataReader reader)
    {
        return new Presentacion(
            reader.GetInt32(0),
            reader.GetInt32(1),
            reader.GetString(2),
            reader.GetString(3),
            reader.IsDBNull(4) ? null : reader.GetString(4),
            reader.GetDecimal(5),
            reader.GetInt32(6),
            reader.GetDecimal(7),
            reader.GetBoolean(8),
            reader.GetBoolean(9),
            reader.GetBoolean(10),
            reader.GetBoolean(11),
            reader.GetBoolean(12),
            reader.GetBoolean(13),
            reader.GetBoolean(14));
    }
}
