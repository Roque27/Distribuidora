using System.ComponentModel.DataAnnotations;
using Distribuidora.Backend.Authorization;
using Distribuidora.Backend.Precios;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Distribuidora.Backend.Controllers;

public sealed class PrecioSucursalRequest
{
    [Range(1, int.MaxValue)]
    public int IdLista { get; init; }

    [Range(1, int.MaxValue)]
    public int IdProducto { get; init; }

    public int? IdPresentacion { get; init; }

    [Range(0, 9_999_999_999_999_999.99)]
    public decimal Importe { get; init; }

    [Required]
    public DateTimeOffset Desde { get; init; }

    public DateTimeOffset? Hasta { get; init; }
}

public sealed class ExclusionRequest
{
    [Range(1, int.MaxValue)]
    public int IdProducto { get; init; }

    /// <summary>
    /// Nulo excluye el producto entero de la sucursal. Con presentación, excluye
    /// solo esa modalidad.
    /// </summary>
    public int? IdPresentacion { get; init; }

    [StringLength(300)]
    public string? Motivo { get; init; }
}

/// <summary>
/// Lo que una sucursal decide por su cuenta: qué importes sobrescribe y qué
/// productos no comercializa.
/// </summary>
[ApiController]
[Route("api/precios/sucursales/{idSucursal:int}")]
[Authorize(Policy = AuthorizationPolicies.PreciosAdministrar)]
public sealed class SurtidoSucursalController : PreciosControllerBase
{
    private readonly PrecioService precios;

    public SurtidoSucursalController(PrecioService precios)
    {
        this.precios = precios;
    }

    [HttpGet("precios")]
    public async Task<ActionResult<IReadOnlyList<PrecioDeSucursal>>> Precios(
        int idSucursal,
        [FromQuery] int idLista,
        CancellationToken cancellationToken)
    {
        return Ok(await precios.ListarOverridesAsync(idLista, idSucursal, cancellationToken));
    }

    [HttpPost("precios")]
    public async Task<ActionResult<PrecioSucursal>> RegistrarPrecio(
        int idSucursal,
        PrecioSucursalRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        if (ObtenerUsuario() is not { } idUsuario)
        {
            return Problema(ErroresPrecios.DatosInvalidos, "La sesión no identifica al usuario.");
        }

        return Responder(await precios.RegistrarOverrideAsync(
            new SolicitudPrecioSucursal(
                request.IdLista,
                idSucursal,
                request.IdProducto,
                request.IdPresentacion,
                request.Importe,
                request.Desde,
                request.Hasta),
            idUsuario,
            cancellationToken));
    }

    /// <summary>
    /// Retirar el override devuelve la cotización de esta sucursal al importe
    /// global, sin tocar el resto de las sucursales.
    /// </summary>
    [HttpPost("precios/{idPrecioSucursal:long}/cierre")]
    public async Task<IActionResult> CerrarPrecio(
        int idSucursal,
        long idPrecioSucursal,
        CierreVigenciaRequest request,
        CancellationToken cancellationToken)
    {
        return !ModelState.IsValid
            ? ValidationProblem(ModelState)
            : Responder(await precios.CerrarOverrideAsync(
                idPrecioSucursal, request.Hasta, cancellationToken));
    }

    [HttpGet("exclusiones")]
    public async Task<ActionResult<IReadOnlyList<ExclusionDeSurtido>>> Exclusiones(
        int idSucursal,
        CancellationToken cancellationToken)
    {
        return Ok(await precios.ListarExclusionesAsync(idSucursal, cancellationToken));
    }

    [HttpPut("exclusiones")]
    public async Task<IActionResult> Excluir(
        int idSucursal,
        ExclusionRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        if (ObtenerUsuario() is not { } idUsuario)
        {
            return Problema(ErroresPrecios.DatosInvalidos, "La sesión no identifica al usuario.");
        }

        return Responder(await precios.ExcluirAsync(
            new ExclusionSurtido(
                idSucursal,
                request.IdProducto,
                request.IdPresentacion,
                request.Motivo,
                idUsuario,
                DateTimeOffset.UtcNow),
            cancellationToken));
    }

    [HttpDelete("exclusiones")]
    public async Task<IActionResult> Incluir(
        int idSucursal,
        [FromQuery] int idProducto,
        [FromQuery] int? idPresentacion = null,
        CancellationToken cancellationToken = default)
    {
        return Responder(await precios.IncluirAsync(
            idSucursal, idProducto, idPresentacion, cancellationToken));
    }
}
