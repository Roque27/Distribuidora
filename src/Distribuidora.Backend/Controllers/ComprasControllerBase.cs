using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Distribuidora.Backend.Catalogo;
using Distribuidora.Backend.Compras;
using Microsoft.AspNetCore.Mvc;

namespace Distribuidora.Backend.Controllers;

public abstract class ComprasControllerBase : ControllerBase
{
    protected static int EstadoDe(string codigo)
    {
        return codigo switch
        {
            ErroresCompras.NoEncontrado => StatusCodes.Status404NotFound,
            ErroresCompras.FueraDeAlcance => StatusCodes.Status403Forbidden,
            ErroresCompras.CodigoDuplicado => StatusCodes.Status409Conflict,
            ErroresCompras.IdentificacionDuplicada => StatusCodes.Status409Conflict,
            ErroresCompras.TransicionInvalida => StatusCodes.Status409Conflict,
            ErroresCompras.SobreEntrega => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status422UnprocessableEntity
        };
    }

    protected ObjectResult Problema(string codigo, string mensaje)
    {
        return Problema(codigo, mensaje, EstadoDe(codigo));
    }

    protected ObjectResult Problema(string codigo, string mensaje, int estado)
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

    protected ActionResult<T> Responder<T>(Resultado<T> resultado)
    {
        return resultado.EsExito
            ? Ok(resultado.Valor)
            : Problema(resultado.Codigo!, resultado.Mensaje!);
    }

    protected IActionResult Responder(Resultado resultado)
    {
        return resultado.EsExito
            ? NoContent()
            : Problema(resultado.Codigo!, resultado.Mensaje!);
    }

    protected int? ObtenerUsuario()
    {
        var identificador = User.FindFirstValue(JwtRegisteredClaimNames.Sub);
        return int.TryParse(identificador, out var idUsuario) && idUsuario > 0 ? idUsuario : null;
    }
}
