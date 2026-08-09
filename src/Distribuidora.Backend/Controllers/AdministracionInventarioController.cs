using System.ComponentModel.DataAnnotations;
using Distribuidora.Backend.Authorization;
using Distribuidora.Backend.Catalogo;
using Distribuidora.Backend.Inventario;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Distribuidora.Backend.Controllers;

public sealed class EmpresaRequest
{
    [Required]
    [StringLength(200, MinimumLength = 1)]
    public string? RazonSocial { get; init; }

    [StringLength(50)]
    public string? IdentificacionFiscal { get; init; }

    [StringLength(300)]
    public string? Domicilio { get; init; }

    [Required]
    [StringLength(3, MinimumLength = 3)]
    public string? Moneda { get; init; }

    [Required]
    [StringLength(60, MinimumLength = 1)]
    public string? ZonaHoraria { get; init; }
}

public sealed class SucursalRequest
{
    [Required]
    [StringLength(50, MinimumLength = 1)]
    public string? Codigo { get; init; }

    [Required]
    [StringLength(150, MinimumLength = 1)]
    public string? Nombre { get; init; }
}

public sealed class DepositoRequest
{
    [Range(1, int.MaxValue)]
    public int IdSucursal { get; init; }

    [Required]
    [StringLength(50, MinimumLength = 1)]
    public string? Codigo { get; init; }

    [Required]
    [StringLength(150, MinimumLength = 1)]
    public string? Nombre { get; init; }
}

public sealed class AlcanceRequest
{
    [Range(1, int.MaxValue)]
    public int IdUsuario { get; init; }

    [Range(1, int.MaxValue)]
    public int IdSucursal { get; init; }

    public bool EsPredeterminada { get; init; }
}

[ApiController]
[Route("api/organizacion")]
public sealed class AdministracionInventarioController : ControllerBase
{
    private readonly IAdministracionRepository repositorio;

    public AdministracionInventarioController(IAdministracionRepository repositorio)
    {
        this.repositorio = repositorio;
    }

    [Authorize(Policy = AuthorizationPolicies.InventarioConsultar)]
    [HttpGet("empresa")]
    public async Task<ActionResult<Empresa>> ObtenerEmpresa(CancellationToken cancellationToken)
    {
        var empresa = await repositorio.ObtenerEmpresaAsync(cancellationToken);
        return empresa is null
            ? Problema(ErroresInventario.NoEncontrado, "La empresa no está configurada.", StatusCodes.Status404NotFound)
            : Ok(empresa);
    }

    [Authorize(Policy = AuthorizationPolicies.AdministracionInterna)]
    [HttpPut("empresa")]
    public async Task<IActionResult> GuardarEmpresa(EmpresaRequest request, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        await repositorio.GuardarEmpresaAsync(
            new Empresa(
                Normalizacion.Texto(request.RazonSocial!),
                request.IdentificacionFiscal,
                request.Domicilio,
                request.Moneda!.ToUpperInvariant(),
                request.ZonaHoraria!),
            cancellationToken);

        return NoContent();
    }

    [Authorize(Policy = AuthorizationPolicies.InventarioConsultar)]
    [HttpGet("sucursales")]
    public async Task<ActionResult<IReadOnlyList<Sucursal>>> ListarSucursales(CancellationToken cancellationToken)
    {
        return Ok(await repositorio.ListarSucursalesAsync(cancellationToken));
    }

    [Authorize(Policy = AuthorizationPolicies.AdministracionInterna)]
    [HttpPost("sucursales")]
    public async Task<ActionResult<Sucursal>> CrearSucursal(
        SucursalRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        var id = await repositorio.CrearSucursalAsync(
            Normalizacion.Codigo(request.Codigo!),
            Normalizacion.Texto(request.Nombre!),
            cancellationToken);

        if (id is null)
        {
            return Problema(
                ErroresInventario.CodigoDuplicado,
                "Ya existe una sucursal con ese código.",
                StatusCodes.Status409Conflict);
        }

        return Ok(await repositorio.ObtenerSucursalAsync(id.Value, cancellationToken));
    }

