using System.ComponentModel.DataAnnotations;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Distribuidora.Backend.Authorization;
using Distribuidora.Backend.Catalogo;
using Distribuidora.Backend.Clientes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Distribuidora.Backend.Controllers;

public sealed class ClienteRequest
{
    [Required]
    [StringLength(50, MinimumLength = 1)]
    public string Codigo { get; init; } = string.Empty;

    [Required]
    [StringLength(200, MinimumLength = 1)]
    public string RazonSocial { get; init; } = string.Empty;

    [StringLength(200)]
    public string? NombreComercial { get; init; }

    [StringLength(20)]
    public string? TipoIdentificacion { get; init; }

    [StringLength(50)]
    public string? NumeroIdentificacion { get; init; }

    [Range(1, int.MaxValue)]
    public int IdLista { get; init; }

    /// <summary>Solo se usa en el alta: después la principal se cambia aparte.</summary>
    public int IdSucursalPrincipal { get; init; }

    public SolicitudCliente ASolicitud()
    {
        return new SolicitudCliente(
            Codigo,
            RazonSocial,
            NombreComercial,
            TipoIdentificacion,
            NumeroIdentificacion,
            IdLista,
            IdSucursalPrincipal);
    }
}

public sealed class ContactoRequest
{
    [Required]
    [StringLength(150, MinimumLength = 1)]
    public string Nombre { get; init; } = string.Empty;

    [StringLength(100)]
    public string? Funcion { get; init; }

    [StringLength(50)]
    public string? Telefono { get; init; }

    [StringLength(255)]
    [EmailAddress]
    public string? Email { get; init; }

    public bool EsPredeterminado { get; init; }

    public SolicitudContacto ASolicitud()
    {
        return new SolicitudContacto(Nombre, Funcion, Telefono, Email, EsPredeterminado);
    }
}

public sealed class DomicilioRequest
{
    [Required]
    [StringLength(200, MinimumLength = 1)]
    public string Calle { get; init; } = string.Empty;

    [StringLength(20)]
    public string? Numero { get; init; }

    [StringLength(20)]
    public string? Piso { get; init; }

    [StringLength(20)]
    public string? Departamento { get; init; }

    [Required]
    [StringLength(150, MinimumLength = 1)]
    public string Localidad { get; init; } = string.Empty;

    [StringLength(150)]
    public string? Provincia { get; init; }

    [StringLength(20)]
    public string? CodigoPostal { get; init; }

    [StringLength(300)]
    public string? Referencia { get; init; }

    public bool EsComercial { get; init; }

    public bool EsFacturacion { get; init; }

    public bool EsEntrega { get; init; }

    public bool EsEntregaPredeterminado { get; init; }

    public SolicitudDomicilio ASolicitud()
    {
        return new SolicitudDomicilio(
            Calle, Numero, Piso, Departamento, Localidad, Provincia, CodigoPostal, Referencia,
            EsComercial, EsFacturacion, EsEntrega, EsEntregaPredeterminado);
    }
}

public sealed class SucursalClienteRequest
{
    [Range(1, int.MaxValue)]
    public int IdSucursal { get; init; }

    public bool EsPrincipal { get; init; }
}

public sealed class AsignacionRequest
{
    [Range(1, int.MaxValue)]
    public int IdUsuario { get; init; }

    [Required]
    public DateTimeOffset Desde { get; init; }

    public DateTimeOffset? Hasta { get; init; }

    public SolicitudAsignacion ASolicitud()
    {
        return new SolicitudAsignacion(IdUsuario, Desde, Hasta);
    }
}

public sealed class CierreAsignacionRequest
{
    [Required]
    public DateTimeOffset Hasta { get; init; }
}

[ApiController]
[Route("api/clientes")]
[Authorize(Policy = AuthorizationPolicies.ClientesAdministrar)]
public sealed class ClientesController : ControllerBase
{
    private readonly ClienteService clientes;
    private readonly AsignacionComercialService comercial;

    public ClientesController(ClienteService clientes, AsignacionComercialService comercial)
    {
        this.clientes = clientes;
        this.comercial = comercial;
    }

    [HttpGet]
    public async Task<ActionResult<Pagina<ClienteDeGrilla>>> Buscar(
        [FromQuery] string? texto = null,
        [FromQuery] int? idVendedor = null,
        [FromQuery] int? idSucursal = null,
        [FromQuery] bool? activo = null,
        [FromQuery] int numero = 1,
        [FromQuery] int tamano = 25,
        CancellationToken cancellationToken = default)
    {
        return Ok(await clientes.BuscarAsync(
            new FiltroClientes(texto, idVendedor, idSucursal, activo, numero, tamano),
            cancellationToken));
    }

    [HttpGet("{idCliente:int}")]
    public async Task<ActionResult<Cliente>> Obtener(int idCliente, CancellationToken cancellationToken)
    {
        var cliente = await clientes.ObtenerAsync(idCliente, cancellationToken);
        return cliente is null
            ? Problema(ErroresClientes.NoEncontrado, "El cliente no existe.")
            : Ok(cliente);
    }

