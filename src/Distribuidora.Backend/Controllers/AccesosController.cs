using System.ComponentModel.DataAnnotations;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Distribuidora.Backend.Authorization;
using Distribuidora.Backend.Catalogo;
using Distribuidora.Backend.Clientes;
using Distribuidora.Backend.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Distribuidora.Backend.Controllers;

public sealed class AutorregistroRequest
{
    [Required]
    [StringLength(100, MinimumLength = 1)]
    public string NombreUsuario { get; init; } = string.Empty;

    [Required]
    [EmailAddress]
    [StringLength(255, MinimumLength = 1)]
    public string Email { get; init; } = string.Empty;

    [Required]
    public string Password { get; init; } = string.Empty;

    [Required]
    [StringLength(200, MinimumLength = 1)]
    public string ComercioDeclarado { get; init; } = string.Empty;

    [StringLength(100)]
    public string? IdentificacionDeclarada { get; init; }

    [StringLength(200)]
    public string? ContactoDeclarado { get; init; }

    public SolicitudAutorregistro ASolicitud()
    {
        return new SolicitudAutorregistro(
            NombreUsuario, Email, Password, ComercioDeclarado, IdentificacionDeclarada, ContactoDeclarado);
    }
}

public sealed class AprobacionRequest
{
    [Range(1, int.MaxValue)]
    public int IdCliente { get; init; }

    [StringLength(300)]
    public string? Motivo { get; init; }
}

public sealed class RevisionRequest
{
    [StringLength(300)]
    public string? Motivo { get; init; }
}

public sealed class EstadoVinculoRequest
{
    [Required]
    public EstadoVinculo Estado { get; init; }

    [StringLength(300)]
    public string? Motivo { get; init; }
}

