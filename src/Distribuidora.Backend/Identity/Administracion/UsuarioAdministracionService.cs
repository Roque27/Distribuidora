using Distribuidora.Backend.Catalogo;
using Distribuidora.Backend.Configuration;
using Distribuidora.Backend.Identity.Sessions;
using Microsoft.Extensions.Options;

namespace Distribuidora.Backend.Identity.Administracion;

/// <summary>
/// Quién ejecuta la operación. Va explícito y no se deduce del contexto HTTP:
/// las reglas de privilegio dependen de quién llama, y un servicio que las
/// aplica sin recibirlas es un servicio que no se puede probar.
/// </summary>
public sealed record Ejecutor(int IdUsuario, string CodigoRol)
{
    public bool EsAdministrador => string.Equals(CodigoRol, RoleCodes.Administrador, StringComparison.Ordinal);
}

public sealed class UsuarioAdministracionService
{
    private readonly IUsuarioAdministracionRepository usuarios;
    private readonly PasswordHashVerifier hasher;
    private readonly SessionService sesiones;
    private readonly IUserAuthenticationRepository autenticacion;
    private readonly ISystemClock clock;
    private readonly Configuration.SessionOptions options;

    public UsuarioAdministracionService(
        IUsuarioAdministracionRepository usuarios,
        PasswordHashVerifier hasher,
        SessionService sesiones,
        IUserAuthenticationRepository autenticacion,
        ISystemClock clock,
        IOptions<Configuration.SessionOptions> options)
    {
        this.usuarios = usuarios;
        this.hasher = hasher;
        this.sesiones = sesiones;
        this.autenticacion = autenticacion;
        this.clock = clock;
        this.options = options.Value;
    }

    public Task<Pagina<UsuarioInterno>> BuscarAsync(
        FiltroUsuarios filtro,
        CancellationToken cancellationToken = default)
    {
        return usuarios.BuscarAsync(filtro, cancellationToken);
    }

    public Task<UsuarioInterno?> ObtenerAsync(int idUsuario, CancellationToken cancellationToken = default)
    {
        return usuarios.ObtenerAsync(idUsuario, cancellationToken);
    }

    public Task<IReadOnlyList<Rol>> ListarRolesAsync(CancellationToken cancellationToken = default)
    {
        return usuarios.ListarRolesAsync(cancellationToken);
    }

    public Task<IReadOnlyList<EventoUsuario>> ListarEventosAsync(
        int idUsuario,
        CancellationToken cancellationToken = default)
    {
        return usuarios.ListarEventosAsync(idUsuario, cancellationToken);
    }

    public async Task<Resultado<UsuarioInterno>> CrearAsync(
        SolicitudUsuario solicitud,
        Ejecutor ejecutor,
        CancellationToken cancellationToken = default)
    {
        if (Validar(solicitud) is { EsExito: false } invalida)
        {
            return Resultado<UsuarioInterno>.Error(invalida.Codigo!, invalida.Mensaje!);
        }

        if (PuedeTocarElRol(solicitud.CodigoRol, ejecutor) is { EsExito: false } sinPrivilegio)
        {
            return Resultado<UsuarioInterno>.Error(sinPrivilegio.Codigo!, sinPrivilegio.Mensaje!);
        }

        var (estado, idUsuario) = await usuarios.CrearAsync(
            Normalizar(solicitud), ejecutor.IdUsuario, cancellationToken);

        return estado == AltaUsuario.Confirmada
            ? Resultado<UsuarioInterno>.Exito((await usuarios.ObtenerAsync(idUsuario!.Value, cancellationToken))!)
            : Resultado<UsuarioInterno>.Error(Codigo(estado), Mensaje(estado));
    }

