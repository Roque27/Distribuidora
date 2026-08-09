using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Distribuidora.Backend.Catalogo;
using Distribuidora.Backend.Precios;
using Microsoft.AspNetCore.Mvc;

namespace Distribuidora.Backend.Controllers;

public abstract class PreciosControllerBase : ControllerBase
{
    protected static int EstadoDe(string codigo)
    {
        return codigo switch
        {
            ErroresPrecios.NoEncontrado => StatusCodes.Status404NotFound,
            // Que un producto no se cotice no es un error del pedido: es la
            // respuesta. Se devuelve 404 para que el cliente distinga "todavia
            // no tiene precio" de "pediste algo mal formado".
            ErroresPrecios.SinPrecio => StatusCodes.Status404NotFound,
            ErroresPrecios.ProductoExcluido => StatusCodes.Status404NotFound,
            ErroresPrecios.CodigoDuplicado => StatusCodes.Status409Conflict,
            ErroresPrecios.VigenciaSolapada => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status422UnprocessableEntity
        };
    }

    protected ObjectResult Problema(string codigo, string mensaje)
    {
        var estado = EstadoDe(codigo);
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