    [Authorize(Policy = AuthorizationPolicies.InventarioConsultar)]
    [HttpGet("depositos")]
    public async Task<ActionResult<IReadOnlyList<Deposito>>> ListarDepositos(
        [FromQuery] int? idSucursal,
        CancellationToken cancellationToken)
    {
        return Ok(await repositorio.ListarDepositosAsync(idSucursal, cancellationToken));
    }

    [Authorize(Policy = AuthorizationPolicies.AdministracionInterna)]
    [HttpPost("depositos")]
    public async Task<ActionResult<Deposito>> CrearDeposito(
        DepositoRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        var id = await repositorio.CrearDepositoAsync(
            request.IdSucursal,
            Normalizacion.Codigo(request.Codigo!),
            Normalizacion.Texto(request.Nombre!),
            cancellationToken);

        if (id is null)
        {
            return Problema(
                ErroresInventario.CodigoDuplicado,
                "Ya existe un depósito con ese código, o la sucursal indicada no existe.",
                StatusCodes.Status409Conflict);
        }

        return Ok(await repositorio.ObtenerDepositoAsync(id.Value, cancellationToken));
    }

    [Authorize(Policy = AuthorizationPolicies.AdministracionInterna)]
    [HttpPost("depositos/{idDeposito:int}/inactivar")]
    public async Task<IActionResult> InactivarDeposito(int idDeposito, CancellationToken cancellationToken)
    {
        return await repositorio.CambiarEstadoDepositoAsync(idDeposito, false, cancellationToken)
            ? NoContent()
            : Problema(ErroresInventario.NoEncontrado, "El depósito no existe.", StatusCodes.Status404NotFound);
    }

    [Authorize(Policy = AuthorizationPolicies.AdministracionInterna)]
    [HttpPost("depositos/{idDeposito:int}/activar")]
    public async Task<IActionResult> ActivarDeposito(int idDeposito, CancellationToken cancellationToken)
    {
        return await repositorio.CambiarEstadoDepositoAsync(idDeposito, true, cancellationToken)
            ? NoContent()
            : Problema(ErroresInventario.NoEncontrado, "El depósito no existe.", StatusCodes.Status404NotFound);
    }

    [Authorize(Policy = AuthorizationPolicies.InventarioConsultar)]
    [HttpGet("motivos-ajuste")]
    public async Task<ActionResult<IReadOnlyList<MotivoAjuste>>> ListarMotivos(CancellationToken cancellationToken)
    {
        return Ok(await repositorio.ListarMotivosAsync(cancellationToken));
    }

    /// <summary>
    /// Sucursales en las que puede operar un usuario interno. US012 dejó la
    /// asignación sin forma de consultarla ni de revertirla; US020 la completa
    /// porque su pantalla de usuarios es la que la administra.
    /// </summary>
    [Authorize(Policy = AuthorizationPolicies.AdministracionInterna)]
    [HttpGet("alcance")]
    public async Task<ActionResult<IReadOnlyList<int>>> Alcance(
        [FromQuery] int idUsuario,
        CancellationToken cancellationToken)
    {
        return Ok(await repositorio.ListarSucursalesDeUsuarioAsync(idUsuario, cancellationToken));
    }

    [Authorize(Policy = AuthorizationPolicies.AdministracionInterna)]
    [HttpDelete("alcance")]
    public async Task<IActionResult> QuitarAlcance(
        [FromQuery] int idUsuario,
        [FromQuery] int idSucursal,
        CancellationToken cancellationToken)
    {
        return await repositorio.QuitarSucursalAsync(idUsuario, idSucursal, cancellationToken)
            ? NoContent()
            : Problema(
                ErroresInventario.NoEncontrado,
                "El usuario no tenía esa sucursal asignada.",
                StatusCodes.Status404NotFound);
    }

    [Authorize(Policy = AuthorizationPolicies.AdministracionInterna)]
    [HttpPost("alcance")]
    public async Task<IActionResult> AsignarAlcance(AlcanceRequest request, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        await repositorio.AsignarSucursalAsync(
            request.IdUsuario,
            request.IdSucursal,
            request.EsPredeterminada,
            cancellationToken);

        return NoContent();
    }

    private ObjectResult Problema(string codigo, string mensaje, int estado)
    {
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
}
