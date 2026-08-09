using Npgsql;
using NpgsqlTypes;
using Distribuidora.Backend.Precios;

namespace Distribuidora.Backend.Clientes;

public sealed class NpgsqlAsignacionComercialRepository : IAsignacionComercialRepository
{
    private const string ViolacionUnicidad = "23505";
    private const string ViolacionExclusion = "23P01";
    private const string ViolacionClaveForanea = "23503";

    /// <summary>
    /// Un <c>hasta</c> nulo se guarda como <c>'infinity'</c> y se lee de vuelta
    /// como nulo, igual que en los precios de V013. El dominio nunca ve un
    /// instante infinito.
    /// </summary>
    private const string Hasta =
        "CASE WHEN upper(a.vigencia) = 'infinity' THEN NULL ELSE upper(a.vigencia) END";

    private readonly NpgsqlDataSource dataSource;

    public NpgsqlAsignacionComercialRepository(NpgsqlDataSource dataSource)
    {
        this.dataSource = dataSource;
    }

    public async Task<IReadOnlyList<SucursalHabilitada>> ListarSucursalesAsync(
        int idCliente,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT cs.id_cliente, cs.id_sucursal, s.codigo, s.nombre,
                   cs.es_principal, cs.activo, cs.fecha_alta
            FROM cliente_sucursal cs
            INNER JOIN sucursal s ON s.id_sucursal = cs.id_sucursal
            WHERE cs.id_cliente = @id
            ORDER BY cs.es_principal DESC, s.nombre;
            """);
        command.Parameters.AddWithValue("id", idCliente);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var sucursales = new List<SucursalHabilitada>();
        while (await reader.ReadAsync(cancellationToken))
        {
            sucursales.Add(new SucursalHabilitada(
                reader.GetInt32(0),
                reader.GetInt32(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetBoolean(4),
                reader.GetBoolean(5),
                reader.GetFieldValue<DateTimeOffset>(6)));
        }

        return sucursales;
    }

    public async Task<AltaCliente> HabilitarSucursalAsync(
        int idCliente,
        int idSucursal,
        bool esPrincipal,
        int idUsuario,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        if (esPrincipal)
        {
            // El índice único parcial admite una sola principal activa, así que
            // retirar la marca anterior y poner la nueva tiene que ser una sola
            // operación o falla a la mitad.
            await using var retiro = connection.CreateCommand();
            retiro.Transaction = transaction;
            retiro.CommandText = """
                UPDATE cliente_sucursal SET es_principal = FALSE
                WHERE id_cliente = @idCliente AND es_principal AND id_sucursal <> @idSucursal;
                """;
            retiro.Parameters.AddWithValue("idCliente", idCliente);
            retiro.Parameters.AddWithValue("idSucursal", idSucursal);
            await retiro.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var alta = connection.CreateCommand();
        alta.Transaction = transaction;
        // Rehabilitar una sucursal revocada es la misma operación que habilitarla
        // por primera vez: la fila se conserva para no perder desde cuándo.
        alta.CommandText = """
            INSERT INTO cliente_sucursal (id_cliente, id_sucursal, es_principal, activo, id_usuario)
            VALUES (@idCliente, @idSucursal, @esPrincipal, TRUE, @idUsuario)
            ON CONFLICT (id_cliente, id_sucursal) DO UPDATE SET
                es_principal = EXCLUDED.es_principal,
                activo = TRUE;
            """;
        alta.Parameters.AddWithValue("idCliente", idCliente);
        alta.Parameters.AddWithValue("idSucursal", idSucursal);
        alta.Parameters.AddWithValue("esPrincipal", esPrincipal);
        alta.Parameters.AddWithValue("idUsuario", idUsuario);

        try
        {
            await alta.ExecuteNonQueryAsync(cancellationToken);
        }
        catch (PostgresException exception)
            when (exception.SqlState is ViolacionClaveForanea or ViolacionUnicidad)
        {
            await transaction.RollbackAsync(cancellationToken);
            return AltaCliente.ReferenciaInvalida;
        }

        await transaction.CommitAsync(cancellationToken);
        return AltaCliente.Confirmada;
    }

    public async Task<AltaCliente> RevocarSucursalAsync(
        int idCliente,
        int idSucursal,
        CancellationToken cancellationToken = default)
    {
        // La principal no se revoca: primero hay que nombrar otra. La condición
        // viaja en la sentencia, así que cero filas afectadas también cubre el
        // caso de que la sucursal ya estuviera revocada.
        await using var command = dataSource.CreateCommand("""
            UPDATE cliente_sucursal SET activo = FALSE
            WHERE id_cliente = @idCliente AND id_sucursal = @idSucursal
              AND activo AND NOT es_principal;
            """);
        command.Parameters.AddWithValue("idCliente", idCliente);
        command.Parameters.AddWithValue("idSucursal", idSucursal);

        return await command.ExecuteNonQueryAsync(cancellationToken) > 0
            ? AltaCliente.Confirmada
            : AltaCliente.NoEncontrado;
    }

    public async Task<IReadOnlyList<AsignacionComercial>> ListarAsignacionesAsync(
        int idCliente,
        TipoAsignacion tipo,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand($"""
            SELECT a.id_asignacion, a.id_cliente, a.id_usuario, u.nombre_usuario, u.activo,
                   lower(a.vigencia), {Hasta}, a.id_usuario_asigna, a.fecha_alta
            FROM {Tabla(tipo)} a
            INNER JOIN usuarios u ON u.id_usuario = a.id_usuario
            WHERE a.id_cliente = @id
            ORDER BY lower(a.vigencia) DESC;
            """);
        command.Parameters.AddWithValue("id", idCliente);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var asignaciones = new List<AsignacionComercial>();
        while (await reader.ReadAsync(cancellationToken))
        {
            asignaciones.Add(new AsignacionComercial(
                reader.GetInt64(0),
                reader.GetInt32(1),
                reader.GetInt32(2),
                reader.GetString(3),
                reader.GetBoolean(4),
                new Vigencia(
                    reader.GetFieldValue<DateTimeOffset>(5),
                    reader.IsDBNull(6) ? null : reader.GetFieldValue<DateTimeOffset>(6)),
                reader.GetInt32(7),
                reader.GetFieldValue<DateTimeOffset>(8)));
        }

        return asignaciones;
    }

    public async Task<(AltaCliente Estado, long? IdAsignacion)> AsignarAsync(
        TipoAsignacion tipo,
        AsignacionComercial asignacion,
        CancellationToken cancellationToken = default)
    {
        var tabla = Tabla(tipo);

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        // Solo se cierra lo que empezó antes. Una asignación que arranca en el
        // mismo instante que la nueva no se puede terminar sin dejar un rango
        // vacío, y ese caso lo rechaza la restricción de exclusión al insertar,
        // que es donde corresponde: son dos vigencias que se pisan.
        await using (var cierre = connection.CreateCommand())
        {
            cierre.Transaction = transaction;
            cierre.CommandText = $"""
                UPDATE {tabla}
                SET vigencia = tstzrange(lower(vigencia), @desde, '[)')
                WHERE id_cliente = @idCliente
                  AND vigencia @> @desde
                  AND lower(vigencia) < @desde;
                """;
            cierre.Parameters.AddWithValue("idCliente", asignacion.IdCliente);
            Agregar(cierre, "desde", NpgsqlDbType.TimestampTz, asignacion.Vigencia.Desde);
            await cierre.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var insercion = connection.CreateCommand();
        insercion.Transaction = transaction;
        insercion.CommandText = $"""
            INSERT INTO {tabla} (id_cliente, id_usuario, vigencia, id_usuario_asigna)
            VALUES (@idCliente, @idUsuario,
                    tstzrange(@desde, COALESCE(@hasta, 'infinity'::timestamptz), '[)'), @idAsigna)
            RETURNING id_asignacion;
            """;
        insercion.Parameters.AddWithValue("idCliente", asignacion.IdCliente);
        insercion.Parameters.AddWithValue("idUsuario", asignacion.IdUsuario);
        Agregar(insercion, "desde", NpgsqlDbType.TimestampTz, asignacion.Vigencia.Desde);
        Agregar(insercion, "hasta", NpgsqlDbType.TimestampTz, asignacion.Vigencia.Hasta);
        insercion.Parameters.AddWithValue("idAsigna", asignacion.IdUsuarioAsigna);

        try
        {
            var identificador = (long)(await insercion.ExecuteScalarAsync(cancellationToken))!;
            await transaction.CommitAsync(cancellationToken);
            return (AltaCliente.Confirmada, identificador);
        }
        catch (PostgresException exception) when (exception.SqlState == ViolacionExclusion)
        {
            await transaction.RollbackAsync(cancellationToken);
            return (AltaCliente.VigenciaSolapada, null);
        }
        catch (PostgresException exception) when (exception.SqlState == ViolacionClaveForanea)
        {
            await transaction.RollbackAsync(cancellationToken);
            return (AltaCliente.ReferenciaInvalida, null);
        }
    }

    public async Task<AltaCliente> CerrarAsignacionAsync(
        TipoAsignacion tipo,
        long idAsignacion,
        DateTimeOffset hasta,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand($"""
            UPDATE {Tabla(tipo)}
            SET vigencia = tstzrange(lower(vigencia), @hasta, '[)')
            WHERE id_asignacion = @id AND lower(vigencia) < @hasta;
            """);
        command.Parameters.AddWithValue("id", idAsignacion);
        Agregar(command, "hasta", NpgsqlDbType.TimestampTz, hasta);

        try
        {
            return await command.ExecuteNonQueryAsync(cancellationToken) > 0
                ? AltaCliente.Confirmada
                : AltaCliente.NoEncontrado;
        }
        catch (PostgresException exception) when (exception.SqlState == ViolacionExclusion)
        {
            return AltaCliente.VigenciaSolapada;
        }
    }

    public async Task<IReadOnlyList<int>> ListarCarteraAsync(
        int idUsuario,
        TipoAsignacion tipo,
        DateTimeOffset fecha,
        CancellationToken cancellationToken = default)
    {
        // Solo clientes activos: uno inactivo no origina pedidos nuevos, así que
        // devolverlo en la cartera obligaría a filtrarlo en cada consumidor.
        await using var command = dataSource.CreateCommand($"""
            SELECT a.id_cliente
            FROM {Tabla(tipo)} a
            INNER JOIN cliente c ON c.id_cliente = a.id_cliente
            WHERE a.id_usuario = @idUsuario AND a.vigencia @> @fecha AND c.activo
            ORDER BY a.id_cliente;
            """);
        command.Parameters.AddWithValue("idUsuario", idUsuario);
        Agregar(command, "fecha", NpgsqlDbType.TimestampTz, fecha);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var cartera = new List<int>();
        while (await reader.ReadAsync(cancellationToken))
        {
            cartera.Add(reader.GetInt32(0));
        }

        return cartera;
    }

    /// <summary>
    /// El nombre de tabla se elige de un conjunto cerrado, nunca se concatena
    /// desde una entrada: es lo único de estas consultas que no puede ir como
    /// parámetro.
    /// </summary>
    private static string Tabla(TipoAsignacion tipo)
    {
        return tipo switch
        {
            TipoAsignacion.Vendedor => "cliente_vendedor",
            TipoAsignacion.Preventista => "cliente_preventista",
            _ => throw new ArgumentOutOfRangeException(nameof(tipo))
        };
    }

    private static void Agregar(NpgsqlCommand command, string nombre, NpgsqlDbType tipo, object? valor)
    {
        command.Parameters.Add(new NpgsqlParameter(nombre, tipo) { Value = valor ?? DBNull.Value });
    }
}