    [HttpPost]
    public async Task<ActionResult<Cliente>> Crear(ClienteRequest request, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        return ObtenerUsuario() is not { } idUsuario
            ? Problema(ErroresClientes.DatosInvalidos, "La sesión no identifica al usuario.")
            : Responder(await clientes.CrearAsync(request.ASolicitud(), idUsuario, cancellationToken));
    }

    [HttpPut("{idCliente:int}")]
    public async Task<ActionResult<Cliente>> Actualizar(
        int idCliente,
        ClienteRequest request,
        CancellationToken cancellationToken)
    {
        return !ModelState.IsValid
            ? ValidationProblem(ModelState)
            : Responder(await clientes.ActualizarAsync(idCliente, request.ASolicitud(), cancellationToken));
    }

    [HttpPost("{idCliente:int}/activacion")]
    public async Task<IActionResult> Activar(int idCliente, CancellationToken cancellationToken)
    {
        return Responder(await clientes.CambiarEstadoAsync(idCliente, true, cancellationToken));
    }

    [HttpDelete("{idCliente:int}/activacion")]
    public async Task<IActionResult> Inactivar(int idCliente, CancellationToken cancellationToken)
    {
        return Responder(await clientes.CambiarEstadoAsync(idCliente, false, cancellationToken));
    }

    // ---------------------------------------------------------------- contactos

    [HttpGet("{idCliente:int}/contactos")]
    public async Task<ActionResult<IReadOnlyList<ContactoCliente>>> Contactos(
        int idCliente,
        CancellationToken cancellationToken)
    {
        return Ok(await clientes.ListarContactosAsync(idCliente, cancellationToken));
    }

    [HttpPost("{idCliente:int}/contactos")]
    public async Task<ActionResult<ContactoCliente>> CrearContacto(
        int idCliente,
        ContactoRequest request,
        CancellationToken cancellationToken)
    {
        return !ModelState.IsValid
            ? ValidationProblem(ModelState)
            : Responder(await clientes.GuardarContactoAsync(
                idCliente, 0, request.ASolicitud(), cancellationToken));
    }

    [HttpPut("{idCliente:int}/contactos/{idContacto:int}")]
    public async Task<ActionResult<ContactoCliente>> ActualizarContacto(
        int idCliente,
        int idContacto,
        ContactoRequest request,
        CancellationToken cancellationToken)
    {
        return !ModelState.IsValid
            ? ValidationProblem(ModelState)
            : Responder(await clientes.GuardarContactoAsync(
                idCliente, idContacto, request.ASolicitud(), cancellationToken));
    }

    [HttpDelete("contactos/{idContacto:int}")]
    public async Task<IActionResult> InactivarContacto(int idContacto, CancellationToken cancellationToken)
    {
        return Responder(await clientes.CambiarEstadoContactoAsync(idContacto, false, cancellationToken));
    }

    [HttpPost("contactos/{idContacto:int}/activacion")]
    public async Task<IActionResult> ActivarContacto(int idContacto, CancellationToken cancellationToken)
    {
        return Responder(await clientes.CambiarEstadoContactoAsync(idContacto, true, cancellationToken));
    }

    // ---------------------------------------------------------------- domicilios

    [HttpGet("{idCliente:int}/domicilios")]
    public async Task<ActionResult<IReadOnlyList<DomicilioCliente>>> Domicilios(
        int idCliente,
        CancellationToken cancellationToken)
    {
        return Ok(await clientes.ListarDomiciliosAsync(idCliente, cancellationToken));
    }

    [HttpPost("{idCliente:int}/domicilios")]
    public async Task<ActionResult<DomicilioCliente>> CrearDomicilio(
        int idCliente,
        DomicilioRequest request,
        CancellationToken cancellationToken)
    {
        return !ModelState.IsValid
            ? ValidationProblem(ModelState)
            : Responder(await clientes.GuardarDomicilioAsync(
                idCliente, 0, request.ASolicitud(), cancellationToken));
    }

    [HttpPut("{idCliente:int}/domicilios/{idDomicilio:int}")]
    public async Task<ActionResult<DomicilioCliente>> ActualizarDomicilio(
        int idCliente,
        int idDomicilio,
        DomicilioRequest request,
        CancellationToken cancellationToken)
    {
        return !ModelState.IsValid
            ? ValidationProblem(ModelState)
            : Responder(await clientes.GuardarDomicilioAsync(
                idCliente, idDomicilio, request.ASolicitud(), cancellationToken));
    }

    [HttpDelete("domicilios/{idDomicilio:int}")]
    public async Task<IActionResult> InactivarDomicilio(int idDomicilio, CancellationToken cancellationToken)
    {
        return Responder(await clientes.CambiarEstadoDomicilioAsync(idDomicilio, false, cancellationToken));
    }

