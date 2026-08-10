using System.Security.Claims;
using Distribuidora.Backend.Authorization;
using Distribuidora.Backend.Extensions;
using Distribuidora.Backend.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Distribuidora.Backend.Tests;

public sealed class AuthorizationPolicyTests
{
    public static IEnumerable<object[]> RolePolicyMatrix()
    {
        var allowedRolesByPolicy = new Dictionary<string, IReadOnlyCollection<string>>
        {
            [AuthorizationPolicies.AdministracionInterna] = new[]
            {
                RoleCodes.Administrador,
                RoleCodes.Administracion
            },
            [AuthorizationPolicies.ConsultaDirectiva] = new[]
            {
                RoleCodes.Administrador,
                RoleCodes.Directivo
            },
            [AuthorizationPolicies.OperacionComercial] = new[]
            {
                RoleCodes.Administrador,
                RoleCodes.Administracion,
                RoleCodes.Vendedor
            },
            [AuthorizationPolicies.OperacionReparto] = new[]
            {
                RoleCodes.Administrador,
                RoleCodes.Repartidor
            },
            [AuthorizationPolicies.PortalCliente] = new[]
            {
                RoleCodes.Cliente
            },
            [AuthorizationPolicies.PortalPreventista] = new[]
            {
                RoleCodes.Preventista
            },
            [AuthorizationPolicies.CatalogoAdministrar] = new[]
            {
                RoleCodes.Administrador,
                RoleCodes.Administracion
            },
            [AuthorizationPolicies.CatalogoConsultar] = new[]
            {
                RoleCodes.Administrador,
                RoleCodes.Directivo,
                RoleCodes.Administracion,
                RoleCodes.Vendedor
            },
            [AuthorizationPolicies.InventarioConsultar] = new[]
            {
                RoleCodes.Administrador,
                RoleCodes.Directivo,
                RoleCodes.Administracion
            },
            [AuthorizationPolicies.InventarioOperar] = new[]
            {
                RoleCodes.Administrador,
                RoleCodes.Administracion
            },
            [AuthorizationPolicies.InventarioAjustar] = new[]
            {
                RoleCodes.Administrador,
                RoleCodes.Administracion
            },
            [AuthorizationPolicies.ComprasOperar] = new[]
            {
                RoleCodes.Administrador,
                RoleCodes.Administracion
            },
            [AuthorizationPolicies.ComprasExcepcion] = new[]
            {
                RoleCodes.Administrador,
                RoleCodes.Administracion
            },
            [AuthorizationPolicies.PreciosAdministrar] = new[]
            {
                RoleCodes.Administrador,
                RoleCodes.Administracion
            },
            [AuthorizationPolicies.UsuariosAdministrar] = new[]
            {
                RoleCodes.Administrador,
                RoleCodes.Administracion
            },
            [AuthorizationPolicies.ClientesAdministrar] = new[]
            {
                RoleCodes.Administrador,
                RoleCodes.Administracion
            },
            // El preventista toma pedidos por su cartera igual que el vendedor de
            // calle: cambia desde dónde trabaja, no qué puede hacer. La cartera lo
            // acota dentro del servicio, no acá.
            [AuthorizationPolicies.PedidosTomar] = new[]
            {
                RoleCodes.Administrador,
                RoleCodes.Administracion,
                RoleCodes.Vendedor,
                RoleCodes.Preventista
            },
            // Aprobar es más estrecho que tomar: compromete mercadería real y se
            // la quita a cualquier otro pedido. Un vendedor carga el pedido pero
            // no decide a quién se le saca el stock.
            [AuthorizationPolicies.PedidosAprobar] = new[]
            {
                RoleCodes.Administrador,
                RoleCodes.Administracion
            }
        };

        foreach (var role in RoleCodes.All)
        {
            foreach (var policy in allowedRolesByPolicy)
            {
                yield return new object[]
                {
                    role,
                    policy.Key,
                    policy.Value.Contains(role, StringComparer.Ordinal)
                };
            }
        }
    }

    [Theory]
    [MemberData(nameof(RolePolicyMatrix))]
    public async Task PolicyMatrixAllowsOnlyConfiguredRoles(
        string role,
        string policyName,
        bool expectedSuccess)
    {
        using var provider = CreateProvider();
        var authorizationService = provider.GetRequiredService<IAuthorizationService>();
        var principal = CreatePrincipal(role);

        var result = await authorizationService.AuthorizeAsync(principal, null, policyName);

        Assert.Equal(expectedSuccess, result.Succeeded);
    }

    [Fact]
    public async Task FallbackPolicyRequiresAnAuthenticatedUser()
    {
        using var provider = CreateProvider();
        var policyProvider = provider.GetRequiredService<IAuthorizationPolicyProvider>();
        var fallbackPolicy = await policyProvider.GetFallbackPolicyAsync();

        Assert.NotNull(fallbackPolicy);
        Assert.Contains(
            fallbackPolicy.Requirements,
            requirement => requirement is DenyAnonymousAuthorizationRequirement);
    }

    [Fact]
    public async Task UnknownRoleCannotSatisfyAnyFunctionalPolicy()
    {
        using var provider = CreateProvider();
        var authorizationService = provider.GetRequiredService<IAuthorizationService>();
        var principal = CreatePrincipal("ROL_DESCONOCIDO");

        var result = await authorizationService.AuthorizeAsync(
            principal,
            null,
            AuthorizationPolicies.OperacionComercial);

        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task MissingRoleCannotSatisfyAnyFunctionalPolicy()
    {
        using var provider = CreateProvider();
        var authorizationService = provider.GetRequiredService<IAuthorizationService>();
        var principal = new ClaimsPrincipal(new ClaimsIdentity("test"));

        var result = await authorizationService.AuthorizeAsync(
            principal,
            null,
            AuthorizationPolicies.PortalCliente);

        Assert.False(result.Succeeded);
    }

    private static ServiceProvider CreateProvider()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDistribuidoraAuthorization();
        return services.BuildServiceProvider();
    }

    private static ClaimsPrincipal CreatePrincipal(string role)
    {
        var identity = new ClaimsIdentity(
            new[] { new Claim("role", role) },
            "test",
            "name",
            "role");
        return new ClaimsPrincipal(identity);
    }
}