using System.ComponentModel.DataAnnotations;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text.Json;
using Distribuidora.Backend.Authorization;
using Distribuidora.Backend.Catalogo;
using Distribuidora.Backend.Inventario;
using Distribuidora.Backend.Pedidos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Distribuidora.Backend.Controllers;

public sealed class PedidoRequest
{
    [Range(1, int.MaxValue)]
    public int IdCliente { get; init; }

    [Range(1, int.MaxValue)]
    public int IdSucursal { get; init; }

    public int? IdDomicilioEntrega { get; init; }

    public DateOnly? FechaPrometida { get; init; }

    [StringLength(500)]
    public string? Observacion { get; init; }
}

public sealed class BorradorRequest
{
    public int? IdDomicilioEntrega { get; init; }

    public DateOnly? FechaPrometida { get; init; }

    [StringLength(500)]
    public string? Observacion { get; init; }
}

public sealed class RenglonRequest
{
    [Range(1, int.MaxValue)]
    public int IdProducto { get; init; }

    /// <summary>Nulo es la venta a granel por unidad base.</summary>
    public int? IdPresentacion { get; init; }

    [Range(0.001, 9_999_999_999_999.999)]
    public decimal Cantidad { get; init; }
}

public sealed class ConfirmacionRequest
{
    /// <summary>
    /// El total que el usuario vio. Se compara contra el recálculo del servidor
    /// y **no se guarda ni se usa para cobrar**: si difieren, la respuesta trae
    /// el total nuevo y hace falta confirmar otra vez.
    /// </summary>
    [Range(0, 9_999_999_999_999_999.99)]
    public decimal TotalAceptado { get; init; }
}

public sealed class CancelacionRequest
{
    [Required]
    [StringLength(300, MinimumLength = 1)]
    public string Motivo { get; init; } = string.Empty;
}

[ApiController]
[Route("api/pedidos")]
[Authorize(Policy = AuthorizationPolicies.PedidosTomar)]
public sealed class PedidosController : ControllerBase
{
    private readonly PedidoService pedidos;
    private readonly IdempotenciaService idempotencia;
    private readonly CatalogoVentaService catalogo;

    public PedidosController(
        PedidoService pedidos,
        IdempotenciaService idempotencia,
        CatalogoVentaService catalogo)
    {
        this.pedidos = pedidos;
        this.idempotencia = idempotencia;
        this.catalogo = catalogo;
    }

    /// <summary>
    /// Qué se le puede vender a un comercio en una sucursal, ya cotizado. La
    /// lista de precios no es un parámetro: sale del cliente.
    /// </summary>
    [HttpGet("catalogo")]
    public async Task<ActionResult<PaginaCatalogo>> Catalogo(
        [FromQuery] int idCliente,
        [FromQuery] int idSucursal,
        [FromQuery] string? texto = null,
        [FromQuery] int? idCategoria = null,
        [FromQuery] bool soloConStock = false,
        [FromQuery] int numero = 1,
        [FromQuery] int tamano = 25,
        CancellationToken cancellationToken = default)
    {
        return ObtenerTomador() is not { } tomador
            ? Problema(ErroresPedidos.DatosInvalidos, "La sesión no identifica al usuario.")
            : Responder(await catalogo.ConsultarAsync(
                new FiltroCatalogo(
                    idCliente, idSucursal, texto, idCategoria, soloConStock, numero, tamano),
                tomador,
                cancellationToken: cancellationToken));
    }

    [HttpGet]
    public async Task<ActionResult<Pagina<Pedido>>> Buscar(
        [FromQuery] string? numero = null,
        [FromQuery] int? idCliente = null,
        [FromQuery] int? idVendedor = null,
        [FromQuery] int? idSucursal = null,
        [FromQuery] CanalPedido? canal = null,
        // Se repite para pedir varios: `?estado=APROBADO&estado=EN_PREPARACION`
        // es una etapa del ciclo logístico, no dos búsquedas.
        [FromQuery] string[]? estado = null,
        [FromQuery] DateTimeOffset? desde = null,
        [FromQuery] DateTimeOffset? hasta = null,
        [FromQuery] int pagina = 1,
        [FromQuery] int tamano = 25,
        CancellationToken cancellationToken = default)
    {
        return ObtenerTomador() is not { } tomador
            ? Problema(ErroresPedidos.DatosInvalidos, "La sesión no identifica al usuario.")
            : Ok(await pedidos.BuscarAsync(
                new FiltroPedidos(
                    numero, idCliente, idVendedor, idSucursal, canal, estado, desde, hasta, pagina, tamano),
                tomador,
                cancellationToken));
    }

