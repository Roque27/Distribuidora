using System.ComponentModel.DataAnnotations;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Distribuidora.Backend.Authorization;
using Distribuidora.Backend.Catalogo;
using Distribuidora.Backend.Identity;
using Distribuidora.Backend.Identity.Administracion;
using Distribuidora.Backend.Identity.Sessions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Distribuidora.Backend.Controllers;

public sealed class UsuarioRequest
{
    [Required]
    [StringLength(100, MinimumLength = 1)]
    public string NombreUsuario { get; init; } = string.Empty;

    [Required]
    [EmailAddress]
    [StringLength(255, MinimumLength = 1)]
    public string Email { get; init; } = string.Empty;

    [StringLength(100)]
    public string? Nombre { get; init; }

    [StringLength(100)]
    public string? Apellido { get; init; }

    [Required]
    [StringLength(50, MinimumLength = 1)]
    public string CodigoRol { get; init; } = string.Empty;

    public SolicitudUsuario ASolicitud()
    {
        return new SolicitudUsuario(NombreUsuario, Email, Nombre, Apellido, CodigoRol);
    }
}

public sealed class CambioRolRequest
{
    [Required]
    [StringLength(50, MinimumLength = 1)]
    public string CodigoRol { get; init; } = string.Empty;
}

public sealed class CambioPasswordRequest
{
    [Required]
    public string PasswordActual { get; init; } = string.Empty;

    [Required]
    public string PasswordNuevo { get; init; } = string.Empty;
}

public abstract class UsuariosControllerBase : ControllerBase
{
    protected static int EstadoDe(string codigo)
    {
        return codigo switch
        {
            ErroresUsuarios.NoEncontrado => StatusCodes.Status404NotFound,
            ErroresUsuarios.PrivilegioInsuficiente => StatusCodes.Status403Forbidden,
            ErroresUsuarios.EmailDuplicado => StatusCodes.Status409Conflict,
            ErroresUsuarios.NombreUsuarioDuplicado => StatusCodes.Status409Conflict,
            ErroresUsuarios.UltimoAdministrador => StatusCodes.Status409Conflict,
            ErroresUsuarios.OperacionSobreSiMismo => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status422UnprocessableEntity
        };
    }

    protected ObjectResult Problema(string codigo, string mensaje)
    {
        var estado = EstadoDe(codigo);
        return new ObjectResult(new ProblemDetails
        {
            Status = estado,
            Title = mensaje,
            Type = codigo
        })
        {
            StatusCode = estado
        };
    }

    protected ActionResult<T> Responder<T>(Resultado<T> resultado)
    {
        return resultado.EsExito ? Ok(resultado.Valor) : Problema(resultado.Codigo!, resultado.Mensaje!);
    }

    protected IActionResult Responder(Resultado resultado)
    {
        return resultado.EsExito ? NoContent() : Problema(resultado.Codigo!, resultado.Mensaje!);
    }

    protected Ejecutor? ObtenerEjecutor()
    {
        var identificador = User.FindFirstValue(JwtRegisteredClaimNames.Sub);
        var rol = User.FindFirstValue("role");

        return int.TryParse(identificador, out var idUsuario) && idUsuario > 0 && rol is not null
            ? new Ejecutor(idUsuario, rol)
            : null;
    }
}

[ApiController]
[Route("api/usuarios")]
[Authorize(Policy = AuthorizationPolicies.UsuariosAdministrar)]
public sealed class UsuariosController : UsuariosControllerBase
{
    private readonly UsuarioAdministracionService usuarios;

    public UsuariosController(UsuarioAdministracionService usuarios)
    {
        this.usuarios = usuarios;
    }

    [HttpGet]
    public async Task<ActionResult<Pagina<UsuarioInterno>>> Buscar(
        [FromQuery] string? texto = null,
        [FromQuery] string? codigoRol = null,
        [FromQuery] bool? activo = null,
        [FromQuery] int numero = 1,
        [FromQuery] int tamano = 25,
        CancellationToken cancellationToken = default)
    {
        return Ok(await usuarios.BuscarAsync(
            new FiltroUsuarios(texto, codigoRol, activo, numero, tamano), cancellationToken));
    }

    [HttpGet("roles")]
    public async Task<ActionResult<IReadOnlyList<Rol>>> Roles(CancellationToken cancellationToken)
    {
        return Ok(await usuarios.ListarRolesAsync(cancellationToken));
    }

    [HttpGet("{idUsuario:int}")]
    public async Task<ActionResult<UsuarioInterno>> Obtener(int idUsuario, CancellationToken cancellationToken)
    {
        var usuario = await usuarios.ObtenerAsync(idUsuario, cancellationToken);
        return usuario is null
            ? Problema(ErroresUsuarios.NoEncontrado, "El usuario no existe.")
            : Ok(usuario);
    }

