using System.ComponentModel.DataAnnotations;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text.Json;
using Distribuidora.Backend.Authorization;
using Distribuidora.Backend.Catalogo;
using Distribuidora.Backend.Clientes;
using Distribuidora.Backend.Identity;
using Distribuidora.Backend.Inventario;
using Distribuidora.Backend.Logistica;
using Distribuidora.Backend.Pedidos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Distribuidora.Backend.Controllers;

public sealed class PedidoPortalRequest
{
    [Range(1, int.MaxValue)]
    public int IdSucursal { get; init; }

    public int? IdDomicilioEntrega { get; init; }

    public DateOnly? FechaPrometida { get; init; }

    [StringLength(500)]
    public string? Observacion { get; init; }
}

/// <summary>
/// Catálogo, carrito e historial del comercio, desde Web B2B.
///
/// **Ninguna ruta de este controlador acepta el identificador del cliente.** Sale
/// del vínculo aprobado de la sesión, igual que el contexto de US015. Aceptarlo y
/// comprobarlo después sería equivalente mientras ninguna ruta se olvide de
/// comprobar; no aceptarlo nunca no depende de que nadie se olvide.
///
/// El aislamiento no vive acá igual: <see cref="PedidoService"/> vuelve a
/// comprobar contra el vínculo en cada operación, porque el pedido sí llega por
/// identificador y adivinar uno es gratis.
/// </summary>
[ApiController]
[Route("api/portal")]
[Authorize(Policy = AuthorizationPolicies.PortalCliente)]
public sealed class PortalPedidosController : ControllerBase
{
    private readonly PedidoService pedidos;
    private readonly CatalogoVentaService catalogo;
    private readonly AccesoService accesos;
    private readonly IdempotenciaService idempotencia;
    private readonly LogisticaService logistica;

    public PortalPedidosController(
        PedidoService pedidos,
        CatalogoVentaService catalogo,
        AccesoService accesos,
        IdempotenciaService idempotencia,
        LogisticaService logistica)
    {
        this.pedidos = pedidos;
        this.catalogo = catalogo;
        this.accesos = accesos;
        this.idempotencia = idempotencia;
        this.logistica = logistica;
    }

    [HttpGet("catalogo")]
    public async Task<ActionResult<PaginaCatalogo>> Catalogo(
        [FromQuery] int idSucursal,
        [FromQuery] string? texto = null,
        [FromQuery] int? idCategoria = null,
        [FromQuery] bool soloConStock = false,
        [FromQuery] int numero = 1,
        [FromQuery] int tamano = 25,
        CancellationToken cancellationToken = default)
    {
        var contexto = await ResolverAsync(cancellationToken);
        if (!contexto.EsExito)
        {
            return Problema(contexto.Codigo!, contexto.Mensaje!);
        }

        var (tomador, idCliente) = contexto.Valor;
        return Responder(await catalogo.ConsultarAsync(
            new FiltroCatalogo(
                idCliente, idSucursal, texto, idCategoria, soloConStock, numero, tamano),
            tomador,
            cancellationToken: cancellationToken));
    }

    /// <summary>Historial del comercio. El filtro por cliente no es negociable.</summary>
    [HttpGet("pedidos")]
    public async Task<ActionResult<Pagina<Pedido>>> Historial(
        [FromQuery] string? numero = null,
        [FromQuery] int? idSucursal = null,
        [FromQuery] string[]? estado = null,
        [FromQuery] DateTimeOffset? desde = null,
        [FromQuery] DateTimeOffset? hasta = null,
        [FromQuery] int pagina = 1,
        [FromQuery] int tamano = 25,
        CancellationToken cancellationToken = default)
    {
        var contexto = await ResolverAsync(cancellationToken);
        if (!contexto.EsExito)
        {
            return Problema(contexto.Codigo!, contexto.Mensaje!);
        }

        return Ok(await pedidos.BuscarAsync(
            new FiltroPedidos(
                numero,
                contexto.Valor.IdCliente,
                null,
                idSucursal,
                null,
                estado,
                desde,
                hasta,
                pagina,
                tamano),
            contexto.Valor.Tomador,
            cancellationToken));
    }

    [HttpGet("pedidos/{idPedido:int}")]
    public async Task<ActionResult<Pedido>> Obtener(int idPedido, CancellationToken cancellationToken)
    {
        var contexto = await ResolverAsync(cancellationToken);
        return contexto.EsExito
            ? Responder(await pedidos.ObtenerAsync(idPedido, contexto.Valor.Tomador, cancellationToken))
            : Problema(contexto.Codigo!, contexto.Mensaje!);
    }

