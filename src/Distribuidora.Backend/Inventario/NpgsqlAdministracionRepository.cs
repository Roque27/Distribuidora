using Npgsql;

namespace Distribuidora.Backend.Inventario;

public interface IAdministracionRepository
{
    Task<Empresa?> ObtenerEmpresaAsync(CancellationToken cancellationToken = default);

    Task GuardarEmpresaAsync(Empresa empresa, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Sucursal>> ListarSucursalesAsync(CancellationToken cancellationToken = default);

    Task<Sucursal?> ObtenerSucursalAsync(int idSucursal, CancellationToken cancellationToken = default);

    Task<int?> CrearSucursalAsync(string codigo, string nombre, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Deposito>> ListarDepositosAsync(int? idSucursal, CancellationToken cancellationToken = default);

    Task<Deposito?> ObtenerDepositoAsync(int idDeposito, CancellationToken cancellationToken = default);

    Task<int?> CrearDepositoAsync(
        int idSucursal,
        string codigo,
        string nombre,
        CancellationToken cancellationToken = default);

    Task<bool> CambiarEstadoDepositoAsync(int idDeposito, bool activo, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<MotivoAjuste>> ListarMotivosAsync(CancellationToken cancellationToken = default);

    Task<MotivoAjuste?> ObtenerMotivoAsync(int idMotivo, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<int>> ListarSucursalesDeUsuarioAsync(int idUsuario, CancellationToken cancellationToken = default);

    /// <summary>
    /// Quita una sucursal del alcance de un usuario. Si la que se quita era la
    /// predeterminada y le quedan otras, una de ellas toma el lugar: un usuario
    /// con sucursales y sin predeterminada obliga a que cada pantalla invente
    /// cuál elegir.
    /// </summary>
    Task<bool> QuitarSucursalAsync(
        int idUsuario,
        int idSucursal,
        CancellationToken cancellationToken = default);

    Task AsignarSucursalAsync(
        int idUsuario,
        int idSucursal,
        bool esPredeterminada,
        CancellationToken cancellationToken = default);
}

public sealed class NpgsqlAdministracionRepository : IAdministracionRepository
{
    private const string ViolacionUnicidad = "23505";
    private const string ViolacionClaveForanea = "23503";

    private readonly NpgsqlDataSource dataSource;

    public NpgsqlAdministracionRepository(NpgsqlDataSource dataSource)
    {
        this.dataSource = dataSource;
    }

    public async Task<Empresa?> ObtenerEmpresaAsync(CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT razon_social, identificacion_fiscal, domicilio, moneda, zona_horaria
            FROM empresa WHERE id_empresa = 1;
            """);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return new Empresa(
            reader.GetString(0),
            reader.IsDBNull(1) ? null : reader.GetString(1),
            reader.IsDBNull(2) ? null : reader.GetString(2),
            reader.GetString(3),
            reader.GetString(4));
    }

    public async Task GuardarEmpresaAsync(Empresa empresa, CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            INSERT INTO empresa (id_empresa, razon_social, identificacion_fiscal, domicilio, moneda, zona_horaria)
            VALUES (1, @razonSocial, @identificacion, @domicilio, @moneda, @zonaHoraria)
            ON CONFLICT (id_empresa) DO UPDATE SET
                razon_social = EXCLUDED.razon_social,
                identificacion_fiscal = EXCLUDED.identificacion_fiscal,
                domicilio = EXCLUDED.domicilio,
                moneda = EXCLUDED.moneda,
                zona_horaria = EXCLUDED.zona_horaria,
                fecha_modificacion = NOW();
            """);
        command.Parameters.AddWithValue("razonSocial", empresa.RazonSocial);
        command.Parameters.Add(new NpgsqlParameter("identificacion", NpgsqlTypes.NpgsqlDbType.Varchar)
        {
            Value = (object?)empresa.IdentificacionFiscal ?? DBNull.Value
        });
        command.Parameters.Add(new NpgsqlParameter("domicilio", NpgsqlTypes.NpgsqlDbType.Varchar)
        {
            Value = (object?)empresa.Domicilio ?? DBNull.Value
        });
        command.Parameters.AddWithValue("moneda", empresa.Moneda);
        command.Parameters.AddWithValue("zonaHoraria", empresa.ZonaHoraria);

        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Sucursal>> ListarSucursalesAsync(CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT id_sucursal, codigo, nombre, activo FROM sucursal ORDER BY nombre;
            """);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        var sucursales = new List<Sucursal>();
        while (await reader.ReadAsync(cancellationToken))
        {
            sucursales.Add(new Sucursal(
                reader.GetInt32(0), reader.GetString(1), reader.GetString(2), reader.GetBoolean(3)));
        }

        return sucursales;
    }

    public async Task<Sucursal?> ObtenerSucursalAsync(int idSucursal, CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT id_sucursal, codigo, nombre, activo FROM sucursal WHERE id_sucursal = @id;
            """);
        command.Parameters.AddWithValue("id", idSucursal);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        return await reader.ReadAsync(cancellationToken)
            ? new Sucursal(reader.GetInt32(0), reader.GetString(1), reader.GetString(2), reader.GetBoolean(3))
            : null;
    }

    public async Task<int?> CrearSucursalAsync(
        string codigo,
        string nombre,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            INSERT INTO sucursal (codigo, nombre) VALUES (@codigo, @nombre) RETURNING id_sucursal;
            """);
        command.Parameters.AddWithValue("codigo", codigo);
        command.Parameters.AddWithValue("nombre", nombre);

        try
        {
            return (int)(await command.ExecuteScalarAsync(cancellationToken))!;
        }
        catch (PostgresException exception) when (exception.SqlState == ViolacionUnicidad)
        {
            return null;
        }
    }

    public async Task<IReadOnlyList<Deposito>> ListarDepositosAsync(
        int? idSucursal,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT id_deposito, id_sucursal, codigo, nombre, es_predeterminado, activo
            FROM deposito
            WHERE (@idSucursal IS NULL OR id_sucursal = @idSucursal)
            ORDER BY nombre;
            """);
        command.Parameters.Add(new NpgsqlParameter("idSucursal", NpgsqlTypes.NpgsqlDbType.Integer)
        {
            Value = (object?)idSucursal ?? DBNull.Value
        });

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var depositos = new List<Deposito>();
        while (await reader.ReadAsync(cancellationToken))
        {
            depositos.Add(Leer(reader));
        }

        return depositos;
    }

    public async Task<Deposito?> ObtenerDepositoAsync(int idDeposito, CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT id_deposito, id_sucursal, codigo, nombre, es_predeterminado, activo
            FROM deposito WHERE id_deposito = @id;
            """);
        command.Parameters.AddWithValue("id", idDeposito);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        return await reader.ReadAsync(cancellationToken) ? Leer(reader) : null;
    }

    public async Task<int?> CrearDepositoAsync(
        int idSucursal,
        string codigo,
        string nombre,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            INSERT INTO deposito (id_sucursal, codigo, nombre)
            VALUES (@idSucursal, @codigo, @nombre)
            RETURNING id_deposito;
            """);
        command.Parameters.AddWithValue("idSucursal", idSucursal);
        command.Parameters.AddWithValue("codigo", codigo);
        command.Parameters.AddWithValue("nombre", nombre);

        try
        {
            return (int)(await command.ExecuteScalarAsync(cancellationToken))!;
        }
        catch (PostgresException exception)
            when (exception.SqlState is ViolacionUnicidad or ViolacionClaveForanea)
        {
            return null;
        }
    }

    public async Task<bool> CambiarEstadoDepositoAsync(
        int idDeposito,
        bool activo,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            UPDATE deposito SET activo = @activo, fecha_modificacion = NOW()
            WHERE id_deposito = @id;
            """);
        command.Parameters.AddWithValue("activo", activo);
        command.Parameters.AddWithValue("id", idDeposito);

        return await command.ExecuteNonQueryAsync(cancellationToken) > 0;
    }

    public async Task<IReadOnlyList<MotivoAjuste>> ListarMotivosAsync(CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT id_motivo, codigo, nombre, activo FROM motivo_ajuste ORDER BY nombre;
            """);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        var motivos = new List<MotivoAjuste>();
        while (await reader.ReadAsync(cancellationToken))
        {
            motivos.Add(new MotivoAjuste(
                reader.GetInt32(0), reader.GetString(1), reader.GetString(2), reader.GetBoolean(3)));
        }

        return motivos;
    }

