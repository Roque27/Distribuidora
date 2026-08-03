using System.ComponentModel.DataAnnotations;
using Distribuidora.Backend.Authorization;
using Distribuidora.Backend.Compras;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Distribuidora.Backend.Controllers;

public sealed class ProveedorRequest
{
    [Required]
    [StringLength(200, MinimumLength = 1)]
    public string RazonSocial { get; init; } = string.Empty;

    [StringLength(50)]
    public string? IdentificacionFiscal { get; init; }

    [StringLength(150)]
    public string? ContactoNombre { get; init; }

    [StringLength(50)]
    public string? ContactoTelefono { get; init; }

    [StringLength(255)]
    [EmailAddress]
    public string? ContactoEmail { get; init; }

    public SolicitudProveedor ASolicitud()
    {
        return new SolicitudProveedor(
            RazonSocial,
            IdentificacionFiscal,
            ContactoNombre,
            ContactoTelefono,
            ContactoEmail);
    }
}

public sealed class CodigoProveedorRequest
{
    [Range(1, int.MaxValue)]
    public int IdProducto { get; init; }

    public int? IdPresentacion { get; init; }

    [Required]
    [StringLength(100, MinimumLength = 1)]
    public string CodigoProveedor { get; init; } = string.Empty;
}

[ApiController]
[Route("api/compras/proveedores")]
[Authorize(Policy = AuthorizationPolicies.ComprasOperar)]
public sealed class ProveedoresController : ComprasControllerBase
{
    private readonly ProveedorService proveedores;

    public ProveedoresController(ProveedorService proveedores)
    {
        this.proveedores = proveedores;
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<Proveedor>>> Listar(
        [FromQuery] bool soloActivos = false,
        [FromQuery] string? texto = null,
        CancellationToken cancellationToken = default)
    {
        return Ok(await proveedores.ListarAsync(soloActivos, texto, cancellationToken));
    }

    [HttpGet("{idProveedor:int}")]
    public async Task<ActionResult<Proveedor>> Obtener(int idProveedor, CancellationToken cancellationToken)
    {
        var proveedor = await proveedores.ObtenerAsync(idProveedor, cancellationToken);
        return proveedor is null
            ? Problema(ErroresCompras.NoEncontrado, "El proveedor no existe.")
            : Ok(proveedor);
    }

    [HttpPost]
    public async Task<ActionResult<Proveedor>> Crear(
        ProveedorRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        return Responder(await proveedores.CrearAsync(request.ASolicitud(), cancellationToken));
    }

    [HttpPut("{idProveedor:int}")]
    public async Task<ActionResult<Proveedor>> Actualizar(
        int idProveedor,
        ProveedorRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        return Responder(await proveedores.ActualizarAsync(idProveedor, request.ASolicitud(), cancellationToken));
    }

    [HttpPost("{idProveedor:int}/activacion")]
    public async Task<IActionResult> Activar(int idProveedor, CancellationToken cancellationToken)
    {
        return Responder(await proveedores.CambiarEstadoAsync(idProveedor, true, cancellationToken));
    }

    [HttpDelete("{idProveedor:int}/activacion")]
    public async Task<IActionResult> Inactivar(int idProveedor, CancellationToken cancellationToken)
    {
        return Responder(await proveedores.CambiarEstadoAsync(idProveedor, false, cancellationToken));
    }

    [HttpGet("{idProveedor:int}/codigos")]
    public async Task<ActionResult<IReadOnlyList<ProveedorProducto>>> Codigos(
        int idProveedor,
        CancellationToken cancellationToken)
    {
        return Ok(await proveedores.ListarCodigosAsync(idProveedor, cancellationToken));
    }

    [HttpPut("{idProveedor:int}/codigos")]
    public async Task<IActionResult> AsociarCodigo(
        int idProveedor,
        CodigoProveedorRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        return Responder(await proveedores.AsociarCodigoAsync(
            new ProveedorProducto(idProveedor, request.IdProducto, request.IdPresentacion, request.CodigoProveedor),
            cancellationToken));
    }
}