    [HttpPost("pedidos")]
    public async Task<ActionResult<Pedido>> Abrir(
        PedidoPortalRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        var contexto = await ResolverAsync(cancellationToken);
        if (!contexto.EsExito)
        {
            return Problema(contexto.Codigo!, contexto.Mensaje!);
        }

        var (tomador, idCliente) = contexto.Valor;
        return Responder(await pedidos.AbrirBorradorAsync(
            new SolicitudPedido(
                idCliente,
                request.IdSucursal,
                CanalPedido.WebB2B,
                request.IdDomicilioEntrega,
                request.FechaPrometida,
                request.Observacion),
            tomador,
            cancellationToken));
    }

    [HttpPut("pedidos/{idPedido:int}")]
    public async Task<ActionResult<Pedido>> Actualizar(
        int idPedido,
        BorradorRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        var contexto = await ResolverAsync(cancellationToken);
        return contexto.EsExito
            ? Responder(await pedidos.ActualizarBorradorAsync(
                idPedido,
                request.IdDomicilioEntrega,
                request.FechaPrometida,
                request.Observacion,
                contexto.Valor.Tomador,
                cancellationToken))
            : Problema(contexto.Codigo!, contexto.Mensaje!);
    }

    [HttpPut("pedidos/{idPedido:int}/renglones")]
    public async Task<ActionResult<Pedido>> GuardarRenglon(
        int idPedido,
        RenglonRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        var contexto = await ResolverAsync(cancellationToken);
        return contexto.EsExito
            ? Responder(await pedidos.GuardarRenglonAsync(
                idPedido,
                new SolicitudRenglon(request.IdProducto, request.IdPresentacion, request.Cantidad),
                contexto.Valor.Tomador,
                cancellationToken))
            : Problema(contexto.Codigo!, contexto.Mensaje!);
    }

    [HttpDelete("pedidos/{idPedido:int}/renglones/{idRenglon:int}")]
    public async Task<ActionResult<Pedido>> QuitarRenglon(
        int idPedido,
        int idRenglon,
        CancellationToken cancellationToken)
    {
        var contexto = await ResolverAsync(cancellationToken);
        return contexto.EsExito
            ? Responder(await pedidos.QuitarRenglonAsync(
                idPedido, idRenglon, contexto.Valor.Tomador, cancellationToken))
            : Problema(contexto.Codigo!, contexto.Mensaje!);
    }

    /// <summary>
    /// Confirma el pedido del comercio. La clave de idempotencia importa más acá
    /// que en Web Core: el comercio confirma desde su conexión y no desde la red
    /// de la empresa.
    /// </summary>
    [HttpPost("pedidos/{idPedido:int}/confirmacion")]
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

        var contexto = await ResolverAsync(cancellationToken);
        if (!contexto.EsExito)
        {
            return Problema(contexto.Codigo!, contexto.Mensaje!);
        }

        var tomador = contexto.Valor.Tomador;
        if (string.IsNullOrWhiteSpace(clave))
        {
            return Responder(await pedidos.ConfirmarAsync(
                idPedido, request.TotalAceptado, tomador, cancellationToken));
        }

