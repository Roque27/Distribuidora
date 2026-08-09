using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Distribuidora.Backend.Authorization;
using Distribuidora.Backend.Configuration;
using Distribuidora.Backend.Identity;
using Distribuidora.Backend.Identity.Sessions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using Xunit;

namespace Distribuidora.Backend.Tests;

/// <summary>
/// La puerta que bloquea todo hasta que el usuario cambia su password temporal.
/// Es global por construcción, así que un error acá deja a todos afuera: las
/// exenciones y el paso libre necesitan prueba propia tanto como el bloqueo.
/// </summary>
public sealed class CredencialPendienteTests
{
    [Fact]
    public async Task UnAnonimoPasaSinQueLaPuertaIntervenga()
    {
        var (contexto, siguio) = await EjecutarAsync(new ClaimsPrincipal(new ClaimsIdentity()));

        Assert.True(siguio());
        Assert.Equal(StatusCodes.Status200OK, contexto.Response.StatusCode);
    }

    [Fact]
    public async Task UnUsuarioSinCredencialPendienteNoVeNingunCambio()
    {
        var (contexto, siguio) = await EjecutarAsync(Principal(pendiente: false));

        Assert.True(siguio());
        Assert.Equal(StatusCodes.Status200OK, contexto.Response.StatusCode);
    }

    [Fact]
    public async Task UnaCredencialPendienteBloqueaCualquierEndpointNoEximido()
    {
        var (contexto, siguio) = await EjecutarAsync(Principal(pendiente: true));

        Assert.False(siguio());
        Assert.Equal(StatusCodes.Status403Forbidden, contexto.Response.StatusCode);
    }

    [Fact]
    public async Task UnaCredencialPendienteAtraviesaLosEndpointsEximidos()
    {
        var (contexto, siguio) = await EjecutarAsync(Principal(pendiente: true), eximido: true);

        Assert.True(siguio());
        Assert.Equal(StatusCodes.Status200OK, contexto.Response.StatusCode);
    }

    [Fact]
    public async Task SinEndpointResueltoLaPuertaBloquea()
    {
        // Nada que consultar sobre la exención es motivo para cerrar, no para
        // abrir: lo desconocido no se exime.
        var (contexto, siguio) = await EjecutarAsync(Principal(pendiente: true), conEndpoint: false);

        Assert.False(siguio());
        Assert.Equal(StatusCodes.Status403Forbidden, contexto.Response.StatusCode);
    }

    [Fact]
    public void ElTokenLlevaElClaimSoloCuandoHayAlgoPendiente()
    {
        var servicio = new AccessTokenService(
            Options.Create(new JwtOptions
            {
                SigningKey = new string('k', 48),
                Issuer = "https://localhost/distribuidora",
                Audience = "distribuidora-clients",
                AccessTokenMinutes = 15
            }),
            new SystemClock());

        var pendiente = Leer(servicio.Create(Usuario(true)).Token);
        var alDia = Leer(servicio.Create(Usuario(false)).Token);

        Assert.Contains(pendiente.Claims, claim => claim.Type == AccessTokenService.CredencialPendiente);
        Assert.DoesNotContain(alDia.Claims, claim => claim.Type == AccessTokenService.CredencialPendiente);
    }

    private static SessionUser Usuario(bool pendiente)
    {
        return new SessionUser(
            7, "Vendedor27", "vendedor27@distribuidora.local", RoleCodes.Vendedor, true, true, pendiente);
    }

    private static JwtSecurityToken Leer(string token)
    {
        return new JwtSecurityTokenHandler().ReadJwtToken(token);
    }

    private static ClaimsPrincipal Principal(bool pendiente)
    {
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, "7"),
            new("role", RoleCodes.Vendedor)
        };

        if (pendiente)
        {
            claims.Add(new Claim(AccessTokenService.CredencialPendiente, "1"));
        }

        return new ClaimsPrincipal(new ClaimsIdentity(claims, "Bearer"));
    }

    private static async Task<(HttpContext Contexto, Func<bool> Siguio)> EjecutarAsync(
        ClaimsPrincipal usuario,
        bool eximido = false,
        bool conEndpoint = true)
    {
        var llamado = false;
        var contexto = new DefaultHttpContext { User = usuario };
        contexto.Response.Body = new MemoryStream();

        if (conEndpoint)
        {
            var metadatos = eximido
                ? new EndpointMetadataCollection(new PermiteCredencialPendienteAttribute())
                : EndpointMetadataCollection.Empty;
            contexto.SetEndpoint(new Endpoint(_ => Task.CompletedTask, metadatos, "prueba"));
        }

        var middleware = new CredencialPendienteMiddleware(_ =>
        {
            llamado = true;
            return Task.CompletedTask;
        });

        await middleware.InvokeAsync(contexto);

        return (contexto, () => llamado);
    }
}
