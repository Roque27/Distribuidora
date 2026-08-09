using Distribuidora.Backend.Catalogo;

namespace Distribuidora.Backend.Identity.Administracion;

public enum AltaUsuario
{
    Confirmada,
    NoEncontrado,
    EmailDuplicado,
    NombreUsuarioDuplicado,
    RolInvalido,

    /// <summary>
    /// La operación habría dejado la instalación sin ningún administrador
    /// activo. La comprobación viaja dentro del <c>UPDATE</c>: hacerla antes
    /// dejaría pasar dos inactivaciones simultáneas de los dos últimos.
    /// </summary>
    UltimoAdministrador
}

public interface IUsuarioAdministracionRepository
{
    Task<Pagina<UsuarioInterno>> BuscarAsync(
        FiltroUsuarios filtro,
        CancellationToken cancellationToken = default);

    Task<UsuarioInterno?> ObtenerAsync(int idUsuario, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Rol>> ListarRolesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Crea la cuenta sin credencial. <c>password_hash</c> queda en <c>NULL</c>:
    /// la cuenta existe y todavía no puede iniciar sesión.
    /// </summary>
    Task<(AltaUsuario Estado, int? IdUsuario)> CrearAsync(
        SolicitudUsuario solicitud,
        int idUsuarioEjecutor,
        CancellationToken cancellationToken = default);

    Task<AltaUsuario> ActualizarAsync(
        int idUsuario,
        string email,
        string? nombre,
        string? apellido,
        string emailAnterior,
        int idUsuarioEjecutor,
        CancellationToken cancellationToken = default);

    Task<AltaUsuario> CambiarRolAsync(
        int idUsuario,
        string codigoRol,
        string codigoRolAnterior,
        int idUsuarioEjecutor,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Inactiva la cuenta solo si queda otro administrador activo. La condición
    /// va en la misma sentencia, no en una consulta previa.
    /// </summary>
    Task<AltaUsuario> InactivarAsync(
        int idUsuario,
        int idUsuarioEjecutor,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Reactiva la cuenta y le borra el hash: la historia exige un password
    /// nuevo antes de volver a operar. Conservar el anterior obligaría a razonar
    /// cuánto tiempo estuvo inactiva y quién pudo enterarse mientras tanto.
    /// </summary>
    Task<AltaUsuario> ReactivarAsync(
        int idUsuario,
        int idUsuarioEjecutor,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Escribe la credencial temporal y su vencimiento, y deja el evento de
    /// auditoría, en una sola transacción. El password en claro no llega hasta
    /// acá: lo que se persiste es su hash.
    /// </summary>
    Task<AltaUsuario> GuardarCredencialTemporalAsync(
        int idUsuario,
        string hash,
        DateTimeOffset expira,
        string tipoEvento,
        int idUsuarioEjecutor,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Escribe el password definitivo del propio usuario y limpia la marca de
    /// temporal.
    /// </summary>
    Task<AltaUsuario> GuardarCredencialPropiaAsync(
        int idUsuario,
        string hash,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<EventoUsuario>> ListarEventosAsync(
        int idUsuario,
        CancellationToken cancellationToken = default);
}
