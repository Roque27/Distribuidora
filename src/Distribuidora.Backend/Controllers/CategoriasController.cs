using Distribuidora.Backend.Authorization;
using Distribuidora.Backend.Catalogo;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Distribuidora.Backend.Controllers;

[ApiController]
[Route("api/catalogo/categorias")]
public sealed class CategoriasController : CatalogoControllerBase
{
    private readonly CategoriaService service;

    public CategoriasController(CategoriaService service)
    {
        this.service = service;
    }

    [Authorize(Policy = AuthorizationPolicies.CatalogoConsultar)]
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<Categoria>>> Listar(
        [FromQuery] bool soloActivas = false,
        CancellationToken cancellationToken = default)
    {
        return Ok(await service.ListarAsync(soloActivas, cancellationToken));
    }

    [Authorize(Policy = AuthorizationPolicies.CatalogoConsultar)]
    [HttpGet("{idCategoria:int}")]
    public async Task<ActionResult<Categoria>> Obtener(
        int idCategoria,
        CancellationToken cancellationToken)
    {
        var categoria = await service.ObtenerAsync(idCategoria, cancellationToken);
        return categoria is null
            ? Problema(ErroresCatalogo.NoEncontrado, "La categoría no existe.")
            : Ok(categoria);
    }

    [Authorize(Policy = AuthorizationPolicies.CatalogoAdministrar)]
    [HttpPost]
    public async Task<ActionResult<Categoria>> Crear(
        CategoriaRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        return Responder(await service.CrearAsync(request, cancellationToken));
    }

    [Authorize(Policy = AuthorizationPolicies.CatalogoAdministrar)]
    [HttpPut("{idCategoria:int}")]
    public async Task<ActionResult<Categoria>> Actualizar(
        int idCategoria,
        CategoriaRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        return Responder(await service.ActualizarAsync(idCategoria, request, cancellationToken));
    }

    [Authorize(Policy = AuthorizationPolicies.CatalogoAdministrar)]
    [HttpPost("{idCategoria:int}/inactivar")]
    public async Task<IActionResult> Inactivar(int idCategoria, CancellationToken cancellationToken)
    {
        return Responder(await service.CambiarEstadoAsync(idCategoria, false, cancellationToken));
    }

    [Authorize(Policy = AuthorizationPolicies.CatalogoAdministrar)]
    [HttpPost("{idCategoria:int}/activar")]
    public async Task<IActionResult> Activar(int idCategoria, CancellationToken cancellationToken)
    {
        return Responder(await service.CambiarEstadoAsync(idCategoria, true, cancellationToken));
    }
}

[ApiController]
[Route("api/catalogo/marcas")]
public sealed class MarcasController : CatalogoControllerBase
{
    private readonly MarcaService service;

    public MarcasController(MarcaService service)
    {
        this.service = service;
    }

    [Authorize(Policy = AuthorizationPolicies.CatalogoConsultar)]
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<Marca>>> Listar(
        [FromQuery] bool soloActivas = false,
        CancellationToken cancellationToken = default)
    {
        return Ok(await service.ListarAsync(soloActivas, cancellationToken));
    }

    [Authorize(Policy = AuthorizationPolicies.CatalogoAdministrar)]
    [HttpPost]
    public async Task<ActionResult<Marca>> Crear(MarcaRequest request, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        return Responder(await service.CrearAsync(request, cancellationToken));
    }

    [Authorize(Policy = AuthorizationPolicies.CatalogoAdministrar)]
    [HttpPut("{idMarca:int}")]
    public async Task<ActionResult<Marca>> Actualizar(
        int idMarca,
        MarcaRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        return Responder(await service.ActualizarAsync(idMarca, request, cancellationToken));
    }

    [Authorize(Policy = AuthorizationPolicies.CatalogoAdministrar)]
    [HttpPost("{idMarca:int}/inactivar")]
    public async Task<IActionResult> Inactivar(int idMarca, CancellationToken cancellationToken)
    {
        return Responder(await service.CambiarEstadoAsync(idMarca, false, cancellationToken));
    }

    [Authorize(Policy = AuthorizationPolicies.CatalogoAdministrar)]
    [HttpPost("{idMarca:int}/activar")]
    public async Task<IActionResult> Activar(int idMarca, CancellationToken cancellationToken)
    {
        return Responder(await service.CambiarEstadoAsync(idMarca, true, cancellationToken));
    }
}

[ApiController]
[Route("api/catalogo")]
public sealed class UnidadesController : CatalogoControllerBase
{
    private readonly IUnidadRepository repository;

    public UnidadesController(IUnidadRepository repository)
    {
        this.repository = repository;
    }

    [Authorize(Policy = AuthorizationPolicies.CatalogoConsultar)]
    [HttpGet("tipos-medicion")]
    public async Task<ActionResult<IReadOnlyList<TipoMedicion>>> ListarTipos(CancellationToken cancellationToken)
    {
        return Ok(await repository.ListarTiposAsync(cancellationToken));
    }

    [Authorize(Policy = AuthorizationPolicies.CatalogoConsultar)]
    [HttpGet("unidades")]
    public async Task<ActionResult<IReadOnlyList<UnidadMedida>>> ListarUnidades(CancellationToken cancellationToken)
    {
        return Ok(await repository.ListarUnidadesAsync(cancellationToken));
    }
}
