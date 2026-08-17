using Npgsql;
using NpgsqlTypes;

namespace Distribuidora.Backend.Produccion;

public enum AltaReceta
{
    Confirmada,
    NoEncontrada,
    EstadoInvalido,
    Duplicada,
    Ciclo
}

public interface IRecetaRepository
{
    Task<Receta?> ObtenerAsync(int idReceta, CancellationToken cancellationToken = default);

    Task<Receta?> ObtenerPorProductoAsync(
        int idProducto,
        CancellationToken cancellationToken = default);

    Task<VersionDeReceta?> ObtenerVersionAsync(
        int idRecetaVersion,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Receta>> ListarAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Crea la receta si el producto todavía no tenía, y le agrega una versión en
    /// borrador con sus insumos. Todo en una transacción: una receta sin versión
    /// no sirve para nada y habría que limpiarla a mano.
    /// </summary>
    Task<(AltaReceta Estado, int? IdRecetaVersion)> CrearVersionAsync(
        int idProducto,
        SolicitudVersion solicitud,
        int idUsuario,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Activa una versión en borrador. Cierra la vigencia de la que estaba activa
    /// y comprueba que la red de recetas no forme un ciclo.
    /// </summary>
    Task<AltaReceta> ActivarAsync(
        int idRecetaVersion,
        CancellationToken cancellationToken = default);

    Task<AltaReceta> DesactivarAsync(
        int idRecetaVersion,
        CancellationToken cancellationToken = default);
}

public sealed class NpgsqlRecetaRepository : IRecetaRepository
{
    private readonly NpgsqlDataSource dataSource;

    public NpgsqlRecetaRepository(NpgsqlDataSource dataSource)
    {
        this.dataSource = dataSource;
    }

    private const string SeleccionReceta = """
        SELECT r.id_receta, r.id_producto, p.codigo, p.nombre, u.simbolo, u.decimales
        FROM receta r
        JOIN producto p ON p.id_producto = r.id_producto
        JOIN unidad_medida u ON u.id_unidad = p.id_unidad_base
        """;

    public async Task<Receta?> ObtenerAsync(
        int idReceta,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return await LeerRecetaAsync(
            connection, $"{SeleccionReceta} WHERE r.id_receta = @id;", idReceta, cancellationToken);
    }

    public async Task<Receta?> ObtenerPorProductoAsync(
        int idProducto,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return await LeerRecetaAsync(
            connection,
            $"{SeleccionReceta} WHERE r.id_producto = @id;",
            idProducto,
            cancellationToken);
    }

    public async Task<VersionDeReceta?> ObtenerVersionAsync(
        int idRecetaVersion,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id_receta_version, id_receta, version, estado, cantidad_salida,
                   cantidad_minima, incremento, vigencia_desde, vigencia_hasta
            FROM receta_version
            WHERE id_receta_version = @id;
            """;
        command.Parameters.AddWithValue("id", idRecetaVersion);

        VersionDeReceta? version = null;
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            if (await reader.ReadAsync(cancellationToken))
            {
                version = LeerVersion(reader, Array.Empty<InsumoDeReceta>());
            }
        }

        if (version is null)
        {
            return null;
        }

        var insumos = await LeerInsumosAsync(
            connection, new[] { version.IdRecetaVersion }, cancellationToken);

        return version with
        {
            Insumos = insumos.TryGetValue(version.IdRecetaVersion, out var lista)
                ? lista
                : Array.Empty<InsumoDeReceta>()
        };
    }

    public async Task<IReadOnlyList<Receta>> ListarAsync(
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);

        var recetas = new List<(int IdReceta, int IdProducto, string Codigo, string Nombre,
            string Unidad, int Decimales)>();

        await using (var command = connection.CreateCommand())
        {
            command.CommandText = $"{SeleccionReceta} ORDER BY p.nombre;";
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                recetas.Add((
                    reader.GetInt32(0),
                    reader.GetInt32(1),
                    reader.GetString(2),
                    reader.GetString(3),
                    reader.GetString(4),
                    reader.GetInt32(5)));
            }
        }

        if (recetas.Count == 0)
        {
            return Array.Empty<Receta>();
        }

        var versiones = await LeerVersionesAsync(
            connection, recetas.Select(receta => receta.IdReceta).ToArray(), cancellationToken);

        return recetas
            .Select(receta => new Receta(
                receta.IdReceta,
                receta.IdProducto,
                receta.Codigo,
                receta.Nombre,
                receta.Unidad,
                receta.Decimales,
                versiones.TryGetValue(receta.IdReceta, out var lista)
                    ? lista
                    : Array.Empty<VersionDeReceta>()))
            .ToArray();
    }

    public async Task<(AltaReceta Estado, int? IdRecetaVersion)> CrearVersionAsync(
        int idProducto,
        SolicitudVersion solicitud,
        int idUsuario,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        int idReceta;
        await using (var alta = connection.CreateCommand())
        {
            alta.Transaction = transaction;

            // La receta se crea sola la primera vez. El DO NOTHING con el RETURNING
            // de la consulta posterior evita distinguir dos caminos: para quien
            // llama, pedir una versión de un producto sin receta y de uno que ya
            // la tiene es la misma operación.
            alta.CommandText = """
                INSERT INTO receta (id_producto, id_usuario)
                VALUES (@idProducto, @idUsuario)
                ON CONFLICT (id_producto) DO NOTHING;

                SELECT id_receta FROM receta WHERE id_producto = @idProducto;
                """;
            alta.Parameters.AddWithValue("idProducto", idProducto);
            alta.Parameters.AddWithValue("idUsuario", idUsuario);

            if (await alta.ExecuteScalarAsync(cancellationToken) is not int identificador)
            {
                await transaction.RollbackAsync(cancellationToken);
                return (AltaReceta.NoEncontrada, null);
            }

            idReceta = identificador;
        }

        int idVersion;
        await using (var version = connection.CreateCommand())
        {
            version.Transaction = transaction;

            // El número sale de la propia tabla dentro de la transacción, así que
            // dos altas simultáneas no eligen el mismo: la única de
            // (id_receta, version) las serializa y la segunda reintenta.
            version.CommandText = """
                INSERT INTO receta_version (
                    id_receta, version, cantidad_salida, cantidad_minima, incremento, id_usuario)
                SELECT @idReceta,
                       COALESCE(MAX(v.version), 0) + 1,
                       @salida, @minimo, @incremento, @idUsuario
                FROM receta_version v
                WHERE v.id_receta = @idReceta
                RETURNING id_receta_version;
                """;
            version.Parameters.AddWithValue("idReceta", idReceta);
            version.Parameters.AddWithValue("salida", solicitud.CantidadSalida);
            version.Parameters.AddWithValue("minimo", solicitud.CantidadMinima);
            version.Parameters.AddWithValue("incremento", solicitud.Incremento);
            version.Parameters.AddWithValue("idUsuario", idUsuario);

            idVersion = (int)(await version.ExecuteScalarAsync(cancellationToken))!;
        }

        foreach (var insumo in solicitud.Insumos)
        {
            await using var alta = connection.CreateCommand();
            alta.Transaction = transaction;
            alta.CommandText = """
                INSERT INTO receta_insumo (id_receta_version, id_producto, cantidad_base)
                VALUES (@idVersion, @idProducto, @cantidad)
                ON CONFLICT (id_receta_version, id_producto) DO NOTHING;
                """;
            alta.Parameters.AddWithValue("idVersion", idVersion);
            alta.Parameters.AddWithValue("idProducto", insumo.IdProducto);
            alta.Parameters.AddWithValue("cantidad", insumo.CantidadBase);

            if (await alta.ExecuteNonQueryAsync(cancellationToken) == 0)
            {
                await transaction.RollbackAsync(cancellationToken);
                return (AltaReceta.Duplicada, null);
            }
        }

        await transaction.CommitAsync(cancellationToken);
        return (AltaReceta.Confirmada, idVersion);
    }

    public async Task<AltaReceta> ActivarAsync(
        int idRecetaVersion,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        // Se bloquea la receta antes de mirar la red de insumos. Sin este bloqueo,
        // dos activaciones simultáneas de recetas que se usan entre sí verían cada
        // una la red anterior a la otra y las dos pasarían, dejando el ciclo que
        // esta comprobación existe para impedir.
        (int Receta, int Producto)? bloqueada = null;
        await using (var bloqueo = connection.CreateCommand())
        {
            bloqueo.Transaction = transaction;
            bloqueo.CommandText = """
                SELECT r.id_receta, r.id_producto
                FROM receta_version v
                JOIN receta r ON r.id_receta = v.id_receta
                WHERE v.id_receta_version = @id AND v.estado = 'BORRADOR'
                FOR UPDATE OF r;
                """;
            bloqueo.Parameters.AddWithValue("id", idRecetaVersion);

            // Se lee y se cierra el lector antes de decidir. Deshacer la
            // transacción con el lector todavía abierto deja el comando en curso
            // sobre la conexión, y la operación siguiente falla por eso y no por
            // el motivo que la hizo abortar.
            await using var reader = await bloqueo.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken))
            {
                bloqueada = (reader.GetInt32(0), reader.GetInt32(1));
            }
        }

        if (bloqueada is not { } origen)
        {
            await transaction.RollbackAsync(cancellationToken);
            return AltaReceta.EstadoInvalido;
        }

        var (idReceta, idProducto) = origen;

        if (await FormaCicloAsync(
                connection, transaction, idRecetaVersion, idProducto, cancellationToken))
        {
            await transaction.RollbackAsync(cancellationToken);
            return AltaReceta.Ciclo;
        }

        await using (var cierre = connection.CreateCommand())
        {
            cierre.Transaction = transaction;
            cierre.CommandText = """
                UPDATE receta_version
                SET estado = 'INACTIVA', vigencia_hasta = NOW(), fecha_estado = NOW()
                WHERE id_receta = @idReceta AND estado = 'ACTIVA';
                """;
            cierre.Parameters.AddWithValue("idReceta", idReceta);
            await cierre.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var activacion = connection.CreateCommand())
        {
            activacion.Transaction = transaction;

            // La condición de estado viaja dentro de la sentencia, como en el resto
            // del sistema: dos activaciones simultáneas de la misma versión no
            // aplican las dos.
            activacion.CommandText = """
                UPDATE receta_version
                SET estado = 'ACTIVA', vigencia_desde = NOW(), fecha_estado = NOW()
                WHERE id_receta_version = @id AND estado = 'BORRADOR';
                """;
            activacion.Parameters.AddWithValue("id", idRecetaVersion);

            if (await activacion.ExecuteNonQueryAsync(cancellationToken) == 0)
            {
                await transaction.RollbackAsync(cancellationToken);
                return AltaReceta.EstadoInvalido;
            }
        }

        await transaction.CommitAsync(cancellationToken);
        return AltaReceta.Confirmada;
    }

    public async Task<AltaReceta> DesactivarAsync(
        int idRecetaVersion,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE receta_version
            SET estado = 'INACTIVA', vigencia_hasta = NOW(), fecha_estado = NOW()
            WHERE id_receta_version = @id AND estado = 'ACTIVA';
            """;
        command.Parameters.AddWithValue("id", idRecetaVersion);

        return await command.ExecuteNonQueryAsync(cancellationToken) == 1
            ? AltaReceta.Confirmada
            : AltaReceta.EstadoInvalido;
    }

    /// <summary>
    /// ¿Activar esta versión haría que el producto terminado dependa de sí mismo?
    ///
    /// Se recorre hacia abajo desde los insumos de la versión que se quiere
    /// activar: para cada uno, si es elaborable, sus propios insumos según su
    /// versión activa, y así. Si en ese descenso reaparece el producto terminado,
    /// hay ciclo.
    ///
    /// El recorrido va por versiones activas y por la que se está activando: una
    /// versión en borrador de otra receta todavía no rige, y hacerla contar
    /// rechazaría activaciones por un ciclo que no existe.
    /// </summary>
    private static async Task<bool> FormaCicloAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        int idRecetaVersion,
        int idProducto,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;

        // El UNION -- y no UNION ALL -- corta la recursión: sin él, una red que ya
        // tuviera un ciclo entre otros dos productos haría girar la consulta para
        // siempre en lugar de contestar.
        command.CommandText = """
            WITH RECURSIVE dependencia AS (
                SELECT i.id_producto
                FROM receta_insumo i
                WHERE i.id_receta_version = @idVersion

                UNION

                SELECT i.id_producto
                FROM dependencia d
                JOIN receta r ON r.id_producto = d.id_producto
                JOIN receta_version v
                     ON v.id_receta = r.id_receta AND v.estado = 'ACTIVA'
                JOIN receta_insumo i ON i.id_receta_version = v.id_receta_version
            )
            SELECT EXISTS (SELECT 1 FROM dependencia WHERE id_producto = @idProducto);
            """;
        command.Parameters.AddWithValue("idVersion", idRecetaVersion);
        command.Parameters.AddWithValue("idProducto", idProducto);

        return (bool)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    private static async Task<Receta?> LeerRecetaAsync(
        NpgsqlConnection connection,
        string sql,
        int identificador,
        CancellationToken cancellationToken)
    {
        int idReceta;
        int idProducto;
        string codigo;
        string nombre;
        string unidad;
        int decimales;

        await using (var command = connection.CreateCommand())
        {
            command.CommandText = sql;
            command.Parameters.AddWithValue("id", identificador);

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                return null;
            }

            idReceta = reader.GetInt32(0);
            idProducto = reader.GetInt32(1);
            codigo = reader.GetString(2);
            nombre = reader.GetString(3);
            unidad = reader.GetString(4);
            decimales = reader.GetInt32(5);
        }

        var versiones = await LeerVersionesAsync(
            connection, new[] { idReceta }, cancellationToken);

        return new Receta(
            idReceta,
            idProducto,
            codigo,
            nombre,
            unidad,
            decimales,
            versiones.TryGetValue(idReceta, out var lista)
                ? lista
                : Array.Empty<VersionDeReceta>());
    }

    private static async Task<Dictionary<int, IReadOnlyList<VersionDeReceta>>> LeerVersionesAsync(
        NpgsqlConnection connection,
        int[] recetas,
        CancellationToken cancellationToken)
    {
        var porReceta = new Dictionary<int, List<VersionDeReceta>>();
        var identificadores = new List<int>();

        await using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                SELECT id_receta_version, id_receta, version, estado, cantidad_salida,
                       cantidad_minima, incremento, vigencia_desde, vigencia_hasta
                FROM receta_version
                WHERE id_receta = ANY(@recetas)
                ORDER BY id_receta, version DESC;
                """;
            command.Parameters.Add(new NpgsqlParameter(
                "recetas", NpgsqlDbType.Array | NpgsqlDbType.Integer) { Value = recetas });

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                var version = LeerVersion(reader, Array.Empty<InsumoDeReceta>());
                identificadores.Add(version.IdRecetaVersion);

                if (!porReceta.TryGetValue(version.IdReceta, out var lista))
                {
                    lista = new List<VersionDeReceta>();
                    porReceta[version.IdReceta] = lista;
                }

                lista.Add(version);
            }
        }

        if (identificadores.Count == 0)
        {
            return new Dictionary<int, IReadOnlyList<VersionDeReceta>>();
        }

        var insumos = await LeerInsumosAsync(connection, identificadores, cancellationToken);

        return porReceta.ToDictionary(
            entrada => entrada.Key,
            entrada => (IReadOnlyList<VersionDeReceta>)entrada.Value
                .Select(version => version with
                {
                    Insumos = insumos.TryGetValue(version.IdRecetaVersion, out var lista)
                        ? lista
                        : Array.Empty<InsumoDeReceta>()
                })
                .ToArray());
    }

    private static async Task<Dictionary<int, IReadOnlyList<InsumoDeReceta>>> LeerInsumosAsync(
        NpgsqlConnection connection,
        IReadOnlyCollection<int> versiones,
        CancellationToken cancellationToken)
    {
        var porVersion = new Dictionary<int, List<InsumoDeReceta>>();

        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT i.id_receta_version, i.id_producto, p.codigo, p.nombre,
                   i.cantidad_base, u.simbolo, u.decimales
            FROM receta_insumo i
            JOIN producto p ON p.id_producto = i.id_producto
            JOIN unidad_medida u ON u.id_unidad = p.id_unidad_base
            WHERE i.id_receta_version = ANY(@versiones)
            ORDER BY p.nombre;
            """;
        command.Parameters.Add(new NpgsqlParameter(
            "versiones", NpgsqlDbType.Array | NpgsqlDbType.Integer)
        {
            Value = versiones.ToArray()
        });

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var idVersion = reader.GetInt32(0);
            if (!porVersion.TryGetValue(idVersion, out var lista))
            {
                lista = new List<InsumoDeReceta>();
                porVersion[idVersion] = lista;
            }

            lista.Add(new InsumoDeReceta(
                reader.GetInt32(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetDecimal(4),
                reader.GetString(5),
                reader.GetInt32(6)));
        }

        return porVersion.ToDictionary(
            entrada => entrada.Key,
            entrada => (IReadOnlyList<InsumoDeReceta>)entrada.Value);
    }

    private static VersionDeReceta LeerVersion(
        NpgsqlDataReader reader,
        IReadOnlyList<InsumoDeReceta> insumos)
    {
        return new VersionDeReceta(
            reader.GetInt32(0),
            reader.GetInt32(1),
            reader.GetInt32(2),
            reader.GetString(3),
            reader.GetDecimal(4),
            reader.GetDecimal(5),
            reader.GetDecimal(6),
            reader.IsDBNull(7) ? null : reader.GetFieldValue<DateTimeOffset>(7),
            reader.IsDBNull(8) ? null : reader.GetFieldValue<DateTimeOffset>(8),
            insumos);
    }
}