    public async Task<Resultado<UsuarioInterno>> ActualizarAsync(
        int idUsuario,
        SolicitudUsuario solicitud,
        Ejecutor ejecutor,
        CancellationToken cancellationToken = default)
    {
        var actual = await usuarios.ObtenerAsync(idUsuario, cancellationToken);
        if (actual is null)
        {
            return Resultado<UsuarioInterno>.Error(ErroresUsuarios.NoEncontrado, "El usuario no existe.");
        }

        if (Protegido(actual, ejecutor) is { EsExito: false } sinPrivilegio)
        {
            return Resultado<UsuarioInterno>.Error(sinPrivilegio.Codigo!, sinPrivilegio.Mensaje!);
        }

        if (string.IsNullOrWhiteSpace(solicitud.Email))
        {
            return Resultado<UsuarioInterno>.Error(ErroresUsuarios.DatosInvalidos, "El email es obligatorio.");
        }

        var estado = await usuarios.ActualizarAsync(
            idUsuario,
            solicitud.Email.Trim(),
            Opcional(solicitud.Nombre),
            Opcional(solicitud.Apellido),
            actual.Email,
            ejecutor.IdUsuario,
            cancellationToken);

        return estado == AltaUsuario.Confirmada
            ? Resultado<UsuarioInterno>.Exito((await usuarios.ObtenerAsync(idUsuario, cancellationToken))!)
            : Resultado<UsuarioInterno>.Error(Codigo(estado), Mensaje(estado));
    }

    /// <summary>
    /// El cambio de rol se refleja en la próxima renovación de sesión, así que
    /// las sesiones del usuario se revocan: dejarlas vivas le daría hasta quince
    /// minutos con el rol anterior.
    /// </summary>
    public async Task<Resultado> CambiarRolAsync(
        int idUsuario,
        string codigoRol,
        Ejecutor ejecutor,
        CancellationToken cancellationToken = default)
    {
        var actual = await usuarios.ObtenerAsync(idUsuario, cancellationToken);
        if (actual is null)
        {
            return Resultado.Error(ErroresUsuarios.NoEncontrado, "El usuario no existe.");
        }

        if (idUsuario == ejecutor.IdUsuario)
        {
            return Resultado.Error(
                ErroresUsuarios.OperacionSobreSiMismo,
                "No podés cambiar tu propio rol.");
        }

        if (Protegido(actual, ejecutor) is { EsExito: false } sinPrivilegio)
        {
            return Resultado.Error(sinPrivilegio.Codigo!, sinPrivilegio.Mensaje!);
        }

        if (PuedeTocarElRol(codigoRol, ejecutor) is { EsExito: false } sinPrivilegioDestino)
        {
            return Resultado.Error(sinPrivilegioDestino.Codigo!, sinPrivilegioDestino.Mensaje!);
        }

        var estado = await usuarios.CambiarRolAsync(
            idUsuario, codigoRol, actual.CodigoRol, ejecutor.IdUsuario, cancellationToken);
        if (estado != AltaUsuario.Confirmada)
        {
            return Resultado.Error(Codigo(estado), Mensaje(estado));
        }

        await sesiones.RevokeAllForUserAsync(idUsuario, "cambio_rol", cancellationToken);
        return Resultado.Exito();
    }

    public async Task<Resultado> InactivarAsync(
        int idUsuario,
        Ejecutor ejecutor,
        CancellationToken cancellationToken = default)
    {
        var actual = await usuarios.ObtenerAsync(idUsuario, cancellationToken);
        if (actual is null)
        {
            return Resultado.Error(ErroresUsuarios.NoEncontrado, "El usuario no existe.");
        }

        if (idUsuario == ejecutor.IdUsuario)
        {
            return Resultado.Error(
                ErroresUsuarios.OperacionSobreSiMismo,
                "No podés inactivar tu propia cuenta.");
        }

        if (Protegido(actual, ejecutor) is { EsExito: false } sinPrivilegio)
        {
            return Resultado.Error(sinPrivilegio.Codigo!, sinPrivilegio.Mensaje!);
        }

        var estado = await usuarios.InactivarAsync(idUsuario, ejecutor.IdUsuario, cancellationToken);
        if (estado != AltaUsuario.Confirmada)
        {
            return Resultado.Error(Codigo(estado), Mensaje(estado));
        }

        await sesiones.RevokeAllForUserAsync(idUsuario, "inactivacion", cancellationToken);
        return Resultado.Exito();
    }

    public async Task<Resultado> ReactivarAsync(
        int idUsuario,
        Ejecutor ejecutor,
        CancellationToken cancellationToken = default)
    {
        var actual = await usuarios.ObtenerAsync(idUsuario, cancellationToken);
        if (actual is null)
        {
            return Resultado.Error(ErroresUsuarios.NoEncontrado, "El usuario no existe.");
        }

        if (Protegido(actual, ejecutor) is { EsExito: false } sinPrivilegio)
        {
            return Resultado.Error(sinPrivilegio.Codigo!, sinPrivilegio.Mensaje!);
        }

        var estado = await usuarios.ReactivarAsync(idUsuario, ejecutor.IdUsuario, cancellationToken);

        return estado == AltaUsuario.Confirmada
            ? Resultado.Exito()
            : Resultado.Error(Codigo(estado), Mensaje(estado));
    }

