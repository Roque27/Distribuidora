using Npgsql;
using NpgsqlTypes;

namespace Distribuidora.Backend.Compras;

public sealed class NpgsqlProveedorRepository : IProveedorRepository
{
    private const string ViolacionUnicidad = "23505";
    private const string ViolacionClaveForanea = "23503";
    private const string IndiceIdentificacion = "idx_proveedor_identificacion_activa";

    private readonly NpgsqlDataSource dataSource;

    public NpgsqlProveedorRepository(NpgsqlDataSource dataSource)
    {
        this.dataSource = dataSource;
    }

    public async Task<IReadOnlyList<Proveedor>> ListarAsync(
        bool soloActivos,
        string? texto,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT id_proveedor, codigo, razon_social, identificacion_fiscal,
                   contacto_nombre, contacto_telefono, contacto_email, activo
            FROM proveedor
            WHERE (NOT @soloActivos OR activo)
              AND (@texto IS NULL
                   OR razon_social ILIKE '%' || @texto || '%'
                   OR codigo ILIKE '%' || @texto || '%'
                   OR identificacion_fiscal ILIKE '%' || @texto || '%')
            ORDER BY razon_social;
            """);
        command.Parameters.AddWithValue("soloActivos", soloActivos);
        Agregar(command, "texto", NpgsqlDbType.Varchar, string.IsNullOrWhiteSpace(texto) ? null : texto.Trim());

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var proveedores = new List<Proveedor>();
        while (await reader.ReadAsync(cancellationToken))
        {
            proveedores.Add(Leer(reader));
        }

        return proveedores;
    }

    public async Task<Proveedor?> ObtenerAsync(int idProveedor, CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT id_proveedor, codigo, razon_social, identificacion_fiscal,
                   contacto_nombre, contacto_telefono, contacto_email, activo
            FROM proveedor WHERE id_proveedor = @id;
            """);
        command.Parameters.AddWithValue("id", idProveedor);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? Leer(reader) : null;
    }

    public async Task<(AltaProveedor Estado, int? IdProveedor)> CrearAsync(
        Proveedor proveedor,
        CancellationToken cancellationToken = default)
    {
        // El identificador se toma de la secuencia antes de insertar para poder
        // componer el código con él. Con DEFAULT nextval el código tendría que
        // escribirse en un segundo paso y el proveedor existiría sin código.
        await using var command = dataSource.CreateCommand("""
            INSERT INTO proveedor (
                id_proveedor, codigo, razon_social, identificacion_fiscal,
                contacto_nombre, contacto_telefono, contacto_email, activo)
            SELECT s.id, 'PRV-' || LPAD(s.id::text, 6, '0'), @razonSocial, @identificacion,
                   @contactoNombre, @contactoTelefono, @contactoEmail, @activo
            FROM (SELECT nextval(pg_get_serial_sequence('proveedor', 'id_proveedor')) AS id) s
            RETURNING id_proveedor;
            """);
        Parametrizar(command, proveedor);
        command.Parameters.AddWithValue("activo", proveedor.Activo);

        try
        {
            return (AltaProveedor.Confirmada, (int)(await command.ExecuteScalarAsync(cancellationToken))!);
        }
        catch (PostgresException exception) when (exception.SqlState == ViolacionUnicidad)
        {
            return (Traducir(exception), null);
        }
    }

    public async Task<AltaProveedor> ActualizarAsync(
        Proveedor proveedor,
        CancellationToken cancellationToken = default)
    {
        // El código no se toca: es el identificador interno con el que el
        // proveedor ya aparece en órdenes anteriores.
        await using var command = dataSource.CreateCommand("""
            UPDATE proveedor
            SET razon_social = @razonSocial,
                identificacion_fiscal = @identificacion,
                contacto_nombre = @contactoNombre,
                contacto_telefono = @contactoTelefono,
                contacto_email = @contactoEmail,
                fecha_modificacion = NOW()
            WHERE id_proveedor = @id;
            """);
        command.Parameters.AddWithValue("id", proveedor.IdProveedor);
        Parametrizar(command, proveedor);

        try
        {
            return await command.ExecuteNonQueryAsync(cancellationToken) > 0
                ? AltaProveedor.Confirmada
                : AltaProveedor.NoEncontrado;
        }
        catch (PostgresException exception) when (exception.SqlState == ViolacionUnicidad)
        {
            return Traducir(exception);
        }
    }

    public async Task<AltaProveedor> CambiarEstadoAsync(
        int idProveedor,
        bool activo,
        CancellationToken cancellationToken = default)
    {
        // Reactivar puede chocar con otro proveedor activo que ya tomó la misma
        // identificación fiscal mientras este estaba inactivo.
        await using var command = dataSource.CreateCommand("""
            UPDATE proveedor SET activo = @activo, fecha_modificacion = NOW()
            WHERE id_proveedor = @id;
            """);
        command.Parameters.AddWithValue("activo", activo);
        command.Parameters.AddWithValue("id", idProveedor);

        try
        {
            return await command.ExecuteNonQueryAsync(cancellationToken) > 0
                ? AltaProveedor.Confirmada
                : AltaProveedor.NoEncontrado;
        }
        catch (PostgresException exception) when (exception.SqlState == ViolacionUnicidad)
        {
            return Traducir(exception);
        }
    }

    public async Task<IReadOnlyList<ProveedorProducto>> ListarCodigosAsync(
        int idProveedor,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT id_proveedor, id_producto, id_presentacion, codigo_proveedor
            FROM proveedor_producto
            WHERE id_proveedor = @id
            ORDER BY id_producto, COALESCE(id_presentacion, 0);
            """);
        command.Parameters.AddWithValue("id", idProveedor);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var codigos = new List<ProveedorProducto>();
        while (await reader.ReadAsync(cancellationToken))
        {
            codigos.Add(new ProveedorProducto(
                reader.GetInt32(0),
                reader.GetInt32(1),
                reader.IsDBNull(2) ? null : reader.GetInt32(2),
                reader.GetString(3)));
        }

        return codigos;
    }

    public async Task<bool> AsociarCodigoAsync(
        ProveedorProducto asociacion,
        CancellationToken cancellationToken = default)
    {
        // El índice de unicidad es funcional sobre COALESCE(id_presentacion, 0),
        // así que ON CONFLICT no puede nombrarlo por columnas: la reasignación se
        // resuelve borrando la fila equivalente antes de insertar.
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        await using (var limpieza = connection.CreateCommand())
        {
            limpieza.Transaction = transaction;
            limpieza.CommandText = """
                DELETE FROM proveedor_producto
                WHERE id_proveedor = @idProveedor
                  AND id_producto = @idProducto
                  AND COALESCE(id_presentacion, 0) = COALESCE(@idPresentacion, 0);
                """;
            limpieza.Parameters.AddWithValue("idProveedor", asociacion.IdProveedor);
            limpieza.Parameters.AddWithValue("idProducto", asociacion.IdProducto);
            Agregar(limpieza, "idPresentacion", NpgsqlDbType.Integer, asociacion.IdPresentacion);
            await limpieza.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var insercion = connection.CreateCommand();
        insercion.Transaction = transaction;
        insercion.CommandText = """
            INSERT INTO proveedor_producto (id_proveedor, id_producto, id_presentacion, codigo_proveedor)
            VALUES (@idProveedor, @idProducto, @idPresentacion, @codigo);
            """;
        insercion.Parameters.AddWithValue("idProveedor", asociacion.IdProveedor);
        insercion.Parameters.AddWithValue("idProducto", asociacion.IdProducto);
        Agregar(insercion, "idPresentacion", NpgsqlDbType.Integer, asociacion.IdPresentacion);
        insercion.Parameters.AddWithValue("codigo", asociacion.CodigoProveedor);

        try
        {
            await insercion.ExecuteNonQueryAsync(cancellationToken);
        }
        catch (PostgresException exception) when (exception.SqlState == ViolacionClaveForanea)
        {
            await transaction.RollbackAsync(cancellationToken);
            return false;
        }

        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    private static AltaProveedor Traducir(PostgresException exception)
    {
        return exception.ConstraintName == IndiceIdentificacion
            ? AltaProveedor.IdentificacionDuplicada
            : AltaProveedor.CodigoDuplicado;
    }

    private static void Parametrizar(NpgsqlCommand command, Proveedor proveedor)
    {
        command.Parameters.AddWithValue("razonSocial", proveedor.RazonSocial);
        Agregar(command, "identificacion", NpgsqlDbType.Varchar, proveedor.IdentificacionFiscal);
        Agregar(command, "contactoNombre", NpgsqlDbType.Varchar, proveedor.ContactoNombre);
        Agregar(command, "contactoTelefono", NpgsqlDbType.Varchar, proveedor.ContactoTelefono);
        Agregar(command, "contactoEmail", NpgsqlDbType.Varchar, proveedor.ContactoEmail);
    }

    private static Proveedor Leer(NpgsqlDataReader reader)
    {
        return new Proveedor(
            reader.GetInt32(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.IsDBNull(3) ? null : reader.GetString(3),
            reader.IsDBNull(4) ? null : reader.GetString(4),
            reader.IsDBNull(5) ? null : reader.GetString(5),
            reader.IsDBNull(6) ? null : reader.GetString(6),
            reader.GetBoolean(7));
    }

    private static void Agregar(NpgsqlCommand command, string nombre, NpgsqlDbType tipo, object? valor)
    {
        command.Parameters.Add(new NpgsqlParameter(nombre, tipo) { Value = valor ?? DBNull.Value });
    }
}