        var resultado = await idempotencia.EjecutarAsync(
            clave,
            tomador.IdUsuario,
            $"portal.pedidos.confirmar:{idPedido}",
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

    /// <summary>
    /// El comercio cancela su propio pedido. Que pueda hacerlo mientras no esté
    /// aprobado es la decisión del plan: si la cuenta lo cargó, puede
    /// arrepentirse, y queda registrado igual que cualquier otra cancelación.
    /// </summary>
    [HttpPost("pedidos/{idPedido:int}/cancelacion")]
    public async Task<IActionResult> Cancelar(
        int idPedido,
        CancelacionRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        var contexto = await ResolverAsync(cancellationToken);
        return contexto.EsExito
            ? Responder(await pedidos.CancelarAsync(
                idPedido, request.Motivo, contexto.Valor.Tomador, cancellationToken))
            : Problema(contexto.Codigo!, contexto.Mensaje!);
    }

    /// <summary>
    /// La propuesta vigente del pedido, si la hay.
    ///
    /// El pedido se lee primero con el tomador del comercio: eso comprueba el
    /// vínculo. Ir directo a la propuesta dejaría que adivinar un identificador
    /// mostrara lo que otro comercio negocia.
    /// </summary>
    [HttpGet("pedidos/{idPedido:int}/propuesta")]
    public async Task<ActionResult<Propuesta>> ObtenerPropuesta(
        int idPedido,
        CancellationToken cancellationToken)
    {
        var contexto = await ResolverAsync(cancellationToken);
        if (!contexto.EsExito)
        {
            return Problema(contexto.Codigo!, contexto.Mensaje!);
        }

        var pedido = await pedidos.ObtenerAsync(idPedido, contexto.Valor.Tomador, cancellationToken);
        if (!pedido.EsExito)
        {
            return Problema(pedido.Codigo!, pedido.Mensaje!);
        }

        var propuesta = await logistica.ObtenerPropuestaAsync(idPedido, cancellationToken);

        // Sin propuesta vigente la respuesta es vacía y no un error: preguntar por
        // una propuesta que no existe es lo normal en un pedido que avanzó bien.
        return propuesta is null ? NoContent() : Ok(propuesta);
    }

    /// <summary>
    /// El comercio acepta la reducción. Quien creó el pedido del portal es su
    /// propia cuenta, así que la respuesta es suya y de nadie más: el servicio lo
    /// vuelve a comprobar contra el creador.
    /// </summary>
    [HttpPost("pedidos/{idPedido:int}/propuesta/aceptacion")]
    public async Task<IActionResult> AceptarPropuesta(
        int idPedido,
        CancellationToken cancellationToken)
    {
        var contexto = await ResolverAsync(cancellationToken);
        if (!contexto.EsExito)
        {
            return Problema(contexto.Codigo!, contexto.Mensaje!);
        }

        var pedido = await pedidos.ObtenerAsync(idPedido, contexto.Valor.Tomador, cancellationToken);
        if (!pedido.EsExito)
        {
            return Problema(pedido.Codigo!, pedido.Mensaje!);
        }

        return Responder(await logistica.AceptarPropuestaAsync(
            idPedido, contexto.Valor.Tomador.IdUsuario, cancellationToken));
    }

    /// <summary>
    /// El comercio rechaza la reducción y el pedido queda cancelado por ajuste.
    /// El motivo es obligatorio por la misma razón que en cualquier cancelación:
    /// alguien va a tener que explicar después por qué esta venta no se hizo.
    /// </summary>
    [HttpPost("pedidos/{idPedido:int}/propuesta/rechazo")]
    public async Task<IActionResult> RechazarPropuesta(
        int idPedido,
        CancelacionRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        var contexto = await ResolverAsync(cancellationToken);
        if (!contexto.EsExito)
        {
            return Problema(contexto.Codigo!, contexto.Mensaje!);
        }

        var pedido = await pedidos.ObtenerAsync(idPedido, contexto.Valor.Tomador, cancellationToken);
        if (!pedido.EsExito)
        {
            return Problema(pedido.Codigo!, pedido.Mensaje!);
        }

        return Responder(await logistica.RechazarPropuestaAsync(
            idPedido, request.Motivo, contexto.Valor.Tomador.IdUsuario, cancellationToken));
    }

    /// <summary>
    /// Quién llama y para qué comercio. Es lo primero de cada ruta y lo único que
    /// determina el cliente.
    /// </summary>
    private async Task<Resultado<(TomadorDePedido Tomador, int IdCliente)>> ResolverAsync(
        CancellationToken cancellationToken)
    {
        if (User.FindFirstValue(JwtRegisteredClaimNames.Sub) is not { } identificador
            || !int.TryParse(identificador, out var idUsuario)
            || idUsuario <= 0
            || User.FindFirstValue("name") is not { } nombreUsuario)
        {
            return Resultado<(TomadorDePedido, int)>.Error(
                ErroresPedidos.DatosInvalidos, "La sesión no identifica al usuario.");
        }

        var contexto = await accesos.ResolverContextoAsync(idUsuario, nombreUsuario, cancellationToken);
        if (!contexto.EsExito)
        {
            return Resultado<(TomadorDePedido, int)>.Error(contexto.Codigo!, contexto.Mensaje!);
        }

        // El rol viaja explícito y se fija acá: el resto del servicio decide por
        // él que esta es una cuenta de comercio, y no por la ruta que entró.
        return Resultado<(TomadorDePedido, int)>.Exito(
            (new TomadorDePedido(idUsuario, RoleCodes.Cliente), contexto.Valor!.IdCliente));
    }

    private static int EstadoDe(string codigo)
    {
        return codigo switch
        {
            ErroresPedidos.NoEncontrado => StatusCodes.Status404NotFound,
            ErroresPedidos.FueraDeCartera => StatusCodes.Status403Forbidden,
            ErroresPedidos.FueraDeAlcance => StatusCodes.Status403Forbidden,
            ErroresPedidos.TransicionInvalida => StatusCodes.Status409Conflict,
            ErroresPedidos.TotalCambiado => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status422UnprocessableEntity
        };
    }

    private ObjectResult Problema(string codigo, string mensaje)
    {
        return new ObjectResult(new ProblemDetails
        {
            Status = EstadoDe(codigo),
            Title = mensaje,
            Type = codigo
        })
        {
            StatusCode = EstadoDe(codigo)
        };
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
}