    /// <summary>
    /// Genera la credencial temporal, la persiste hasheada y devuelve el
    /// password en claro. **Es la única vez que existe fuera del navegador de
    /// quien lo generó**: no se guarda, no se registra y no se puede volver a
    /// consultar.
    /// </summary>
    public async Task<Resultado<CredencialGenerada>> GenerarCredencialAsync(
        int idUsuario,
        Ejecutor ejecutor,
        CancellationToken cancellationToken = default)
    {
        var actual = await usuarios.ObtenerAsync(idUsuario, cancellationToken);
        if (actual is null)
        {
            return Resultado<CredencialGenerada>.Error(ErroresUsuarios.NoEncontrado, "El usuario no existe.");
        }

        if (!actual.Activo)
        {
            return Resultado<CredencialGenerada>.Error(
                ErroresUsuarios.UsuarioInactivo,
                "El usuario está inactivo: primero hay que reactivarlo.");
        }

        if (Protegido(actual, ejecutor) is { EsExito: false } sinPrivilegio)
        {
            return Resultado<CredencialGenerada>.Error(sinPrivilegio.Codigo!, sinPrivilegio.Mensaje!);
        }

        var temporal = PoliticaPassword.GenerarTemporal();
        var expira = clock.UtcNow.AddDays(options.TemporaryPasswordDays);

        // Es reseteo si ya tenía credencial, y credencial inicial si no. La
        // distinción vive en la auditoría: quien la lee necesita saber si le
        // sacaron el acceso a alguien que lo tenía.
        var tipo = actual.TieneCredencial
            ? TiposEventoUsuario.Reseteo
            : TiposEventoUsuario.CredencialInicial;

        var estado = await usuarios.GuardarCredencialTemporalAsync(
            idUsuario, hasher.Hash(temporal), expira, tipo, ejecutor.IdUsuario, cancellationToken);
        if (estado != AltaUsuario.Confirmada)
        {
            return Resultado<CredencialGenerada>.Error(Codigo(estado), Mensaje(estado));
        }

        // Una credencial nueva invalida las sesiones que abrió la anterior.
        await sesiones.RevokeAllForUserAsync(idUsuario, tipo.ToLowerInvariant(), cancellationToken);

        return Resultado<CredencialGenerada>.Exito(
            new CredencialGenerada(idUsuario, actual.NombreUsuario, temporal, expira));
    }

    /// <summary>
    /// Cambio de password propio. Exige el actual, aplica la política y echa a
    /// los demás dispositivos conservando la sesión que originó el cambio.
    /// </summary>
    public async Task<Resultado> CambiarPasswordPropioAsync(
        int idUsuario,
        string nombreUsuario,
        SolicitudCambioPropio solicitud,
        string? refreshTokenActual,
        CancellationToken cancellationToken = default)
    {
        if (PoliticaPassword.Describir(solicitud.PasswordNuevo) is { } motivo)
        {
            return Resultado.Error(ErroresUsuarios.PasswordDebil, motivo);
        }

        // Se verifica contra la credencial vigente, incluida una temporal: el
        // primer cambio obligatorio usa este mismo camino.
        var cuenta = await autenticacion.FindByIdentifierAsync(nombreUsuario, cancellationToken);
        if (cuenta is null || cuenta.IdUsuario != idUsuario)
        {
            return Resultado.Error(ErroresUsuarios.NoEncontrado, "El usuario no existe.");
        }

        if (!hasher.Verify(solicitud.PasswordActual, cuenta.PasswordHash))
        {
            return Resultado.Error(ErroresUsuarios.PasswordIncorrecto, "El password actual no es correcto.");
        }

        if (string.Equals(solicitud.PasswordActual, solicitud.PasswordNuevo, StringComparison.Ordinal))
        {
            return Resultado.Error(
                ErroresUsuarios.PasswordDebil,
                "El password nuevo tiene que ser distinto del actual.");
        }

        var estado = await usuarios.GuardarCredencialPropiaAsync(
            idUsuario, hasher.Hash(solicitud.PasswordNuevo), cancellationToken);
        if (estado != AltaUsuario.Confirmada)
        {
            return Resultado.Error(Codigo(estado), Mensaje(estado));
        }

        await sesiones.RevokeAllForUserExceptCurrentAsync(
            idUsuario, refreshTokenActual, "cambio_password", cancellationToken);

        return Resultado.Exito();
    }

