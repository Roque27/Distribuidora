using Distribuidora.Backend.Authorization;
using Distribuidora.Backend.Logistica;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;

namespace Distribuidora.Backend.Controllers;

/// <summary>
/// Respuesta a una propuesta de ajuste.
///
/// **Va aparte del controlador de logística a propósito.** Emitir una propuesta
/// es una decisión de administración; responderla es del creador del pedido, que
/// puede ser un vendedor o un preventista. Con una sola política, o administración
/// no podría emitir o el creador no podría responder.
///
/// Quién es el creador lo comprueba el servicio, no la política: un vendedor tiene
/// esta política para sus propios pedidos, no para los de otro.
/// </summary>
[ApiController]
[Route("api/logistica/pedidos")]
[Authorize(Policy = AuthorizationPolicies.PedidosTomar)]
public sealed class PropuestasController : ControllerBase
{
    private readonly LogisticaService logistica;

    public PropuestasController(LogisticaService logistica)
    {
        this.logistica = logistica;
    }

    [HttpPost("{idPedido:int}/propuesta/aceptacion")]
    public async Task<IActionResult> Aceptar(int idPedido, CancellationToken cancellationToken)
    {
        return ObtenerUsuario() is not { } idUsuario
            ? Problema(ErroresLogistica.DatosInvalidos, "La sesión no identifica al usuario.")
            : Responder(await logistica.AceptarPropuestaAsync(idPedido, idUsuario, cancellationToken));
    }

    [HttpPost("{idPedido:int}/propuesta/rechazo")]
    public async Task<IActionResult> Rechazar(
        int idPedido,
        CancelacionRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        return ObtenerUsuario() is not { } idUsuario
            ? Problema(ErroresLogistica.DatosInvalidos, "La sesión no identifica al usuario.")
            : Responder(await logistica.RechazarPropuestaAsync(
                idPedido, request.Motivo, idUsuario, cancellationToken));
    }

    private IActionResult Responder(Catalogo.Resultado resultado)
    {
        return resultado.EsExito
            ? NoContent()
            : Problema(resultado.Codigo!, resultado.Mensaje!);
    }

    private ObjectResult Problema(string codigo, string mensaje)
    {
        var estado = codigo switch
        {
            ErroresLogistica.NoEncontrado => StatusCodes.Status404NotFound,
            ErroresLogistica.FueraDeAlcance => StatusCodes.Status403Forbidden,
            ErroresLogistica.TransicionInvalida => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status422UnprocessableEntity
        };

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
