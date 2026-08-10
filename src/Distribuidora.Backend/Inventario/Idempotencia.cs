using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Npgsql;

namespace Distribuidora.Backend.Inventario;

public sealed record RegistroIdempotencia(
    string Clave,
    int IdUsuario,
    string Operacion,
    string HashCuerpo,
    string? Respuesta,
    int? Estado);

public interface IIdempotenciaRepository
{
    /// <summary>
    /// Reserva la clave. Devuelve <c>true</c> si esta ejecución es la primera y
    /// debe realizar el trabajo; <c>false</c> si otra ya la tomó.
    /// </summary>
    Task<bool> ReservarAsync(
        string clave,
        int idUsuario,
        string operacion,
        string hashCuerpo,
        CancellationToken cancellationToken = default);

    Task<RegistroIdempotencia?> ObtenerAsync(
        string clave,
        int idUsuario,
        CancellationToken cancellationToken = default);

    Task CompletarAsync(
        string clave,
        int idUsuario,
        int estado,
        string respuesta,
        CancellationToken cancellationToken = default);

    Task LiberarAsync(
        string clave,
        int idUsuario,
        CancellationToken cancellationToken = default);
}

public sealed class NpgsqlIdempotenciaRepository : IIdempotenciaRepository
{
    private readonly NpgsqlDataSource dataSource;

    public NpgsqlIdempotenciaRepository(NpgsqlDataSource dataSource)
    {
        this.dataSource = dataSource;
    }

    public async Task<bool> ReservarAsync(
        string clave,
        int idUsuario,
        string operacion,
        string hashCuerpo,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            INSERT INTO idempotencia (clave, id_usuario, operacion, hash_cuerpo)
            VALUES (@clave, @idUsuario, @operacion, @hashCuerpo)
            ON CONFLICT (clave, id_usuario) DO NOTHING;
            """);
        command.Parameters.AddWithValue("clave", clave);
        command.Parameters.AddWithValue("idUsuario", idUsuario);
        command.Parameters.AddWithValue("operacion", operacion);
        command.Parameters.AddWithValue("hashCuerpo", hashCuerpo);

        return await command.ExecuteNonQueryAsync(cancellationToken) > 0;
    }

    public async Task<RegistroIdempotencia?> ObtenerAsync(
        string clave,
        int idUsuario,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT clave, id_usuario, operacion, hash_cuerpo, respuesta, estado
            FROM idempotencia
            WHERE clave = @clave AND id_usuario = @idUsuario;
            """);
        command.Parameters.AddWithValue("clave", clave);
        command.Parameters.AddWithValue("idUsuario", idUsuario);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return new RegistroIdempotencia(
            reader.GetString(0),
            reader.GetInt32(1),
            reader.GetString(2),
            reader.GetString(3),
            reader.IsDBNull(4) ? null : reader.GetString(4),
            reader.IsDBNull(5) ? null : reader.GetInt32(5));
    }

    public async Task CompletarAsync(
        string clave,
        int idUsuario,
        int estado,
        string respuesta,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            UPDATE idempotencia
            SET estado = @estado, respuesta = @respuesta
            WHERE clave = @clave AND id_usuario = @idUsuario;
            """);
        command.Parameters.AddWithValue("estado", estado);
        command.Parameters.AddWithValue("respuesta", respuesta);
        command.Parameters.AddWithValue("clave", clave);
        command.Parameters.AddWithValue("idUsuario", idUsuario);

        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task LiberarAsync(
        string clave,
        int idUsuario,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            DELETE FROM idempotencia
            WHERE clave = @clave AND id_usuario = @idUsuario AND estado IS NULL;
            """);
        command.Parameters.AddWithValue("clave", clave);
        command.Parameters.AddWithValue("idUsuario", idUsuario);

        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}

public enum EstadoIdempotencia
{
    /// <summary>Primera ejecución: el trabajo se realizó ahora.</summary>
    Ejecutada,

