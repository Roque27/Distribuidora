using Distribuidora.Backend.Catalogo;
using Microsoft.AspNetCore.Mvc;

namespace Distribuidora.Backend.Controllers;

public abstract class CatalogoControllerBase : ControllerBase
{
    protected ObjectResult Problema(string codigo, string mensaje)
    {
        var estado = codigo switch
        {
            ErroresCatalogo.NoEncontrado => StatusCodes.Status404NotFound,
            ErroresCatalogo.CodigoDuplicado => StatusCodes.Status409Conflict,
            ErroresCatalogo.SkuDuplicado => StatusCodes.Status409Conflict,
            ErroresCatalogo.CodigoBarrasDuplicado => StatusCodes.Status409Conflict,
            ErroresCatalogo.TransicionInvalida => StatusCodes.Status409Conflict,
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
}