    [HttpGet("{idUsuario:int}/eventos")]
    public async Task<ActionResult<IReadOnlyList<EventoUsuario>>> Eventos(
        int idUsuario,
        CancellationToken cancellationToken)
    {
        return Ok(await usuarios.ListarEventosAsync(idUsuario, cancellationToken));
    }

    [HttpPost]
    public async Task<ActionResult<UsuarioInterno>> Crear(
        UsuarioRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        return ObtenerEjecutor() is not { } ejecutor
            ? Problema(ErroresUsuarios.DatosInvalidos, "La sesión no identifica al usuario.")
            : Responder(await usuarios.CrearAsync(request.ASolicitud(), ejecutor, cancellationToken));
    }

    [HttpPut("{idUsuario:int}")]
    public async Task<ActionResult<UsuarioInterno>> Actualizar(
        int idUsuario,
        UsuarioRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        return ObtenerEjecutor() is not { } ejecutor
            ? Problema(ErroresUsuarios.DatosInvalidos, "La sesión no identifica al usuario.")
            : Responder(await usuarios.ActualizarAsync(
                idUsuario, request.ASolicitud(), ejecutor, cancellationToken));
    }

    [HttpPost("{idUsuario:int}/rol")]
    public async Task<IActionResult> CambiarRol(
        int idUsuario,
        CambioRolRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        return ObtenerEjecutor() is not { } ejecutor
            ? Problema(ErroresUsuarios.DatosInvalidos, "La sesión no identifica al usuario.")
            : Responder(await usuarios.CambiarRolAsync(
                idUsuario, request.CodigoRol, ejecutor, cancellationToken));
    }

    [HttpPost("{idUsuario:int}/activacion")]
    public async Task<IActionResult> Reactivar(int idUsuario, CancellationToken cancellationToken)
    {
        return ObtenerEjecutor() is not { } ejecutor
            ? Problema(ErroresUsuarios.DatosInvalidos, "La sesión no identifica al usuario.")
            : Responder(await usuarios.ReactivarAsync(idUsuario, ejecutor, cancellationToken));
    }

    [HttpDelete("{idUsuario:int}/activacion")]
    public async Task<IActionResult> Inactivar(int idUsuario, CancellationToken cancellationToken)
    {
        return ObtenerEjecutor() is not { } ejecutor
            ? Problema(ErroresUsuarios.DatosInvalidos, "La sesión no identifica al usuario.")
            : Responder(await usuarios.InactivarAsync(idUsuario, ejecutor, cancellationToken));
    }

    /// <summary>
    /// Genera la credencial inicial o resetea la existente. **La respuesta lleva
    /// el password en claro y es la única vez que existe**: no se persiste, no
    /// se registra y no se puede volver a consultar. Si alguien agrega registro
    /// de cuerpos de respuesta para depurar, se filtra por acá.
    /// </summary>
    [HttpPost("{idUsuario:int}/credencial")]
    public async Task<ActionResult<CredencialGenerada>> GenerarCredencial(
        int idUsuario,
        CancellationToken cancellationToken)
    {
        return ObtenerEjecutor() is not { } ejecutor
            ? Problema(ErroresUsuarios.DatosInvalidos, "La sesión no identifica al usuario.")
            : Responder(await usuarios.GenerarCredencialAsync(idUsuario, ejecutor, cancellationToken));
    }
}

/// <summary>
/// Cambio de password propio. Va en su propio controlador y no en el del padrón
/// porque no exige administrar usuarios: lo usa cualquier persona autenticada, y
/// es además el único camino que le queda a quien tiene una credencial temporal
/// sin cambiar.
/// </summary>
[ApiController]
[Route("api/auth/password")]
[Authorize]
[PermiteCredencialPendiente]
public sealed class PasswordController : UsuariosControllerBase
{
    private readonly UsuarioAdministracionService usuarios;
    private readonly SessionCookieService cookies;

    public PasswordController(UsuarioAdministracionService usuarios, SessionCookieService cookies)
    {
        this.usuarios = usuarios;
        this.cookies = cookies;
    }

    [HttpPost]
    public async Task<IActionResult> Cambiar(
        CambioPasswordRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        if (ObtenerEjecutor() is not { } ejecutor
            || User.FindFirstValue("name") is not { } nombreUsuario)
        {
            return Problema(ErroresUsuarios.DatosInvalidos, "La sesión no identifica al usuario.");
        }

        return Responder(await usuarios.CambiarPasswordPropioAsync(
            ejecutor.IdUsuario,
            nombreUsuario,
            new SolicitudCambioPropio(request.PasswordActual, request.PasswordNuevo),
            cookies.Read(Request),
            cancellationToken));
    }
}
