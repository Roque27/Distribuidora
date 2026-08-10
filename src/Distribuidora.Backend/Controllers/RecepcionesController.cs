using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Distribuidora.Backend.Authorization;
using Distribuidora.Backend.Compras;
using Distribuidora.Backend.Inventario;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Distribuidora.Backend.Controllers;

public sealed class RenglonRecepcionRequest
{
    public int? IdOrdenRenglon { get; init; }

    public int IdProducto { get; init; }

    public int IdPresentacion { get; init; }

    public decimal CantidadRecibida { get; init; }

    public decimal CantidadRechazada { get; init; }

    public decimal? CostoUnitarioReal { get; init; }

    [StringLength(300)]
    public string? MotivoDiferencia { get; init; }

    public SolicitudRenglonRecepcion ASolicitud()
    {
        return new SolicitudRenglonRecepcion(
            IdOrdenRenglon,
            IdProducto,
            IdPresentacion,
            CantidadRecibida,
            CantidadRechazada,
            CostoUnitarioReal,
            MotivoDiferencia);
    }
}

public sealed class RecepcionRequest
{
    public int? IdOrden { get; init; }

    public int? IdProveedor { get; init; }

    [Range(1, int.MaxValue)]
    public int IdDeposito { get; init; }

    [StringLength(50)]
    public string? NumeroRemito { get; init; }

    public DateOnly? FechaRemito { get; init; }

    public bool EsDirecta { get; init; }

    [StringLength(300)]
    public string? Motivo { get; init; }

    /// <summary>
    /// Se acorta respecto de la columna porque el movimiento de inventario
    /// antepone el número de orden a esta observación.
    /// </summary>
    [StringLength(400)]
    public string? Observacion { get; init; }

    public int? IdRecepcionOrigen { get; init; }

    [Required]
    [MinLength(1)]
    public IReadOnlyList<RenglonRecepcionRequest> Renglones { get; init; } =
        Array.Empty<RenglonRecepcionRequest>();

    public SolicitudRecepcion ASolicitud()
    {
        return new SolicitudRecepcion(
            IdOrden,
            IdProveedor,
            IdDeposito,
            NumeroRemito,
            FechaRemito,
            EsDirecta,
            Motivo,
            Observacion,
            Renglones.Select(r => r.ASolicitud()).ToArray())
        {
            IdRecepcionOrigen = IdRecepcionOrigen
        };
    }
}

[ApiController]
[Route("api/compras/recepciones")]
[Authorize(Policy = AuthorizationPolicies.ComprasOperar)]
public sealed class RecepcionesController : ComprasControllerBase
{
    private const string EncabezadoIdempotencia = "Idempotency-Key";
    private const string Operacion = "compras.recepcion";

    private readonly RecepcionService recepciones;
    private readonly IdempotenciaService idempotencia;
    private readonly IAuthorizationService autorizacion;

    public RecepcionesController(
        RecepcionService recepciones,
        IdempotenciaService idempotencia,
        IAuthorizationService autorizacion)
    {
        this.recepciones = recepciones;
        this.idempotencia = idempotencia;
        this.autorizacion = autorizacion;
    }

    [HttpGet("{idRecepcion:int}")]
    public async Task<ActionResult<Recepcion>> Obtener(int idRecepcion, CancellationToken cancellationToken)
    {
        var recepcion = await recepciones.ObtenerAsync(idRecepcion, cancellationToken);
        return recepcion is null
            ? Problema(ErroresCompras.NoEncontrado, "La recepción no existe.")
            : Ok(recepcion);
    }

    /// <summary>
    /// Confirma la recepción. La clave de idempotencia es opcional pero la
    /// historia la pide para la recepción directa: sin ella un reintento del
    /// cliente duplicaría los ingresos.
    /// </summary>
    [HttpPost]
    public async Task<IActionResult> Confirmar(RecepcionRequest request, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        if (ObtenerUsuario() is not { } idUsuario)
        {
            return Unauthorized();
        }

        // La excepción se evalúa como política, no como lista de roles: cuando
        // exista un rol de compras alcanza con asignársela.
        var excepcion = await autorizacion.AuthorizeAsync(
            User, null, AuthorizationPolicies.ComprasExcepcion);

        var clave = Request.Headers[EncabezadoIdempotencia].ToString();
        if (string.IsNullOrWhiteSpace(clave))
        {
            return Traducir(await recepciones.ConfirmarAsync(
                request.ASolicitud(), idUsuario, excepcion.Succeeded, cancellationToken));
        }

        if (clave.Length > 100)
        {
            return Problema(
                ErroresCompras.DatosInvalidos,
                "La clave de idempotencia no puede superar los 100 caracteres.",
                StatusCodes.Status400BadRequest);
        }

        var resultado = await idempotencia.EjecutarAsync(
            clave,
            idUsuario,
            Operacion,
            request,
            async () =>
            {
                var interno = await recepciones.ConfirmarAsync(
                    request.ASolicitud(), idUsuario, excepcion.Succeeded, cancellationToken);

                return interno.EsExito
                    ? (StatusCodes.Status200OK,
                       JsonSerializer.Serialize(interno.Valor, IdempotenciaService.OpcionesRespuesta))
                    : (EstadoDe(interno.Codigo!),
                       JsonSerializer.Serialize(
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
                "Una recepción con esa clave todavía está en curso.",
                StatusCodes.Status409Conflict),
            _ => new ContentResult
            {
                StatusCode = resultado.EstadoHttp,
                Content = resultado.Respuesta,
                ContentType = "application/json"
            }
        };
    }

    private IActionResult Traducir(Catalogo.Resultado<RecepcionConfirmada> resultado)
    {
        return resultado.EsExito
            ? Ok(resultado.Valor)
            : Problema(resultado.Codigo!, resultado.Mensaje!);
    }
}
