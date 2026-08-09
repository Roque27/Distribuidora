using System.ComponentModel.DataAnnotations;
using Distribuidora.Backend.Authorization;
using Distribuidora.Backend.Catalogo;
using Distribuidora.Backend.Precios;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Distribuidora.Backend.Controllers;

public sealed class ListaRequest
{
    [Required]
    [StringLength(50, MinimumLength = 1)]
    public string Codigo { get; init; } = string.Empty;

    [Required]
    [StringLength(150, MinimumLength = 1)]
    public string Nombre { get; init; } = string.Empty;

    public SolicitudLista ASolicitud()
    {
        return new SolicitudLista(Codigo, Nombre);
    }
}

public sealed class PrecioRequest
{
    [Range(1, int.MaxValue)]
    public int IdProducto { get; init; }

    /// <summary>Nulo es la venta a granel por unidad base.</summary>
    public int? IdPresentacion { get; init; }

    [Range(0, 9_999_999_999_999_999.99)]
    public decimal Importe { get; init; }

    [Required]
    public DateTimeOffset Desde { get; init; }

    /// <summary>Nulo es un precio que rige hasta que otro lo reemplace.</summary>
    public DateTimeOffset? Hasta { get; init; }
}

public sealed class CierreVigenciaRequest
{
    [Required]
    public DateTimeOffset Hasta { get; init; }
}

public sealed class ActualizacionMasivaRequest
{
    [Range(-100, 1000)]
    public decimal Porcentaje { get; init; }

    /// <summary>Instante desde el que rigen los importes nuevos.</summary>
    public DateTimeOffset? Desde { get; init; }
}

[ApiController]
[Route("api/precios/listas")]
[Authorize(Policy = AuthorizationPolicies.PreciosAdministrar)]
public sealed class ListasPreciosController : PreciosControllerBase
{
    private readonly ListaPreciosService listas;
    private readonly PrecioService precios;
    private readonly ActualizacionMasivaService actualizaciones;