    /// <summary>
    /// Un borrador viene recotizado con los precios de ahora; un pedido
    /// confirmado, tal cual quedó.
    /// </summary>
    [HttpGet("{idPedido:int}")]
    public async Task<ActionResult<Pedido>> Obtener(int idPedido, CancellationToken cancellationToken)
    {
        // Va por la sobrecarga que comprueba el acceso: la bandeja ya recorta por
        // cartera, y sin esta comprobación un identificador escrito a mano en la
        // barra de direcciones se saltearía ese recorte.
        return ObtenerTomador() is not { } tomador
            ? Problema(ErroresPedidos.DatosInvalidos, "La sesión no identifica al usuario.")
            : Responder(await pedidos.ObtenerAsync(idPedido, tomador, cancellationToken));
    }

    /// <summary>
    /// Abre el borrador del cliente y la sucursal. Si ya había uno empezado,
    /// devuelve ese: no se crean dos carritos para el mismo comercio.
    /// </summary>
    [HttpPost]
    public async Task<ActionResult<Pedido>> Abrir(PedidoRequest request, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        return ObtenerTomador() is not { } tomador
            ? Problema(ErroresPedidos.DatosInvalidos, "La sesión no identifica al usuario.")
            : Responder(await pedidos.AbrirBorradorAsync(
                new SolicitudPedido(
                    request.IdCliente,
                    request.IdSucursal,
                    CanalPedido.WebCore,
                    request.IdDomicilioEntrega,
                    request.FechaPrometida,
                    request.Observacion),
                tomador,
                cancellationToken));
    }

    [HttpPut("{idPedido:int}")]
    public async Task<ActionResult<Pedido>> Actualizar(
        int idPedido,
        BorradorRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        return ObtenerTomador() is not { } tomador
            ? Problema(ErroresPedidos.DatosInvalidos, "La sesión no identifica al usuario.")
            : Responder(await pedidos.ActualizarBorradorAsync(
                idPedido,
                request.IdDomicilioEntrega,
                request.FechaPrometida,
                request.Observacion,
                tomador,
                cancellationToken));
    }

    [HttpPut("{idPedido:int}/renglones")]
    public async Task<ActionResult<Pedido>> GuardarRenglon(
        int idPedido,
        RenglonRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        return ObtenerTomador() is not { } tomador
            ? Problema(ErroresPedidos.DatosInvalidos, "La sesión no identifica al usuario.")
            : Responder(await pedidos.GuardarRenglonAsync(
                idPedido,
                new SolicitudRenglon(request.IdProducto, request.IdPresentacion, request.Cantidad),
                tomador,
                cancellationToken));
    }

    [HttpDelete("{idPedido:int}/renglones/{idRenglon:int}")]
    public async Task<ActionResult<Pedido>> QuitarRenglon(
        int idPedido,
        int idRenglon,
        CancellationToken cancellationToken)
    {
        return ObtenerTomador() is not { } tomador
            ? Problema(ErroresPedidos.DatosInvalidos, "La sesión no identifica al usuario.")
            : Responder(await pedidos.QuitarRenglonAsync(idPedido, idRenglon, tomador, cancellationToken));
    }