    [HttpPost("domicilios/{idDomicilio:int}/activacion")]
    public async Task<IActionResult> ActivarDomicilio(int idDomicilio, CancellationToken cancellationToken)
    {
        return Responder(await clientes.CambiarEstadoDomicilioAsync(idDomicilio, true, cancellationToken));
    }

    // ---------------------------------------------------------------- sucursales

    [HttpGet("{idCliente:int}/sucursales")]
    public async Task<ActionResult<IReadOnlyList<SucursalHabilitada>>> Sucursales(
        int idCliente,
        CancellationToken cancellationToken)
    {
        return Ok(await comercial.ListarSucursalesAsync(idCliente, cancellationToken));
    }

    [HttpPut("{idCliente:int}/sucursales")]
    public async Task<IActionResult> HabilitarSucursal(
        int idCliente,
        SucursalClienteRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        return ObtenerUsuario() is not { } idUsuario
            ? Problema(ErroresClientes.DatosInvalidos, "La sesión no identifica al usuario.")
            : Responder(await comercial.HabilitarSucursalAsync(
                idCliente, request.IdSucursal, request.EsPrincipal, idUsuario, cancellationToken));
    }

    [HttpDelete("{idCliente:int}/sucursales/{idSucursal:int}")]
    public async Task<IActionResult> RevocarSucursal(
        int idCliente,
        int idSucursal,
        CancellationToken cancellationToken)
    {
        return Responder(await comercial.RevocarSucursalAsync(idCliente, idSucursal, cancellationToken));
    }

    // ---------------------------------------------------------------- asignaciones

    [HttpGet("{idCliente:int}/asignaciones/{tipo}")]
    public async Task<ActionResult<IReadOnlyList<AsignacionComercial>>> Asignaciones(
        int idCliente,
        TipoAsignacion tipo,
        CancellationToken cancellationToken)
    {
        return Ok(await comercial.ListarAsignacionesAsync(idCliente, tipo, cancellationToken));
    }

    [HttpPost("{idCliente:int}/asignaciones/{tipo}")]
    public async Task<IActionResult> Asignar(
        int idCliente,
        TipoAsignacion tipo,
        AsignacionRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        return ObtenerUsuario() is not { } idUsuario
            ? Problema(ErroresClientes.DatosInvalidos, "La sesión no identifica al usuario.")
            : Responder(await comercial.AsignarAsync(
                idCliente, tipo, request.ASolicitud(), idUsuario, cancellationToken));
    }

    /// <summary>
    /// Termina la asignación. Es un POST y no un DELETE por el mismo motivo que
    /// en los precios: lleva cuerpo y no borra nada.
    /// </summary>
    [HttpPost("asignaciones/{tipo}/{idAsignacion:long}/cierre")]
    public async Task<IActionResult> CerrarAsignacion(
        TipoAsignacion tipo,
        long idAsignacion,
        CierreAsignacionRequest request,
        CancellationToken cancellationToken)
    {
        return !ModelState.IsValid
            ? ValidationProblem(ModelState)
            : Responder(await comercial.CerrarAsignacionAsync(
                tipo, idAsignacion, request.Hasta, cancellationToken));
    }

    /// <summary>
    /// Sucursales donde un usuario de cartera puede operar para este cliente: la
    /// intersección entre su alcance y las habilitadas. Una lista vacía es una
    /// intersección vacía, y quien la consume la traduce a un rechazo.
    /// </summary>
    [HttpGet("{idCliente:int}/sucursales-operables")]
    public async Task<ActionResult<IReadOnlyList<SucursalHabilitada>>> SucursalesOperables(
        int idCliente,
        [FromQuery] int idUsuario,
        CancellationToken cancellationToken)
    {
        return Ok(await comercial.ResolverSucursalesOperablesAsync(
            idUsuario, idCliente, cancellationToken));
    }

    private static int EstadoDe(string codigo)
    {
        return codigo switch
        {
            ErroresClientes.NoEncontrado => StatusCodes.Status404NotFound,
            ErroresClientes.CodigoDuplicado => StatusCodes.Status409Conflict,
            ErroresClientes.IdentificacionDuplicada => StatusCodes.Status409Conflict,
            ErroresClientes.VigenciaSolapada => StatusCodes.Status409Conflict,
            ErroresClientes.SucursalNoHabilitada => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status422UnprocessableEntity
        };
    }

    private ObjectResult Problema(string codigo, string mensaje)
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

    private ActionResult<T> Responder<T>(Resultado<T> resultado)
    {
        return resultado.EsExito ? Ok(resultado.Valor) : Problema(resultado.Codigo!, resultado.Mensaje!);
    }

    private IActionResult Responder(Resultado resultado)
    {
        return resultado.EsExito ? NoContent() : Problema(resultado.Codigo!, resultado.Mensaje!);
    }

    private int? ObtenerUsuario()
    {
        var identificador = User.FindFirstValue(JwtRegisteredClaimNames.Sub);
        return int.TryParse(identificador, out var idUsuario) && idUsuario > 0 ? idUsuario : null;
    }
}