    public async Task<MotivoAjuste?> ObtenerMotivoAsync(int idMotivo, CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT id_motivo, codigo, nombre, activo FROM motivo_ajuste WHERE id_motivo = @id;
            """);
        command.Parameters.AddWithValue("id", idMotivo);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        return await reader.ReadAsync(cancellationToken)
            ? new MotivoAjuste(reader.GetInt32(0), reader.GetString(1), reader.GetString(2), reader.GetBoolean(3))
            : null;
    }

    public async Task<IReadOnlyList<int>> ListarSucursalesDeUsuarioAsync(
        int idUsuario,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT id_sucursal FROM usuario_sucursal WHERE id_usuario = @idUsuario;
            """);
        command.Parameters.AddWithValue("idUsuario", idUsuario);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var sucursales = new List<int>();
        while (await reader.ReadAsync(cancellationToken))
        {
            sucursales.Add(reader.GetInt32(0));
        }

        return sucursales;
    }

    public async Task<bool> QuitarSucursalAsync(
        int idUsuario,
        int idSucursal,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        await using (var baja = connection.CreateCommand())
        {
            baja.Transaction = transaction;
            baja.CommandText = """
                DELETE FROM usuario_sucursal
                WHERE id_usuario = @idUsuario AND id_sucursal = @idSucursal;
                """;
            baja.Parameters.AddWithValue("idUsuario", idUsuario);
            baja.Parameters.AddWithValue("idSucursal", idSucursal);

            if (await baja.ExecuteNonQueryAsync(cancellationToken) == 0)
            {
                await transaction.RollbackAsync(cancellationToken);
                return false;
            }
        }

        // Si la que se fue era la predeterminada, otra toma el lugar. El índice
        // único parcial admite una sola, así que asignarla cuando no queda
        // ninguna no puede chocar.
        await using (var relevo = connection.CreateCommand())
        {
            relevo.Transaction = transaction;
            relevo.CommandText = """
                UPDATE usuario_sucursal
                SET es_predeterminada = TRUE
                WHERE id_usuario = @idUsuario
                  AND NOT EXISTS (
                      SELECT 1 FROM usuario_sucursal
                      WHERE id_usuario = @idUsuario AND es_predeterminada)
                  AND id_sucursal = (
                      SELECT MIN(id_sucursal) FROM usuario_sucursal WHERE id_usuario = @idUsuario);
                """;
            relevo.Parameters.AddWithValue("idUsuario", idUsuario);
            await relevo.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public async Task AsignarSucursalAsync(
        int idUsuario,
        int idSucursal,
        bool esPredeterminada,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        if (esPredeterminada)
        {
            await using var limpieza = connection.CreateCommand();
            limpieza.Transaction = transaction;
            limpieza.CommandText = """
                UPDATE usuario_sucursal SET es_predeterminada = FALSE
                WHERE id_usuario = @idUsuario AND es_predeterminada;
                """;
            limpieza.Parameters.AddWithValue("idUsuario", idUsuario);
            await limpieza.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var asignacion = connection.CreateCommand();
        asignacion.Transaction = transaction;
        asignacion.CommandText = """
            INSERT INTO usuario_sucursal (id_usuario, id_sucursal, es_predeterminada)
            VALUES (@idUsuario, @idSucursal, @esPredeterminada)
            ON CONFLICT (id_usuario, id_sucursal) DO UPDATE SET
                es_predeterminada = EXCLUDED.es_predeterminada;
            """;
        asignacion.Parameters.AddWithValue("idUsuario", idUsuario);
        asignacion.Parameters.AddWithValue("idSucursal", idSucursal);
        asignacion.Parameters.AddWithValue("esPredeterminada", esPredeterminada);
        await asignacion.ExecuteNonQueryAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);
    }

    private static Deposito Leer(NpgsqlDataReader reader)
    {
        return new Deposito(
            reader.GetInt32(0),
            reader.GetInt32(1),
            reader.GetString(2),
            reader.GetString(3),
            reader.GetBoolean(4),
            reader.GetBoolean(5));
    }
}