    /// <summary>
    /// Una cuenta con rol `ADMINISTRADOR` solo la toca otro `ADMINISTRADOR`.
    ///
    /// La historia protege que `ADMINISTRACION` no asigne ese rol, pero sin esta
    /// regla la protección queda de adorno: quien puede resetearle el password a
    /// un administrador lee la credencial temporal que el sistema le muestra y
    /// entra como él. Vale igual para inactivar y reactivar, que son las otras
    /// dos formas de disponer de esa cuenta.
    /// </summary>
    private static Resultado Protegido(UsuarioInterno objetivo, Ejecutor ejecutor)
    {
        var objetivoEsAdministrador = string.Equals(
            objetivo.CodigoRol, RoleCodes.Administrador, StringComparison.Ordinal);

        return objetivoEsAdministrador && !ejecutor.EsAdministrador
            ? Resultado.Error(
                ErroresUsuarios.PrivilegioInsuficiente,
                "Solo un administrador puede operar sobre la cuenta de otro administrador.")
            : Resultado.Exito();
    }

    private static Resultado PuedeTocarElRol(string codigoRol, Ejecutor ejecutor)
    {
        var esAdministrador = string.Equals(codigoRol, RoleCodes.Administrador, StringComparison.Ordinal);

        return esAdministrador && !ejecutor.EsAdministrador
            ? Resultado.Error(
                ErroresUsuarios.PrivilegioInsuficiente,
                "Solo un administrador puede asignar el rol de administrador.")
            : Resultado.Exito();
    }

    private static Resultado Validar(SolicitudUsuario solicitud)
    {
        if (string.IsNullOrWhiteSpace(solicitud.NombreUsuario))
        {
            return Resultado.Error(ErroresUsuarios.DatosInvalidos, "El nombre de usuario es obligatorio.");
        }

        if (string.IsNullOrWhiteSpace(solicitud.Email))
        {
            return Resultado.Error(ErroresUsuarios.DatosInvalidos, "El email es obligatorio.");
        }

        if (string.IsNullOrWhiteSpace(solicitud.CodigoRol))
        {
            return Resultado.Error(ErroresUsuarios.DatosInvalidos, "El rol es obligatorio.");
        }

        return Resultado.Exito();
    }

    private static SolicitudUsuario Normalizar(SolicitudUsuario solicitud)
    {
        return solicitud with
        {
            NombreUsuario = solicitud.NombreUsuario.Trim(),
            Email = solicitud.Email.Trim(),
            Nombre = Opcional(solicitud.Nombre),
            Apellido = Opcional(solicitud.Apellido),
            CodigoRol = solicitud.CodigoRol.Trim().ToUpperInvariant()
        };
    }

    private static string? Opcional(string? valor)
    {
        return string.IsNullOrWhiteSpace(valor) ? null : valor.Trim();
    }

    private static string Codigo(AltaUsuario estado)
    {
        return estado switch
        {
            AltaUsuario.NoEncontrado => ErroresUsuarios.NoEncontrado,
            AltaUsuario.EmailDuplicado => ErroresUsuarios.EmailDuplicado,
            AltaUsuario.NombreUsuarioDuplicado => ErroresUsuarios.NombreUsuarioDuplicado,
            AltaUsuario.RolInvalido => ErroresUsuarios.RolInvalido,
            _ => ErroresUsuarios.UltimoAdministrador
        };
    }

    private static string Mensaje(AltaUsuario estado)
    {
        return estado switch
        {
            AltaUsuario.NoEncontrado => "El usuario no existe o su estado no admite la operación.",
            AltaUsuario.EmailDuplicado => "Ya hay un usuario con ese email.",
            AltaUsuario.NombreUsuarioDuplicado => "Ya hay un usuario con ese nombre de usuario.",
            AltaUsuario.RolInvalido => "El rol no existe o está inactivo.",
            _ => "Es el último administrador activo: la instalación quedaría sin ninguno."
        };
    }
}
