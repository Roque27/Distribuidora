using System.ComponentModel.DataAnnotations;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text.Json;
using Distribuidora.Backend.Authorization;
using Distribuidora.Backend.Catalogo;
using Distribuidora.Backend.Inventario;
using Distribuidora.Backend.Logistica;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Distribuidora.Backend.Controllers;

public sealed class PropuestaRequest
{
    [Range(1, int.MaxValue)]
    public int IdDeposito { get; init; }

    /// <summary>
    /// Recortes adicionales por renglón, más allá de lo que el stock obliga.
    /// Administración puede ofrecer menos de lo disponible; nunca más.
    /// </summary>
    public Dictionary<int, decimal>? Reducciones { get; init; }
}

public sealed class AprobacionPedidoRequest
{
    /// <summary>
    /// Depósito desde el que se va a preparar. La reserva definitiva pertenece a
    /// uno solo: si el stock está repartido hay que consolidarlo con
    /// transferencias internas antes de aprobar.
    /// </summary>
    [Range(1, int.MaxValue)]
    public int IdDeposito { get; init; }
}

/// <summary>
/// Ciclo logístico del pedido. Aprobar compromete mercadería real, así que la
/// política es más estrecha que la de tomar pedidos: un vendedor carga un pedido
/// pero no decide a qué otro pedido se le quita el stock.
/// </summary>
[ApiController]
[Route("api/logistica/pedidos")]
[Authorize(Policy = AuthorizationPolicies.PedidosAprobar)]
public sealed class LogisticaController : ControllerBase
{
    private const string EncabezadoIdempotencia = "Idempotency-Key";

    private readonly LogisticaService logistica;
    private readonly IdempotenciaService idempotencia;

    public LogisticaController(LogisticaService logistica, IdempotenciaService idempotencia)
    {
        this.logistica = logistica;
        this.idempotencia = idempotencia;
    }

