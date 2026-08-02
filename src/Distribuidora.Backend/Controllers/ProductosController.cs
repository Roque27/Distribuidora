using Distribuidora.Backend.Authorization;
using Distribuidora.Backend.Catalogo;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Distribuidora.Backend.Controllers;

[ApiController]
[Route("api/catalogo/productos")]
public sealed class ProductosController : CatalogoControllerBase
{
    private const int TamanoPaginaMaximo = 100;

    private readonly ProductoService productos;
    private readonly PresentacionService presentaciones;

    public ProductosController(ProductoService productos, PresentacionService presentaciones)
    {
        this.productos = productos;
        this.presentaciones = presentaciones;
    }

    [Authorize(Policy = AuthorizationPolicies.CatalogoConsultar)]
    [HttpGet]
    public async Task<ActionResult<Pagina<Producto>>> Buscar(
        [FromQuery] string? texto,
        [FromQuery] int? idCategoria,
        [FromQuery] string? estado,
        [FromQuery] bool? comprable,
        [FromQuery] bool? vendible,
        [FromQuery] bool? elaborable,
        [FromQuery] int numero = 1,
        [FromQuery] int tamano = 25,
        CancellationToken cancellationToken = default)
    {
        var filtro = new FiltroProductos(
            string.IsNullOrWhiteSpace(texto) ? null : texto.Trim(),
            idCategoria,
            string.IsNullOrWhiteSpace(estado) ? null : estado.Trim().ToUpperInvariant(),
            comprable,
            vendible,
            elaborable,
            numero < 1 ? 1 : numero,
            tamano is < 1 or > TamanoPaginaMaximo ? 25 : tamano);

        return Ok(await productos.BuscarAsync(filtro, cancellationToken));
    }

    [Authorize(Policy = AuthorizationPolicies.CatalogoConsultar)]
    [HttpGet("{idProducto:int}")]
    public async Task<ActionResult<Producto>> Obtener(int idProducto, CancellationToken cancellationToken)
    {
        var producto = await productos.ObtenerAsync(idProducto, cancellationToken);
        return producto is null
            ? Problema(ErroresCatalogo.NoEncontrado, "El producto no existe.")
            : Ok(producto);
    }

    [Authorize(Policy = AuthorizationPolicies.CatalogoConsultar)]
    [HttpGet("vendibles")]
    public async Task<ActionResult<IReadOnlyList<ProductoComercial>>> Vendibles(CancellationToken cancellationToken)
    {
        return Ok(await productos.ListarComercialAsync(true, cancellationToken));
    }

    [Authorize(Policy = AuthorizationPolicies.CatalogoConsultar)]
    [HttpGet("comprables")]
    public async Task<ActionResult<IReadOnlyList<ProductoComercial>>> Comprables(CancellationToken cancellationToken)
    {
        return Ok(await productos.ListarComercialAsync(false, cancellationToken));
    }

    [Authorize(Policy = AuthorizationPolicies.CatalogoAdministrar)]
    [HttpPost]
    public async Task<ActionResult<Producto>> Crear(ProductoRequest request, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        return Responder(await productos.CrearAsync(request, cancellationToken));
    }

    [Authorize(Policy = AuthorizationPolicies.CatalogoAdministrar)]
    [HttpPut("{idProducto:int}")]
    public async Task<ActionResult<Producto>> Actualizar(
        int idProducto,
        ProductoRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        return Responder(await productos.ActualizarAsync(idProducto, request, cancellationToken));
    }

    [Authorize(Policy = AuthorizationPolicies.CatalogoAdministrar)]
    [HttpPost("{idProducto:int}/activar")]
    public async Task<ActionResult<Producto>> Activar(int idProducto, CancellationToken cancellationToken)
    {
        return Responder(await productos.ActivarAsync(idProducto, cancellationToken));
    }

