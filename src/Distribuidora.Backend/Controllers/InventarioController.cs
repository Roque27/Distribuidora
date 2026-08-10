using System.ComponentModel.DataAnnotations;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text.Json;
using Distribuidora.Backend.Authorization;
using Distribuidora.Backend.Catalogo;
using Distribuidora.Backend.Inventario;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Distribuidora.Backend.Controllers;

public class OperacionInventarioRequest
{
    [Range(1, int.MaxValue)]
    public int IdProducto { get; init; }

    [Range(1, int.MaxValue)]
    public int IdDeposito { get; init; }

    public decimal Cantidad { get; init; }

    public int? IdPresentacion { get; init; }

    public int? IdMotivoAjuste { get; init; }

    [StringLength(500)]
    public string? Observacion { get; init; }

    public DateTimeOffset? FechaDocumento { get; init; }

    public SolicitudOperacion ASolicitud()
    {
        return new SolicitudOperacion(
            IdProducto,
            IdDeposito,
            Cantidad,
            IdPresentacion,
            IdMotivoAjuste,
            Observacion,
            FechaDocumento);
    }
}

public sealed class TransferenciaRequest : OperacionInventarioRequest
{
    [Range(1, int.MaxValue)]
    public int IdDepositoDestino { get; init; }
}

public sealed class AperturaRequest : OperacionInventarioRequest
{
    public long? IdContenedor { get; init; }
}

[ApiController]
[Route("api/inventario")]
public sealed class InventarioController : ControllerBase
{
    private const string EncabezadoIdempotencia = "Idempotency-Key";

    private readonly InventarioService inventario;
    private readonly IdempotenciaService idempotencia;

    public InventarioController(InventarioService inventario, IdempotenciaService idempotencia)
    {
        this.inventario = inventario;
        this.idempotencia = idempotencia;
    }

    [Authorize(Policy = AuthorizationPolicies.InventarioConsultar)]
    [HttpGet("existencias")]
    public async Task<ActionResult<IReadOnlyList<Existencia>>> Existencias(
        [FromQuery] int? idDeposito,
        [FromQuery] int? idProducto,
        CancellationToken cancellationToken)
    {
        return Ok(await inventario.ListarExistenciasAsync(idDeposito, idProducto, cancellationToken));
    }

    [Authorize(Policy = AuthorizationPolicies.InventarioConsultar)]
    [HttpGet("movimientos")]
    public async Task<ActionResult<IReadOnlyList<Movimiento>>> Movimientos(
        [FromQuery] int idProducto,
        [FromQuery] int? idDeposito,
        [FromQuery] int limite = 100,
        CancellationToken cancellationToken = default)
    {
        return Ok(await inventario.ListarMovimientosAsync(idProducto, idDeposito, limite, cancellationToken));
    }

    [Authorize(Policy = AuthorizationPolicies.InventarioOperar)]
    [HttpPost("ingresos")]
    public Task<IActionResult> Ingresar(OperacionInventarioRequest request, CancellationToken cancellationToken)
    {
        return EjecutarAsync(
            "inventario.ingreso",
            request,
            idUsuario => inventario.IngresarAsync(request.ASolicitud(), idUsuario, cancellationToken),
            cancellationToken);
    }

    [Authorize(Policy = AuthorizationPolicies.InventarioOperar)]
    [HttpPost("egresos")]
    public Task<IActionResult> Egresar(OperacionInventarioRequest request, CancellationToken cancellationToken)
    {
        return EjecutarAsync(
            "inventario.egreso",
            request,
            idUsuario => inventario.EgresarAsync(request.ASolicitud(), idUsuario, cancellationToken),
            cancellationToken);
    }

    [Authorize(Policy = AuthorizationPolicies.InventarioAjustar)]
    [HttpPost("ajustes")]
    public Task<IActionResult> Ajustar(OperacionInventarioRequest request, CancellationToken cancellationToken)
    {
        return EjecutarAsync(
            "inventario.ajuste",
            request,
            idUsuario => inventario.AjustarAsync(request.ASolicitud(), idUsuario, cancellationToken),
            cancellationToken);
    }

    [Authorize(Policy = AuthorizationPolicies.InventarioConsultar)]
    [HttpGet("composicion")]
    public async Task<ActionResult<ComposicionFisica>> Composicion(
        [FromQuery] int idProducto,
        [FromQuery] int idDeposito,
        CancellationToken cancellationToken)
    {
        var composicion = await inventario.ObtenerComposicionAsync(idProducto, idDeposito, cancellationToken);
        return composicion is null
            ? Problema(ErroresInventario.NoEncontrado, "El producto no existe.", StatusCodes.Status404NotFound)
            : Ok(composicion);
    }

