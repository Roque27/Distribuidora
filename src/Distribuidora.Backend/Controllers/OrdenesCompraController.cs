using System.ComponentModel.DataAnnotations;
using Distribuidora.Backend.Authorization;
using Distribuidora.Backend.Catalogo;
using Distribuidora.Backend.Compras;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Distribuidora.Backend.Controllers;

public sealed class RenglonOrdenRequest
{
    [Range(1, int.MaxValue)]
    public int IdProducto { get; init; }

    [Range(1, int.MaxValue)]
    public int IdPresentacion { get; init; }

    public decimal Cantidad { get; init; }

    public decimal CostoUnitario { get; init; }

    public SolicitudRenglonOrden ASolicitud()
    {
        return new SolicitudRenglonOrden(IdProducto, IdPresentacion, Cantidad, CostoUnitario);
    }
}

public sealed class OrdenCompraRequest
{
    [Range(1, int.MaxValue)]
    public int IdProveedor { get; init; }

    [Range(1, int.MaxValue)]
    public int IdSucursal { get; init; }

    [StringLength(500)]
    public string? Observacion { get; init; }

    public DateTimeOffset? FechaDocumento { get; init; }

    [Required]
    [MinLength(1)]
    public IReadOnlyList<RenglonOrdenRequest> Renglones { get; init; } = Array.Empty<RenglonOrdenRequest>();

    public SolicitudOrdenCompra ASolicitud()
    {
        return new SolicitudOrdenCompra(
            IdProveedor,
            IdSucursal,
            Observacion,
            FechaDocumento,
            Renglones.Select(r => r.ASolicitud()).ToArray());
    }
}

[ApiController]
[Route("api/compras/ordenes")]
[Authorize(Policy = AuthorizationPolicies.ComprasOperar)]
public sealed class OrdenesCompraController : ComprasControllerBase
{
    private readonly OrdenCompraService ordenes;
    private readonly RecepcionService recepciones;

    public OrdenesCompraController(OrdenCompraService ordenes, RecepcionService recepciones)
    {
        this.ordenes = ordenes;
        this.recepciones = recepciones;
    }

    [HttpGet]
    public async Task<ActionResult<Pagina<OrdenCompra>>> Buscar(
        [FromQuery] int? idProveedor,
        [FromQuery] int? idSucursal,
        [FromQuery] string? estado,
        [FromQuery] int? idProducto,
        [FromQuery] DateTimeOffset? desde,
        [FromQuery] DateTimeOffset? hasta,
        [FromQuery] int numero = 1,
        [FromQuery] int tamano = 50,
        CancellationToken cancellationToken = default)
    {
        return Ok(await ordenes.BuscarAsync(
            new FiltroOrdenes(idProveedor, idSucursal, estado, idProducto, desde, hasta, numero, tamano),
            cancellationToken));
    }

    [HttpGet("{idOrden:int}")]
    public async Task<ActionResult<OrdenCompra>> Obtener(int idOrden, CancellationToken cancellationToken)
    {
        var orden = await ordenes.ObtenerAsync(idOrden, cancellationToken);
        return orden is null
            ? Problema(ErroresCompras.NoEncontrado, "La orden no existe.")
            : Ok(orden);
    }

    /// <summary>
    /// Recepciones de una orden con sus renglones y el movimiento que generó
    /// cada uno: es el camino de la orden al inventario.
    /// </summary>
    [HttpGet("{idOrden:int}/recepciones")]
    public async Task<ActionResult<IReadOnlyList<Recepcion>>> Recepciones(
        int idOrden,
        CancellationToken cancellationToken)
    {
        return Ok(await recepciones.ListarPorOrdenAsync(idOrden, cancellationToken));
    }

    [HttpPost]
    public async Task<ActionResult<OrdenCompra>> Crear(
        OrdenCompraRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        if (ObtenerUsuario() is not { } idUsuario)
        {
            return Unauthorized();
        }

        return Responder(await ordenes.CrearAsync(request.ASolicitud(), idUsuario, cancellationToken));
    }

    [HttpPut("{idOrden:int}")]
    public async Task<ActionResult<OrdenCompra>> Actualizar(
        int idOrden,
        OrdenCompraRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        if (ObtenerUsuario() is not { } idUsuario)
        {
            return Unauthorized();
        }

        return Responder(await ordenes.ActualizarAsync(idOrden, request.ASolicitud(), idUsuario, cancellationToken));
    }

    [HttpPost("{idOrden:int}/emision")]
    public async Task<ActionResult<OrdenCompra>> Emitir(int idOrden, CancellationToken cancellationToken)
    {
        if (ObtenerUsuario() is not { } idUsuario)
        {
            return Unauthorized();
        }

        return Responder(await ordenes.EmitirAsync(idOrden, idUsuario, cancellationToken));
    }

    [HttpPost("{idOrden:int}/cancelacion")]
    public async Task<ActionResult<OrdenCompra>> Cancelar(int idOrden, CancellationToken cancellationToken)
    {
        if (ObtenerUsuario() is not { } idUsuario)
        {
            return Unauthorized();
        }

        return Responder(await ordenes.CancelarAsync(idOrden, idUsuario, cancellationToken));
    }
}