    [Authorize(Policy = AuthorizationPolicies.CatalogoAdministrar)]
    [HttpPost("{idProducto:int}/inactivar")]
    public async Task<ActionResult<Producto>> Inactivar(int idProducto, CancellationToken cancellationToken)
    {
        return Responder(await productos.InactivarAsync(idProducto, cancellationToken));
    }

    [Authorize(Policy = AuthorizationPolicies.CatalogoConsultar)]
    [HttpGet("{idProducto:int}/presentaciones")]
    public async Task<ActionResult<IReadOnlyList<Presentacion>>> ListarPresentaciones(
        int idProducto,
        CancellationToken cancellationToken)
    {
        return Ok(await presentaciones.ListarAsync(idProducto, cancellationToken));
    }

    [Authorize(Policy = AuthorizationPolicies.CatalogoAdministrar)]
    [HttpPost("{idProducto:int}/presentaciones")]
    public async Task<ActionResult<Presentacion>> CrearPresentacion(
        int idProducto,
        PresentacionRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        return Responder(await presentaciones.CrearAsync(idProducto, request, cancellationToken));
    }
}

[ApiController]
[Route("api/catalogo/presentaciones")]
public sealed class PresentacionesController : CatalogoControllerBase
{
    private readonly PresentacionService service;

    public PresentacionesController(PresentacionService service)
    {
        this.service = service;
    }

    [Authorize(Policy = AuthorizationPolicies.CatalogoAdministrar)]
    [HttpPut("{idPresentacion:int}")]
    public async Task<ActionResult<Presentacion>> Actualizar(
        int idPresentacion,
        ActualizarPresentacionRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        return Responder(await service.ActualizarAsync(idPresentacion, request, cancellationToken));
    }

    [Authorize(Policy = AuthorizationPolicies.CatalogoAdministrar)]
    [HttpPost("{idPresentacion:int}/inactivar")]
    public async Task<IActionResult> Inactivar(int idPresentacion, CancellationToken cancellationToken)
    {
        return Responder(await service.CambiarEstadoAsync(idPresentacion, false, cancellationToken));
    }

    [Authorize(Policy = AuthorizationPolicies.CatalogoAdministrar)]
    [HttpPost("{idPresentacion:int}/activar")]
    public async Task<IActionResult> Activar(int idPresentacion, CancellationToken cancellationToken)
    {
        return Responder(await service.CambiarEstadoAsync(idPresentacion, true, cancellationToken));
    }

    [Authorize(Policy = AuthorizationPolicies.CatalogoAdministrar)]
    [HttpPut("{idPresentacion:int}/composicion")]
    public async Task<IActionResult> DefinirComposicion(
        int idPresentacion,
        ComposicionRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        return Responder(await service.DefinirComposicionAsync(idPresentacion, request, cancellationToken));
    }

    [Authorize(Policy = AuthorizationPolicies.CatalogoConsultar)]
    [HttpGet("{idPresentacion:int}/codigos-barras")]
    public async Task<ActionResult<IReadOnlyList<CodigoBarras>>> ListarCodigos(
        int idPresentacion,
        CancellationToken cancellationToken)
    {
        return Ok(await service.ListarCodigosAsync(idPresentacion, cancellationToken));
    }

    [Authorize(Policy = AuthorizationPolicies.CatalogoAdministrar)]
    [HttpPost("{idPresentacion:int}/codigos-barras")]
    public async Task<ActionResult<CodigoBarras>> AgregarCodigo(
        int idPresentacion,
        CodigoBarrasRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        return Responder(await service.AgregarCodigoAsync(idPresentacion, request, cancellationToken));
    }

    [Authorize(Policy = AuthorizationPolicies.CatalogoAdministrar)]
    [HttpDelete("codigos-barras/{idCodigoBarras:int}")]
    public async Task<IActionResult> InactivarCodigo(int idCodigoBarras, CancellationToken cancellationToken)
    {
        return Responder(await service.InactivarCodigoAsync(idCodigoBarras, cancellationToken));
    }
}
