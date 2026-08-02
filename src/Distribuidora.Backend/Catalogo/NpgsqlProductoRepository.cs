using Npgsql;

namespace Distribuidora.Backend.Catalogo;

public sealed class NpgsqlProductoRepository : IProductoRepository
{
    private const string ViolacionUnicidad = "23505";
    private const string ViolacionClaveForanea = "23503";
    private const string ViolacionRestriccion = "23514";

    private const string Columnas = """
        id_producto, codigo, nombre, id_categoria, id_marca, id_unidad_base,
        tipo_fisico, comprable, vendible, elaborable, estado, venta_granel,
        cantidad_minima_venta, incremento_venta
        """;

    private readonly NpgsqlDataSource dataSource;

    public NpgsqlProductoRepository(NpgsqlDataSource dataSource)
    {
        this.dataSource = dataSource;
    }

    public async Task<Pagina<Producto>> BuscarAsync(
        FiltroProductos filtro,
        CancellationToken cancellationToken = default)
    {
        const string condiciones = """
            WHERE (@texto IS NULL
                   OR LOWER(nombre) LIKE '%' || LOWER(@texto) || '%'
                   OR UPPER(TRIM(codigo)) LIKE '%' || UPPER(TRIM(@texto)) || '%')
              AND (@idCategoria IS NULL OR id_categoria = @idCategoria)
              AND (@estado IS NULL OR estado = @estado)
              AND (@comprable IS NULL OR comprable = @comprable)
              AND (@vendible IS NULL OR vendible = @vendible)
              AND (@elaborable IS NULL OR elaborable = @elaborable)
            """;

        await using var conteo = dataSource.CreateCommand($"SELECT count(*) FROM producto {condiciones};");
        AgregarFiltros(conteo, filtro);
        var total = Convert.ToInt32(await conteo.ExecuteScalarAsync(cancellationToken));

        await using var command = dataSource.CreateCommand($"""
            SELECT {Columnas}
            FROM producto
            {condiciones}
            ORDER BY nombre
            LIMIT @tamano OFFSET @salto;
            """);
        AgregarFiltros(command, filtro);
        command.Parameters.AddWithValue("tamano", filtro.Tamano);
        command.Parameters.AddWithValue("salto", (filtro.Numero - 1) * filtro.Tamano);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var productos = new List<Producto>();
        while (await reader.ReadAsync(cancellationToken))
        {
            productos.Add(Leer(reader));
        }

        return new Pagina<Producto>(productos, total, filtro.Numero, filtro.Tamano);
    }

    public async Task<Producto?> ObtenerAsync(int idProducto, CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand($"""
            SELECT {Columnas}
            FROM producto
            WHERE id_producto = @idProducto;
            """);
        command.Parameters.AddWithValue("idProducto", idProducto);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        return await reader.ReadAsync(cancellationToken) ? Leer(reader) : null;
    }

    public async Task<int?> CrearAsync(Producto producto, CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            INSERT INTO producto (
                codigo, nombre, id_categoria, id_marca, id_unidad_base, tipo_fisico,
                comprable, vendible, elaborable, estado, venta_granel,
                cantidad_minima_venta, incremento_venta)
            VALUES (
                @codigo, @nombre, @idCategoria, @idMarca, @idUnidadBase, @tipoFisico,
                @comprable, @vendible, @elaborable, @estado, @ventaGranel,
                @cantidadMinima, @incremento)
            RETURNING id_producto;
            """);
        AgregarDatos(command, producto);
        command.Parameters.AddWithValue("estado", producto.Estado);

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

    public async Task<bool> ActualizarAsync(Producto producto, CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            UPDATE producto
            SET codigo = @codigo,
                nombre = @nombre,
                id_categoria = @idCategoria,
                id_marca = @idMarca,
                id_unidad_base = @idUnidadBase,
                tipo_fisico = @tipoFisico,
                comprable = @comprable,
                vendible = @vendible,
                elaborable = @elaborable,
                venta_granel = @ventaGranel,
                cantidad_minima_venta = @cantidadMinima,
                incremento_venta = @incremento,
                fecha_modificacion = NOW()
            WHERE id_producto = @idProducto;
            """);
        AgregarDatos(command, producto);
        command.Parameters.AddWithValue("idProducto", producto.IdProducto);

