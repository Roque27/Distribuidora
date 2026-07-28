using Distribuidora.Backend.Identity;
using Microsoft.AspNetCore.Authorization;

namespace Distribuidora.Backend.Authorization;

public static class AuthorizationPolicies
{
    public const string AdministracionInterna = "AdministracionInterna";
    public const string ConsultaDirectiva = "ConsultaDirectiva";
    public const string OperacionComercial = "OperacionComercial";
    public const string OperacionReparto = "OperacionReparto";
    public const string PortalCliente = "PortalCliente";

    public static void Configure(AuthorizationOptions options)
    {
        options.FallbackPolicy = new AuthorizationPolicyBuilder()
            .RequireAuthenticatedUser()
            .Build();

        options.AddPolicy(AdministracionInterna, policy => policy.RequireRole(
            RoleCodes.Administrador,
            RoleCodes.Administracion));

        options.AddPolicy(ConsultaDirectiva, policy => policy.RequireRole(
            RoleCodes.Administrador,
            RoleCodes.Directivo));

        options.AddPolicy(OperacionComercial, policy => policy.RequireRole(
            RoleCodes.Administrador,
            RoleCodes.Administracion,
            RoleCodes.Vendedor));

        options.AddPolicy(OperacionReparto, policy => policy.RequireRole(
            RoleCodes.Administrador,
            RoleCodes.Repartidor));

        options.AddPolicy(PortalCliente, policy => policy.RequireRole(RoleCodes.Cliente));
    }
}