public abstract class AccesosControllerBase : ControllerBase
{
    protected static int EstadoDe(string codigo)
    {
        return codigo switch
        {
            ErroresClientes.NoEncontrado => StatusCodes.Status404NotFound,
            ErroresClientes.CodigoDuplicado => StatusCodes.Status409Conflict,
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

    protected int? ObtenerUsuario()
    {
        var identificador = User.FindFirstValue(JwtRegisteredClaimNames.Sub);
        return int.TryParse(identificador, out var idUsuario) && idUsuario > 0 ? idUsuario : null;
    }
}

/// <summary>
/// Autorregistro y revisión de solicitudes de acceso al portal.
/// </summary>
[ApiController]
[Route("api/accesos")]
[Authorize(Policy = AuthorizationPolicies.ClientesAdministrar)]
public sealed class AccesosController : AccesosControllerBase
{
    private readonly AccesoService accesos;
    private readonly LoginAttemptLimiter limitador;

    public AccesosController(AccesoService accesos, LoginAttemptLimiter limitador)
    {
        this.accesos = accesos;
        this.limitador = limitador;
    }

    /// <summary>
    /// Autorregistro desde Web B2B. Es el único endpoint sin autenticar además
    /// del login, así que hereda su limitador en lugar de estrenar un mecanismo
    /// propio: una vía anónima sin límite para crear cuentas es una vía para
    /// llenar la tabla de usuarios.
    ///
    /// La respuesta es siempre la misma haya o no coincidencia en el padrón:
    /// este endpoint no busca nada, y quien revisa es el que vincula.
    /// </summary>
    [AllowAnonymous]
    [HttpPost("solicitudes")]
    public async Task<IActionResult> Registrar(
        AutorregistroRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        // El identificador que se le pasa al limitador es el nombre de usuario
        // pedido, igual que el login usa el identificador informado: así una
        // misma IP que prueba nombres distintos también queda contada.
        var origen = HttpContext.Connection.RemoteIpAddress?.ToString();
        if (!limitador.TryAcquire(origen, request.NombreUsuario))
        {
            return StatusCode(StatusCodes.Status429TooManyRequests, new ProblemDetails
            {
                Status = StatusCodes.Status429TooManyRequests,
                Title = "Demasiadas solicitudes desde este origen. Probá de nuevo más tarde.",
                Type = "demasiadas_solicitudes"
            });
        }

        return Responder(await accesos.RegistrarAsync(request.ASolicitud(), cancellationToken));
    }

    [HttpGet("solicitudes")]
    public async Task<ActionResult<IReadOnlyList<SolicitudAcceso>>> Solicitudes(
        [FromQuery] EstadoSolicitud? estado = null,
        CancellationToken cancellationToken = default)
    {
        return Ok(await accesos.ListarSolicitudesAsync(estado, cancellationToken));
    }

    [HttpPost("solicitudes/{idSolicitud:int}/aprobacion")]
    public async Task<IActionResult> Aprobar(
        int idSolicitud,
        AprobacionRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        return ObtenerUsuario() is not { } idUsuario
            ? Problema(ErroresClientes.DatosInvalidos, "La sesión no identifica al usuario.")
            : Responder(await accesos.AprobarAsync(
                idSolicitud, request.IdCliente, idUsuario, request.Motivo, cancellationToken));
    }

    [HttpPost("solicitudes/{idSolicitud:int}/rechazo")]
    public async Task<IActionResult> Rechazar(
        int idSolicitud,
        RevisionRequest request,
        CancellationToken cancellationToken)
    {
        return ObtenerUsuario() is not { } idUsuario
            ? Problema(ErroresClientes.DatosInvalidos, "La sesión no identifica al usuario.")
            : Responder(await accesos.RechazarAsync(
                idSolicitud, idUsuario, request.Motivo, cancellationToken));
    }

    [HttpGet("vinculos")]
    public async Task<ActionResult<IReadOnlyList<VinculoCliente>>> Vinculos(
        [FromQuery] int? idCliente = null,
        CancellationToken cancellationToken = default)
    {
        return Ok(await accesos.ListarVinculosAsync(idCliente, cancellationToken));
    }

    [HttpPost("vinculos/{idClienteUsuario:int}/estado")]
    public async Task<IActionResult> CambiarEstado(
        int idClienteUsuario,
        EstadoVinculoRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        return ObtenerUsuario() is not { } idUsuario
            ? Problema(ErroresClientes.DatosInvalidos, "La sesión no identifica al usuario.")
            : Responder(await accesos.CambiarEstadoVinculoAsync(
                idClienteUsuario, request.Estado, idUsuario, request.Motivo, cancellationToken));
    }
}

/// <summary>
/// Contexto de las cuentas de portal.
///
/// **El cliente nunca viaja como parámetro**: sale del vínculo aprobado de la
/// sesión. Reutilizar los endpoints de administración con una comprobación de
/// autorización dejaría el identificador en manos de quien llama, y basta con
/// que una ruta se olvide de comprobar para que un comercio vea a otro.
/// </summary>
[ApiController]
[Route("api/portal")]
[Authorize]
public sealed class PortalController : AccesosControllerBase
{
    private readonly AccesoService accesos;

    public PortalController(AccesoService accesos)
    {
        this.accesos = accesos;
    }

    /// <summary>Para qué comercio opera la cuenta y en qué sucursales.</summary>
    [Authorize(Policy = AuthorizationPolicies.PortalCliente)]
    [HttpGet("contexto")]
    public async Task<ActionResult<ContextoPortal>> Contexto(CancellationToken cancellationToken)
    {
        if (ObtenerUsuario() is not { } idUsuario
            || User.FindFirstValue("name") is not { } nombreUsuario)
        {
            return Problema(ErroresClientes.DatosInvalidos, "La sesión no identifica al usuario.");
        }

        return Responder(await accesos.ResolverContextoAsync(
            idUsuario, nombreUsuario, cancellationToken));
    }

    /// <summary>
    /// Cartera del preventista: sus comercios y, en cada uno, las sucursales
    /// donde puede operar. Un cliente con la lista de sucursales vacía está en la
    /// cartera pero no se puede atender.
    /// </summary>
    [Authorize(Policy = AuthorizationPolicies.PortalPreventista)]
    [HttpGet("cartera")]
    public async Task<ActionResult<IReadOnlyList<ClienteDeCartera>>> Cartera(
        CancellationToken cancellationToken)
    {
        return ObtenerUsuario() is not { } idUsuario
            ? Problema(ErroresClientes.DatosInvalidos, "La sesión no identifica al usuario.")
            : Ok(await accesos.ResolverCarteraAsync(
                idUsuario, TipoAsignacion.Preventista, cancellationToken));
    }

    /// <summary>Cartera del vendedor de calle, que opera desde la PWA.</summary>
    [Authorize(Policy = AuthorizationPolicies.OperacionComercial)]
    [HttpGet("cartera-vendedor")]
    public async Task<ActionResult<IReadOnlyList<ClienteDeCartera>>> CarteraVendedor(
        CancellationToken cancellationToken)
    {
        return ObtenerUsuario() is not { } idUsuario
            ? Problema(ErroresClientes.DatosInvalidos, "La sesión no identifica al usuario.")
            : Ok(await accesos.ResolverCarteraAsync(
                idUsuario, TipoAsignacion.Vendedor, cancellationToken));
    }
}