    public ListasPreciosController(
        ListaPreciosService listas,
        PrecioService precios,
        ActualizacionMasivaService actualizaciones)
    {
        this.listas = listas;
        this.precios = precios;
        this.actualizaciones = actualizaciones;
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<ListaPrecios>>> Listar(
        [FromQuery] bool soloActivas = false,
        CancellationToken cancellationToken = default)
    {
        return Ok(await listas.ListarAsync(soloActivas, cancellationToken));
    }

    [HttpGet("{idLista:int}")]
    public async Task<ActionResult<ListaPrecios>> Obtener(int idLista, CancellationToken cancellationToken)
    {
        var lista = await listas.ObtenerAsync(idLista, cancellationToken);
        return lista is null
            ? Problema(ErroresPrecios.NoEncontrado, "La lista de precios no existe.")
            : Ok(lista);
    }

    [HttpPost]
    public async Task<ActionResult<ListaPrecios>> Crear(
        ListaRequest request,
        CancellationToken cancellationToken)
    {
        return !ModelState.IsValid
            ? ValidationProblem(ModelState)
            : Responder(await listas.CrearAsync(request.ASolicitud(), cancellationToken));
    }

    [HttpPut("{idLista:int}")]
    public async Task<ActionResult<ListaPrecios>> Actualizar(
        int idLista,
        ListaRequest request,
        CancellationToken cancellationToken)
    {
        return !ModelState.IsValid
            ? ValidationProblem(ModelState)
            : Responder(await listas.ActualizarAsync(idLista, request.ASolicitud(), cancellationToken));
    }

    [HttpPost("{idLista:int}/activacion")]
    public async Task<IActionResult> Activar(int idLista, CancellationToken cancellationToken)
    {
        return Responder(await listas.CambiarEstadoAsync(idLista, true, cancellationToken));
    }

    [HttpDelete("{idLista:int}/activacion")]
    public async Task<IActionResult> Inactivar(int idLista, CancellationToken cancellationToken)
    {
        return Responder(await listas.CambiarEstadoAsync(idLista, false, cancellationToken));
    }

    [HttpPost("{idLista:int}/predeterminada")]
    public async Task<IActionResult> MarcarPredeterminada(int idLista, CancellationToken cancellationToken)
    {
        return Responder(await listas.MarcarPredeterminadaAsync(idLista, cancellationToken));
    }

    [HttpGet("{idLista:int}/precios")]
    public async Task<ActionResult<Pagina<PrecioDeLista>>> Precios(
        int idLista,
        [FromQuery] string? texto = null,
        [FromQuery] int? idCategoria = null,
        [FromQuery] int? idProducto = null,
        [FromQuery] EstadoVigencia? estado = null,
        [FromQuery] DateTimeOffset? referencia = null,
        [FromQuery] int numero = 1,
        [FromQuery] int tamano = 50,
        CancellationToken cancellationToken = default)
    {
        return Ok(await precios.BuscarAsync(
            new FiltroPrecios(
                idLista,
                texto,
                idCategoria,
                idProducto,
                estado,
                referencia ?? DateTimeOffset.UtcNow,
                numero,
                tamano),
            cancellationToken));
    }

    /// <summary>
    /// Historial completo de una modalidad, de la vigencia más nueva a la más
    /// vieja. Ninguna se borra ni se reescribe.
    /// </summary>
    [HttpGet("{idLista:int}/precios/historial")]
    public async Task<ActionResult<IReadOnlyList<PrecioLista>>> Historial(
        int idLista,
        [FromQuery] int idProducto,
        [FromQuery] int? idPresentacion = null,
        CancellationToken cancellationToken = default)
    {
        return Ok(await precios.ListarVigenciasAsync(
            idLista, idProducto, idPresentacion, cancellationToken));
    }

    [HttpPost("{idLista:int}/precios")]
    public async Task<ActionResult<PrecioLista>> RegistrarPrecio(
        int idLista,
        PrecioRequest request,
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

        return Responder(await precios.RegistrarAsync(
            new SolicitudPrecio(
                idLista,
                request.IdProducto,
                request.IdPresentacion,
                request.Importe,
                request.Desde,
                request.Hasta),
            idUsuario,
            cancellationToken));
    }

    /// <summary>
    /// Termina la vigencia de un precio. Es un POST y no un DELETE porque lleva
    /// cuerpo —el instante de cierre— y porque no borra nada: el precio sigue
    /// existiendo con su tramo terminado.
    /// </summary>
    [HttpPost("precios/{idPrecio:long}/cierre")]
    public async Task<IActionResult> CerrarPrecio(
        long idPrecio,
        CierreVigenciaRequest request,
        CancellationToken cancellationToken)
    {
        return !ModelState.IsValid
            ? ValidationProblem(ModelState)
            : Responder(await precios.CerrarAsync(idPrecio, request.Hasta, cancellationToken));
    }

    /// <summary>
    /// Modalidades vendibles sin precio vigente. Es lo que hay que completar
    /// antes de poner una lista en uso.
    /// </summary>
    [HttpGet("{idLista:int}/faltantes")]
    public async Task<ActionResult<IReadOnlyList<ModalidadSinPrecio>>> Faltantes(
        int idLista,
        [FromQuery] DateTimeOffset? referencia = null,
        CancellationToken cancellationToken = default)
    {
        return Ok(await precios.ListarFaltantesAsync(
            idLista, referencia ?? DateTimeOffset.UtcNow, cancellationToken));
    }

    [HttpPost("{idLista:int}/actualizaciones/vista-previa")]
    public async Task<ActionResult<IReadOnlyList<VistaPreviaPrecio>>> VistaPrevia(
        int idLista,
        ActualizacionMasivaRequest request,
        CancellationToken cancellationToken)
    {
        return !ModelState.IsValid
            ? ValidationProblem(ModelState)
            : Responder(await actualizaciones.PrevisualizarAsync(
                idLista, request.Porcentaje, request.Desde, cancellationToken));
    }

    [HttpPost("{idLista:int}/actualizaciones")]
    public async Task<ActionResult<ActualizacionMasiva>> Aplicar(
        int idLista,
        ActualizacionMasivaRequest request,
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

        return Responder(await actualizaciones.AplicarAsync(
            idLista, request.Porcentaje, idUsuario, request.Desde, cancellationToken));
    }

    [HttpGet("{idLista:int}/actualizaciones")]
    public async Task<ActionResult<IReadOnlyList<ActualizacionMasiva>>> Actualizaciones(
        int idLista,
        CancellationToken cancellationToken)
    {
        return Ok(await actualizaciones.ListarAsync(idLista, cancellationToken));
    }
}