    /// <summary>
    /// Aprueba el pedido reservando todos sus renglones, o ninguno. Admite
    /// <c>Idempotency-Key</c> según D005: un reintento por conexión inestable
    /// devuelve la aprobación ya hecha en lugar de intentar reservar dos veces.
    /// </summary>
    [HttpPost("{idPedido:int}/aprobacion")]
    public async Task<IActionResult> Aprobar(
        int idPedido,
        AprobacionPedidoRequest request,
        [FromHeader(Name = EncabezadoIdempotencia)] string? clave,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        if (ObtenerUsuario() is not { } idUsuario)
        {
            return Problema(ErroresLogistica.DatosInvalidos, "La sesión no identifica al usuario.");
        }

        var solicitud = new SolicitudAprobacion(request.IdDeposito);

        if (string.IsNullOrWhiteSpace(clave))
        {
            return Responder(await logistica.AprobarAsync(
                idPedido, solicitud, idUsuario, cancellationToken));
        }

        var resultado = await idempotencia.EjecutarAsync(
            clave,
            idUsuario,
            $"logistica.aprobar:{idPedido}",
            request,
            async () =>
            {
                var (aprobacion, faltantes) = await logistica.AprobarAsync(
                    idPedido, solicitud, idUsuario, cancellationToken);

                return aprobacion.EsExito
                    ? (StatusCodes.Status200OK,
                       JsonSerializer.Serialize(
                           aprobacion.Valor, IdempotenciaService.OpcionesRespuesta))
                    : (EstadoDe(aprobacion.Codigo!),
                       JsonSerializer.Serialize(
                           Problema(aprobacion.Codigo!, aprobacion.Mensaje!, faltantes),
                           IdempotenciaService.OpcionesRespuesta));
            },
            cancellationToken);

        return resultado.Estado switch
        {
            EstadoIdempotencia.Conflicto => Problema(
                ErroresLogistica.DatosInvalidos,
                "La clave de idempotencia ya se usó con otro cuerpo.",
                StatusCodes.Status409Conflict),
            EstadoIdempotencia.EnCurso => Problema(
                ErroresLogistica.DatosInvalidos,
                "La aprobación con esa clave está en curso.",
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
    /// Emite una propuesta reducida cuando no alcanza el stock. Ofrece la
    /// cantidad más grande que sea válida por renglón y reserva lo ofrecido por
    /// 24 horas, para que nadie se lleve mientras el cliente decide.
    /// </summary>
    [HttpPost("{idPedido:int}/propuesta")]
    public async Task<ActionResult<Propuesta>> Proponer(
        int idPedido,
        PropuestaRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        if (ObtenerUsuario() is not { } idUsuario)
        {
            return Problema(ErroresLogistica.DatosInvalidos, "La sesión no identifica al usuario.");
        }

        var resultado = await logistica.ProponerAsync(
            idPedido,
            new SolicitudAprobacion(request.IdDeposito),
            idUsuario,
            request.Reducciones,
            cancellationToken);

        return resultado.EsExito
            ? Ok(resultado.Valor)
            : Problema(resultado.Codigo!, resultado.Mensaje!);
    }

    /// <summary>Propuesta vigente del pedido, si la hay.</summary>
    [HttpGet("{idPedido:int}/propuesta")]
    public async Task<ActionResult<Propuesta>> ObtenerPropuesta(
        int idPedido,
        CancellationToken cancellationToken)
    {
        var propuesta = await logistica.ObtenerPropuestaAsync(idPedido, cancellationToken);
        return propuesta is null
            ? Problema(ErroresLogistica.NoEncontrado, "El pedido no tiene una propuesta vigente.")
            : Ok(propuesta);
    }

    /// <summary>
    /// Arranca la preparación. En esta entrega es una transición: lo que se
    /// separa físicamente se registra en la tercera.
    /// </summary>
    [HttpPost("{idPedido:int}/preparacion")]
    public async Task<IActionResult> IniciarPreparacion(int idPedido, CancellationToken cancellationToken)
    {
        return ObtenerUsuario() is not { } idUsuario
            ? Problema(ErroresLogistica.DatosInvalidos, "La sesión no identifica al usuario.")
            : Traducir(await logistica.IniciarPreparacionAsync(idPedido, idUsuario, cancellationToken));
    }

    [HttpPost("{idPedido:int}/preparacion/confirmacion")]
    public async Task<IActionResult> ConfirmarPreparacion(int idPedido, CancellationToken cancellationToken)
    {
        return ObtenerUsuario() is not { } idUsuario
            ? Problema(ErroresLogistica.DatosInvalidos, "La sesión no identifica al usuario.")
            : Traducir(await logistica.ConfirmarPreparacionAsync(idPedido, idUsuario, cancellationToken));
    }

    /// <summary>
    /// Despacha el pedido preparado. Genera los egresos y consume las reservas en
    /// una sola transacción, y no se puede despachar dos veces.
    /// </summary>
    [HttpPost("{idPedido:int}/despacho")]
    public async Task<ActionResult<PedidoDespachado>> Despachar(
        int idPedido,
        CancellationToken cancellationToken)
    {
        if (ObtenerUsuario() is not { } idUsuario)
        {
            return Problema(ErroresLogistica.DatosInvalidos, "La sesión no identifica al usuario.");
        }

        var resultado = await logistica.DespacharAsync(idPedido, idUsuario, cancellationToken);
        return resultado.EsExito
            ? Ok(resultado.Valor)
            : Problema(resultado.Codigo!, resultado.Mensaje!);
    }

    /// <summary>
    /// Cancela un pedido del ciclo logístico liberando sus reservas. La
    /// existencia física no cambia: liberar es dejar de prometer, no devolver.
    /// </summary>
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

        if (ObtenerUsuario() is not { } idUsuario)
        {
            return Problema(ErroresLogistica.DatosInvalidos, "La sesión no identifica al usuario.");
        }

        var resultado = await logistica.CancelarAsync(
            idPedido, request.Motivo, idUsuario, cancellationToken);

        return resultado.EsExito
            ? NoContent()
            : Problema(resultado.Codigo!, resultado.Mensaje!);
    }

    private IActionResult Traducir(Resultado<int> resultado)
    {
        return resultado.EsExito
            ? NoContent()
            : Problema(resultado.Codigo!, resultado.Mensaje!);
    }

    private IActionResult Responder(
        (Resultado<PedidoAprobado> Resultado, IReadOnlyList<FaltanteStock> Faltantes) respuesta)
    {
        var (resultado, faltantes) = respuesta;
        if (resultado.EsExito)
        {
            return Ok(resultado.Valor);
        }

        var estado = EstadoDe(resultado.Codigo!);
        return new ObjectResult(Problema(resultado.Codigo!, resultado.Mensaje!, faltantes))
        {
            StatusCode = estado
        };
    }

    /// <summary>
    /// El detalle de faltantes viaja dentro del problema. Un mensaje que dice
    /// "no alcanza el stock" sin decir de qué ni por cuánto obliga a quien
    /// aprueba a ir a buscarlo producto por producto.
    /// </summary>
    private static ProblemDetails Problema(
        string codigo,
        string mensaje,
        IReadOnlyList<FaltanteStock> faltantes)
    {
        var problema = new ProblemDetails
        {
            Status = EstadoDe(codigo),
            Title = mensaje,
            Type = codigo
        };

        if (faltantes.Count > 0)
        {
            problema.Extensions["faltantes"] = faltantes;
        }

        return problema;
    }

    private static int EstadoDe(string codigo)
    {
        return codigo switch
        {
            ErroresLogistica.NoEncontrado => StatusCodes.Status404NotFound,
            ErroresLogistica.FueraDeAlcance => StatusCodes.Status403Forbidden,
            ErroresLogistica.TransicionInvalida => StatusCodes.Status409Conflict,
            // Falta de stock es un conflicto con el estado del depósito, no un
            // dato mal formado: el mismo pedido se aprueba solo si alguien repone
            // o libera mercadería.
            ErroresLogistica.StockInsuficiente => StatusCodes.Status409Conflict,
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

    private int? ObtenerUsuario()
    {
        var identificador = User.FindFirstValue(JwtRegisteredClaimNames.Sub);
        return int.TryParse(identificador, out var idUsuario) && idUsuario > 0 ? idUsuario : null;
    }
}