    /// <summary>
    /// Confirma el borrador. Admite <c>Idempotency-Key</c> (decisión D005): un
    /// reintento por conexión inestable devuelve el pedido ya creado en lugar de
    /// numerarlo dos veces.
    /// </summary>
    [HttpPost("{idPedido:int}/confirmacion")]
    public async Task<ActionResult<Pedido>> Confirmar(
        int idPedido,
        ConfirmacionRequest request,
        [FromHeader(Name = "Idempotency-Key")] string? clave,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        if (ObtenerTomador() is not { } tomador)
        {
            return Problema(ErroresPedidos.DatosInvalidos, "La sesión no identifica al usuario.");
        }

        if (string.IsNullOrWhiteSpace(clave))
        {
            return Responder(await pedidos.ConfirmarAsync(
                idPedido, request.TotalAceptado, tomador, cancellationToken));
        }

        var resultado = await idempotencia.EjecutarAsync(
            clave,
            tomador.IdUsuario,
            $"pedidos.confirmar:{idPedido}",
            request,
            async () =>
            {
                var confirmacion = await pedidos.ConfirmarAsync(
                    idPedido, request.TotalAceptado, tomador, cancellationToken);

                return confirmacion.EsExito
                    ? (StatusCodes.Status200OK,
                       JsonSerializer.Serialize(
                           confirmacion.Valor, IdempotenciaService.OpcionesRespuesta))
                    : (EstadoDe(confirmacion.Codigo!), JsonSerializer.Serialize(
                        new ProblemDetails
                        {
                            Status = EstadoDe(confirmacion.Codigo!),
                            Title = confirmacion.Mensaje,
                            Type = confirmacion.Codigo
                        },
                        IdempotenciaService.OpcionesRespuesta));
            },
            cancellationToken);

        return resultado.Estado switch
        {
            EstadoIdempotencia.Conflicto => Problema(
                ErroresPedidos.DatosInvalidos,
                "La clave de idempotencia ya se usó con otro cuerpo.",
                StatusCodes.Status409Conflict),
            EstadoIdempotencia.EnCurso => Problema(
                ErroresPedidos.DatosInvalidos,
                "La confirmación con esa clave está en curso.",
                StatusCodes.Status409Conflict),
            _ => new ContentResult
            {
                StatusCode = resultado.EstadoHttp,
                ContentType = "application/json",
                Content = resultado.Respuesta
            }
        };
    }

    [HttpPost("{idPedido:int}/cancelacion")]
    public async Task<IActionResult> Cancelar(
        int idPedido,
        CancelacionRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        return ObtenerTomador() is not { } tomador
            ? Problema(ErroresPedidos.DatosInvalidos, "La sesión no identifica al usuario.")
            : Responder(await pedidos.CancelarAsync(idPedido, request.Motivo, tomador, cancellationToken));
    }

    private static int EstadoDe(string codigo)
    {
        return codigo switch
        {
            ErroresPedidos.NoEncontrado => StatusCodes.Status404NotFound,
            ErroresPedidos.FueraDeCartera => StatusCodes.Status403Forbidden,
            ErroresPedidos.FueraDeAlcance => StatusCodes.Status403Forbidden,
            ErroresPedidos.TransicionInvalida => StatusCodes.Status409Conflict,
            // El total que cambió no es un dato mal formado: es un conflicto con
            // lo que el usuario tenía en pantalla, y se resuelve confirmando otra
            // vez con el número nuevo.
            ErroresPedidos.TotalCambiado => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status422UnprocessableEntity
        };
    }

    private ObjectResult Problema(string codigo, string mensaje)
    {
        return Problema(codigo, mensaje, EstadoDe(codigo));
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

    private ActionResult<T> Responder<T>(Resultado<T> resultado)
    {
        return resultado.EsExito ? Ok(resultado.Valor) : Problema(resultado.Codigo!, resultado.Mensaje!);
    }

    private IActionResult Responder(Resultado resultado)
    {
        return resultado.EsExito ? NoContent() : Problema(resultado.Codigo!, resultado.Mensaje!);
    }

    private TomadorDePedido? ObtenerTomador()
    {
        var identificador = User.FindFirstValue(JwtRegisteredClaimNames.Sub);
        var rol = User.FindFirstValue("role");

        return int.TryParse(identificador, out var idUsuario) && idUsuario > 0 && rol is not null
            ? new TomadorDePedido(idUsuario, rol)
            : null;
    }
}
