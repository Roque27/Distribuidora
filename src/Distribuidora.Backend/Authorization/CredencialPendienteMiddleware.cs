using Distribuidora.Backend.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Distribuidora.Backend.Authorization;

/// <summary>
/// Marca un endpoint que un usuario con credencial temporal sin cambiar todavía
/// puede consumir: el propio cambio de password, el cierre de sesión y lo mínimo
/// que un frontend necesita para saber a quién le está pidiendo el cambio.
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = false)]
public sealed class PermiteCredencialPendienteAttribute : Attribute;

/// <summary>
/// Bloquea todo endpoint hasta que el usuario cambia su password temporal.
///
/// Es middleware y no un requisito de política a propósito. Un requisito solo
/// alcanza a las políticas que lo incluyen, y en esta aplicación casi todo
/// endpoint declara <c>[Authorize(Policy = ...)]</c>, que **no** pasa por la
/// política de respaldo. Habría que agregar el requisito a cada política, una
/// por una, y la próxima que alguien escriba nacería sin él. Acá lo nuevo nace
/// cerrado y lo que se exime se exime a propósito.
/// </summary>
public sealed class CredencialPendienteMiddleware
{
    private readonly RequestDelegate next;

    public CredencialPendienteMiddleware(RequestDelegate next)
    {
        this.next = next;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        if (context.User.Identity?.IsAuthenticated != true
            || !context.User.HasClaim(claim => claim.Type == AccessTokenService.CredencialPendiente))
        {
            await next(context);
            return;
        }

        var endpoint = context.GetEndpoint();
        if (endpoint?.Metadata.GetMetadata<PermiteCredencialPendienteAttribute>() is not null)
        {
            await next(context);
            return;
        }

        // 403 y no 401: la credencial es válida y la sesión existe. Un 401 haría
        // que el cliente intente renovar el token, y la renovación devolvería
        // otro token con el mismo claim, en un ciclo que no termina.
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        await context.Response.WriteAsJsonAsync(new ProblemDetails
        {
            Status = StatusCodes.Status403Forbidden,
            Title = "Tenés que cambiar tu password antes de operar.",
            Type = "credencial_pendiente"
        });
    }
}
