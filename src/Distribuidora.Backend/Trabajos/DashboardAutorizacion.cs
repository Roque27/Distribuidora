using Distribuidora.Backend.Authorization;
using Hangfire.Dashboard;
using Microsoft.AspNetCore.Authorization;

namespace Distribuidora.Backend.Trabajos;

/// <summary>
/// El tablero de Hangfire trae su propio filtro, que por omisión deja pasar a
/// cualquiera en local. D010 lo prohíbe: si el tablero se expone, exige la
/// política de administración interna, la misma que gobierna el resto de la
/// administración.
/// </summary>
public sealed class DashboardAutorizacion : IDashboardAuthorizationFilter
{
    public bool Authorize(DashboardContext context)
    {
        var httpContext = context.GetHttpContext();
        if (httpContext.User?.Identity?.IsAuthenticated != true)
        {
            return false;
        }

        // El contrato de Hangfire es síncrono. Bloquear acá es aceptable porque
        // la evaluación de la política no toca la base: resuelve roles del
        // claim principal ya materializado.
        var autorizacion = httpContext.RequestServices
            .GetRequiredService<IAuthorizationService>();

        return autorizacion
            .AuthorizeAsync(httpContext.User, AuthorizationPolicies.AdministracionInterna)
            .GetAwaiter()
            .GetResult()
            .Succeeded;
    }
}