        try
        {
            return await command.ExecuteNonQueryAsync(cancellationToken) > 0;
        }
        catch (PostgresException exception)
            when (exception.SqlState is ViolacionUnicidad or ViolacionClaveForanea or ViolacionRestriccion)
        {
            return false;
        }
    }

    public async Task<bool> CambiarEstadoAsync(
        int idProducto,
        string estado,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            UPDATE producto
            SET estado = @estado,
                fecha_baja = CASE WHEN @estado = 'INACTIVO' THEN NOW() ELSE NULL END,
                fecha_modificacion = NOW()
            WHERE id_producto = @idProducto;
            """);
        command.Parameters.AddWithValue("estado", estado);
        command.Parameters.AddWithValue("idProducto", idProducto);

        try
        {
            return await command.ExecuteNonQueryAsync(cancellationToken) > 0;
        }
        catch (PostgresException exception) when (exception.SqlState == ViolacionRestriccion)
        {
            return false;
        }
    }

    public async Task<bool> TieneReferenciasAsync(int idProducto, CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT EXISTS (SELECT 1 FROM presentacion WHERE id_producto = @idProducto);
            """);
        command.Parameters.AddWithValue("idProducto", idProducto);

        return await command.ExecuteScalarAsync(cancellationToken) is true;
    }

    private static void AgregarFiltros(NpgsqlCommand command, FiltroProductos filtro)
    {
        // Los filtros opcionales se tipan explicitamente: un parametro nulo sin
        // tipo declarado impide que PostgreSQL infiera el tipo en `@x IS NULL`.
        Agregar(command, "texto", NpgsqlTypes.NpgsqlDbType.Text, filtro.Texto);
        Agregar(command, "idCategoria", NpgsqlTypes.NpgsqlDbType.Integer, filtro.IdCategoria);
        Agregar(command, "estado", NpgsqlTypes.NpgsqlDbType.Varchar, filtro.Estado);
        Agregar(command, "comprable", NpgsqlTypes.NpgsqlDbType.Boolean, filtro.Comprable);
        Agregar(command, "vendible", NpgsqlTypes.NpgsqlDbType.Boolean, filtro.Vendible);
        Agregar(command, "elaborable", NpgsqlTypes.NpgsqlDbType.Boolean, filtro.Elaborable);
    }

    private static void Agregar(
        NpgsqlCommand command,
        string nombre,
        NpgsqlTypes.NpgsqlDbType tipo,
        object? valor)
    {
        command.Parameters.Add(new NpgsqlParameter(nombre, tipo) { Value = valor ?? DBNull.Value });
    }

    private static void AgregarDatos(NpgsqlCommand command, Producto producto)
    {
        command.Parameters.AddWithValue("codigo", producto.Codigo);
        command.Parameters.AddWithValue("nombre", producto.Nombre);
        command.Parameters.AddWithValue("idCategoria", producto.IdCategoria);
        command.Parameters.AddWithValue("idMarca", (object?)producto.IdMarca ?? DBNull.Value);
        command.Parameters.AddWithValue("idUnidadBase", producto.IdUnidadBase);
        command.Parameters.AddWithValue("tipoFisico", producto.TipoFisico);
        command.Parameters.AddWithValue("comprable", producto.Comprable);
        command.Parameters.AddWithValue("vendible", producto.Vendible);
        command.Parameters.AddWithValue("elaborable", producto.Elaborable);
        command.Parameters.AddWithValue("ventaGranel", producto.VentaGranel);
        command.Parameters.AddWithValue("cantidadMinima", (object?)producto.CantidadMinimaVenta ?? DBNull.Value);
        command.Parameters.AddWithValue("incremento", (object?)producto.IncrementoVenta ?? DBNull.Value);
    }

    private static Producto Leer(NpgsqlDataReader reader)
    {
        return new Producto(
            reader.GetInt32(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetInt32(3),
            reader.IsDBNull(4) ? null : reader.GetInt32(4),
            reader.GetInt32(5),
            reader.GetString(6),
            reader.GetBoolean(7),
            reader.GetBoolean(8),
            reader.GetBoolean(9),
            reader.GetString(10),
            reader.GetBoolean(11),
            reader.IsDBNull(12) ? null : reader.GetDecimal(12),
            reader.IsDBNull(13) ? null : reader.GetDecimal(13));
    }
}