    /// <summary>Repetición: se devuelve la respuesta guardada.</summary>
    Repetida,

    /// <summary>Misma clave con un cuerpo distinto.</summary>
    Conflicto,

    /// <summary>Otra ejecución con la misma clave está en curso.</summary>
    EnCurso
}

public sealed record ResultadoIdempotente(
    EstadoIdempotencia Estado,
    int? EstadoHttp,
    string? Respuesta);

/// <summary>
/// Implementa la decisión D005. Es un servicio explícito y no un filtro: una
/// operación que puede devolver una respuesta guardada en lugar de ejecutarse
/// debe verse al leer el código que la invoca.
/// </summary>
public sealed class IdempotenciaService
{
    /// <summary>
    /// Opciones con las que se serializa la respuesta guardada.
    ///
    /// Tienen que ser las mismas que usa ASP.NET para el resto de la API: la
    /// respuesta de una operación idempotente se devuelve escrita a mano, y con
    /// las opciones por omisión salía en PascalCase mientras todos los demás
    /// endpoints devuelven camelCase. El consumidor recibía dos formas distintas
    /// del mismo objeto segun hubiera mandado o no la clave.
    /// </summary>
    public static readonly JsonSerializerOptions OpcionesRespuesta = new(JsonSerializerDefaults.Web);

    private readonly IIdempotenciaRepository repository;

    public IdempotenciaService(IIdempotenciaRepository repository)
    {
        this.repository = repository;
    }

    /// <summary>
    /// Hash del cuerpo, con las opciones por omisión a propósito: cambiarlas
    /// cambiaría el hash de las claves ya guardadas y un reintento legítimo
    /// pasaría a responder 409 por un conflicto que no existe.
    /// </summary>
    public static string CalcularHash(object cuerpo)
    {
        var json = JsonSerializer.Serialize(cuerpo);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json))).ToLowerInvariant();
    }

    /// <summary>
    /// Ejecuta <paramref name="accion"/> a lo sumo una vez por clave y usuario.
    /// Si la acción falla, la reserva se libera para que un reintento legítimo
    /// pueda volver a intentarlo: una operación que nunca llegó a completarse no
    /// debe quedar bloqueada por su propia clave.
    /// </summary>
    public async Task<ResultadoIdempotente> EjecutarAsync(
        string clave,
        int idUsuario,
        string operacion,
        object cuerpo,
        Func<Task<(int Estado, string Respuesta)>> accion,
        CancellationToken cancellationToken = default)
    {
        var hash = CalcularHash(cuerpo);
        var reservada = await repository.ReservarAsync(clave, idUsuario, operacion, hash, cancellationToken);

        if (!reservada)
        {
            var existente = await repository.ObtenerAsync(clave, idUsuario, cancellationToken);
            if (existente is null)
            {
                // La reserva previa se liberó entre ambas consultas; reintentar
                // es correcto porque nada quedó registrado.
                return await EjecutarAsync(clave, idUsuario, operacion, cuerpo, accion, cancellationToken);
            }

            if (!string.Equals(existente.HashCuerpo, hash, StringComparison.Ordinal)
                || !string.Equals(existente.Operacion, operacion, StringComparison.Ordinal))
            {
                return new ResultadoIdempotente(EstadoIdempotencia.Conflicto, null, null);
            }

            return existente.Estado is null
                ? new ResultadoIdempotente(EstadoIdempotencia.EnCurso, null, null)
                : new ResultadoIdempotente(
                    EstadoIdempotencia.Repetida,
                    existente.Estado,
                    existente.Respuesta);
        }

        try
        {
            var (estado, respuesta) = await accion();
            await repository.CompletarAsync(clave, idUsuario, estado, respuesta, cancellationToken);
            return new ResultadoIdempotente(EstadoIdempotencia.Ejecutada, estado, respuesta);
        }
        catch
        {
            await repository.LiberarAsync(clave, idUsuario, CancellationToken.None);
            throw;
        }
    }
}