    [Authorize(Policy = AuthorizationPolicies.InventarioOperar)]
    [HttpPost("aperturas/empaques")]
    public async Task<IActionResult> AbrirEmpaque(AperturaRequest request, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        if (ObtenerUsuario() is not { } idUsuario)
        {
            return Unauthorized();
        }

        return Traducir(await inventario.AbrirEmpaqueAsync(
            new SolicitudApertura(
                request.IdProducto, request.IdDeposito, request.IdPresentacion ?? 0,
                request.Cantidad, null, request.Observacion),
            idUsuario,
            cancellationToken));
    }

    [Authorize(Policy = AuthorizationPolicies.InventarioOperar)]
    [HttpPost("aperturas/contenedores")]
    public async Task<IActionResult> AbrirContenedor(AperturaRequest request, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        if (ObtenerUsuario() is not { } idUsuario)
        {
            return Unauthorized();
        }

        return Traducir(await inventario.AbrirContenedorAsync(
            new SolicitudApertura(
                request.IdProducto, request.IdDeposito, 0,
                request.Cantidad, request.IdContenedor, request.Observacion),
            idUsuario,
            cancellationToken));
    }

    [Authorize(Policy = AuthorizationPolicies.InventarioOperar)]
    [HttpPost("transferencias")]
    public Task<IActionResult> Transferir(TransferenciaRequest request, CancellationToken cancellationToken)
    {
        return EjecutarAsync(
            "inventario.transferencia",
            request,
            idUsuario => inventario.TransferirAsync(
                request.ASolicitud(),
                request.IdDepositoDestino,
                idUsuario,
                cancellationToken),
            cancellationToken);
    }

    /// <summary>
    /// Envuelve la operación con la idempotencia de la decisión D005. El
    /// encabezado es opcional: sin él la operación se ejecuta normalmente, y el
    /// cliente asume el riesgo de duplicar ante un reintento.
    /// </summary>
    private async Task<IActionResult> EjecutarAsync(
        string operacion,
        OperacionInventarioRequest request,
        Func<int, Task<Resultado<ResultadoMovimiento>>> accion,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        if (ObtenerUsuario() is not { } idUsuario)
        {
            return Unauthorized(new ProblemDetails
            {
                Status = StatusCodes.Status401Unauthorized,
                Title = "El token no contiene una identidad de usuario válida."
            });
        }

        var clave = Request.Headers[EncabezadoIdempotencia].ToString();
        if (string.IsNullOrWhiteSpace(clave))
        {
            return Traducir(await accion(idUsuario));
        }

        if (clave.Length > 100)
        {
            return Problema(
                ErroresInventario.DatosInvalidos,
                "La clave de idempotencia no puede superar los 100 caracteres.",
                StatusCodes.Status400BadRequest);
        }

        var resultado = await idempotencia.EjecutarAsync(
            clave,
            idUsuario,
            operacion,
            request,
            async () =>
            {
                var interno = await accion(idUsuario);
                return interno.EsExito
                    ? (StatusCodes.Status200OK,
                       JsonSerializer.Serialize(interno.Valor, IdempotenciaService.OpcionesRespuesta))
                    : (EstadoDe(interno.Codigo!), JsonSerializer.Serialize(
                        new { error = interno.Codigo, mensaje = interno.Mensaje },
                        IdempotenciaService.OpcionesRespuesta));
            },
            cancellationToken);

        return resultado.Estado switch
        {
            EstadoIdempotencia.Conflicto => Problema(
                "idempotencia_conflicto",
                "Esa clave de idempotencia ya se usó con otro contenido.",
                StatusCodes.Status409Conflict),
            EstadoIdempotencia.EnCurso => Problema(
                "idempotencia_en_curso",
                "Una operación con esa clave todavía está en curso.",
                StatusCodes.Status409Conflict),
            _ => new ContentResult
            {
                StatusCode = resultado.EstadoHttp,
                Content = resultado.Respuesta,
                ContentType = "application/json"
            }
        };
    }

    private int? ObtenerUsuario()
    {
        var identificador = User.FindFirstValue(JwtRegisteredClaimNames.Sub);
        return int.TryParse(identificador, out var idUsuario) && idUsuario > 0 ? idUsuario : null;
    }

    private IActionResult Traducir(Resultado<ResultadoMovimiento> resultado)
    {
        return resultado.EsExito
            ? Ok(resultado.Valor)
            : Problema(resultado.Codigo!, resultado.Mensaje!, EstadoDe(resultado.Codigo!));
    }

    private static int EstadoDe(string codigo)
    {
        return codigo switch
        {
            ErroresInventario.NoEncontrado => StatusCodes.Status404NotFound,
            ErroresInventario.FueraDeAlcance => StatusCodes.Status403Forbidden,
            ErroresInventario.CodigoDuplicado => StatusCodes.Status409Conflict,
            ErroresInventario.StockInsuficiente => StatusCodes.Status409Conflict,
            ErroresInventario.ComposicionInsuficiente => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status422UnprocessableEntity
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
}
