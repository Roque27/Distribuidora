using Distribuidora.Backend.Authorization;
using Distribuidora.Backend.Precios;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Distribuidora.Backend.Controllers;

/// <summary>
/// La resolución de precio, expuesta una sola vez. Web B2B y Mobile consultan
/// acá en lugar de replicar la precedencia entre override, importe global y
/// exclusión de surtido.
///
/// Queda bajo <c>OperacionComercial</c> y no bajo <c>PreciosAdministrar</c>:
/// cotizar es parte de vender, cargar precios no.
/// </summary>
[ApiController]
[Route("api/precios/cotizaciones")]
[Authorize(Policy = AuthorizationPolicies.OperacionComercial)]
public sealed class CotizacionesController : PreciosControllerBase
{
    private readonly CotizacionService cotizaciones;

    public CotizacionesController(CotizacionService cotizaciones)
    {
        this.cotizaciones = cotizaciones;
    }

    /// <summary>
    /// Precio aplicable, con su origen. Sin <paramref name="idLista"/> se usa la
    /// lista predeterminada: hasta US015 no hay cliente al que asignarle una.
    /// </summary>
    [HttpGet]
    public async Task<ActionResult<PrecioResuelto>> Resolver(
        [FromQuery] int idSucursal,
        [FromQuery] int idProducto,
        [FromQuery] int? idPresentacion = null,
        [FromQuery] int? idLista = null,
        [FromQuery] DateTimeOffset? fecha = null,
        CancellationToken cancellationToken = default)
    {
        return Responder(await cotizaciones.ResolverAsync(
            idLista, idSucursal, idProducto, idPresentacion, fecha, cancellationToken));
    }

    /// <summary>
    /// Precio aplicable y subtotal de una cantidad, con el redondeo aplicado una
    /// sola vez sobre el subtotal.
    /// </summary>
    [HttpGet("subtotal")]
    public async Task<ActionResult<Cotizacion>> Cotizar(
        [FromQuery] int idSucursal,
        [FromQuery] int idProducto,
        [FromQuery] decimal cantidad,
        [FromQuery] int? idPresentacion = null,
        [FromQuery] int? idLista = null,
        [FromQuery] DateTimeOffset? fecha = null,
        CancellationToken cancellationToken = default)
    {
        return Responder(await cotizaciones.CotizarAsync(
            idLista, idSucursal, idProducto, idPresentacion, cantidad, fecha, cancellationToken));
    }
}
