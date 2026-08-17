using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Distribuidora.Backend.Configuration;
using Distribuidora.Backend.Identity;
using Distribuidora.Backend.Identity.Sessions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Distribuidora.Backend.Tests;

/// <summary>
/// Qué política protege cada ruta, contra el host real.
///
/// <see cref="AuthorizationPolicyTests"/> prueba la matriz: qué roles satisface
/// cada política. Lo que no probaba nadie es la otra mitad -- que la ruta declare
/// la política correcta --, y ese es el error fácil de cometer: una ruta nueva
/// copiada de otro controlador hereda su política sin que nada lo señale.
///
/// Las comprobaciones son negativas a propósito. Un 401 y un 403 los resuelve el
/// middleware de autorización antes de llegar al controlador, así que no tocan la
/// base de datos y valen aunque no haya PostgreSQL. El caso positivo se limita a
/// exigir que la respuesta **no** sea 401 ni 403: qué contesta el controlador es
/// asunto de las pruebas de integración.
/// </summary>
public sealed class AutorizacionEndpointsTests : IClassFixture<AplicacionDePrueba>
{
    private readonly AplicacionDePrueba aplicacion;

    public AutorizacionEndpointsTests(AplicacionDePrueba aplicacion)
    {
        this.aplicacion = aplicacion;
    }

    /// <summary>
    /// Ruta, verbo, un rol que tiene que entrar y otro que tiene que rebotar.
    ///
    /// El rol rechazado no es cualquiera: es el que más se parece al autorizado y
    /// que por eso alguien podría dejar entrar sin querer. Contra
    /// <c>PedidosAprobar</c> se prueba el vendedor, que toma pedidos pero no
    /// decide a qué otro pedido se le quita el stock; contra el portal se prueba
    /// administración, que ve el pedido pero no responde por el comercio.
    /// </summary>
    public static TheoryData<string, string, string, string> Rutas()
    {
        const int Inexistente = 2_000_000_000;

        var datos = new TheoryData<string, string, string, string>();

        // Aprobar y operar el ciclo: solo administración.
        foreach (var (verbo, ruta) in new[]
        {
            ("POST", $"/api/logistica/pedidos/{Inexistente}/aprobacion"),
            ("POST", $"/api/logistica/pedidos/{Inexistente}/propuesta"),
            ("GET", $"/api/logistica/pedidos/{Inexistente}/propuesta"),
            ("POST", $"/api/logistica/pedidos/{Inexistente}/preparacion"),
            ("POST", $"/api/logistica/pedidos/{Inexistente}/preparacion/confirmacion"),
            ("POST", $"/api/logistica/pedidos/{Inexistente}/despacho"),
            ("POST", $"/api/logistica/pedidos/{Inexistente}/cancelacion"),
        })
        {
            datos.Add(verbo, ruta, RoleCodes.Administracion, RoleCodes.Vendedor);
        }

        // Responder la propuesta es de quien creó el pedido, y un vendedor crea
        // pedidos: por eso estas dos rutas viven bajo otra política que el resto
        // del controlador de logística.
        datos.Add(
            "POST",
            $"/api/logistica/pedidos/{Inexistente}/propuesta/aceptacion",
            RoleCodes.Vendedor,
            RoleCodes.Cliente);
        datos.Add(
            "POST",
            $"/api/logistica/pedidos/{Inexistente}/propuesta/rechazo",
            RoleCodes.Vendedor,
            RoleCodes.Cliente);

        // El portal es del comercio y de nadie más. Administración no entra ni
        // siendo administradora: responder por el cliente sería falsificar su
        // conformidad.
        foreach (var (verbo, ruta) in new[]
        {
            ("GET", $"/api/portal/pedidos/{Inexistente}/propuesta"),
            ("POST", $"/api/portal/pedidos/{Inexistente}/propuesta/aceptacion"),
            ("POST", $"/api/portal/pedidos/{Inexistente}/propuesta/rechazo"),
            ("GET", "/api/portal/pedidos"),
        })
        {
            datos.Add(verbo, ruta, RoleCodes.Cliente, RoleCodes.Administracion);
        }

        return datos;
    }

    [Theory]
    [MemberData(nameof(Rutas))]
    public async Task SinCredencialNingunaRutaResponde(
        string verbo,
        string ruta,
        string rolAutorizado,
        string rolRechazado)
    {
        _ = rolAutorizado;
        _ = rolRechazado;

        using var cliente = aplicacion.CreateClient();

        var respuesta = await cliente.SendAsync(Pedido(verbo, ruta));

        Assert.Equal(HttpStatusCode.Unauthorized, respuesta.StatusCode);
    }

    [Theory]
    [MemberData(nameof(Rutas))]
    public async Task ElRolEquivocadoNoEntra(
        string verbo,
        string ruta,
        string rolAutorizado,
        string rolRechazado)
    {
        _ = rolAutorizado;

        using var cliente = aplicacion.CreateClient();
        var solicitud = Pedido(verbo, ruta);
        solicitud.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer", aplicacion.Token(rolRechazado));

        var respuesta = await cliente.SendAsync(solicitud);

        Assert.Equal(HttpStatusCode.Forbidden, respuesta.StatusCode);
    }

    [Theory]
    [MemberData(nameof(Rutas))]
    public async Task ElRolAutorizadoPasaLaPuerta(
        string verbo,
        string ruta,
        string rolAutorizado,
        string rolRechazado)
    {
        _ = rolRechazado;

        using var cliente = aplicacion.CreateClient();
        var solicitud = Pedido(verbo, ruta);
        solicitud.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer", aplicacion.Token(rolAutorizado));

        var respuesta = await cliente.SendAsync(solicitud);

        // Qué contesta el controlador -- 404, 422, lo que sea -- lo prueban las
        // pruebas de integración. Acá solo importa que la autorización lo dejó
        // pasar.
        Assert.NotEqual(HttpStatusCode.Unauthorized, respuesta.StatusCode);
        Assert.NotEqual(HttpStatusCode.Forbidden, respuesta.StatusCode);
    }

    /// <summary>
    /// El tablero de trabajos de D010 no se expone sin autenticación, y cuando se
    /// expone exige la política de administración interna.
    ///
    /// Necesita base porque el tablero solo se monta con el servidor de trabajos
    /// encendido, y Hangfire prepara su esquema al arrancar.
    /// </summary>
    [Fact]
    public async Task ElTableroDeTrabajosExigeAdministracionInterna()
    {
        if (Environment.GetEnvironmentVariable("DISTRIBUIDORA_TEST_CONNECTION") is null)
        {
            return;
        }

        using var cliente = aplicacion.CreateClient();

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await cliente.GetAsync("/hangfire")).StatusCode);

        var deComercio = new HttpRequestMessage(HttpMethod.Get, "/hangfire");
        deComercio.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer", aplicacion.Token(RoleCodes.Cliente));

        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await cliente.SendAsync(deComercio)).StatusCode);
    }

    private static HttpRequestMessage Pedido(string verbo, string ruta)
    {
        var solicitud = new HttpRequestMessage(new HttpMethod(verbo), ruta);

        if (verbo == "POST")
        {
            // Cuerpo vacío pero válido: la autorización corre antes del enlace
            // del modelo, así que un cuerpo mal formado no cambia el 401 ni el
            // 403, y evita que el caso positivo se caiga por otra razón.
            solicitud.Content = new StringContent(
                """{"motivo":"prueba de autorizacion","idDeposito":1}""",
                Encoding.UTF8,
                "application/json");
        }

        return solicitud;
    }
}

/// <summary>
/// El host real, con la configuración mínima para arrancar.
///
/// Los trabajos quedan apagados: una prueba de autorización no necesita un
/// servidor de Hangfire procesando la cola, y encenderlo obligaría a que la base
/// esté disponible para levantar el host.
///
/// El tablero, en cambio, se enciende: su filtro de autorización es justamente
/// una de las cosas que hay que probar.
/// </summary>
public sealed class AplicacionDePrueba : WebApplicationFactory<Program>
{
    private const string Emisor = "https://pruebas/distribuidora";
    private const string Audiencia = "pruebas";

    /// <summary>
    /// La configuración viaja por variables de entorno y no por
    /// <c>ConfigureAppConfiguration</c>.
    ///
    /// No es una preferencia de estilo. Varios registros leen la configuración en
    /// el momento de registrarse -- <c>AddJwtBearer</c> copia emisor, audiencia y
    /// clave en sus <c>TokenValidationParameters</c>, y los trabajos deciden ahí
    /// si levantan el servidor --, y esa lectura ocurre antes de que las fuentes
    /// que agrega la fábrica entren en juego. El resultado era un host que
    /// firmaba con una clave y validaba con otra: todo respondía 401.
    /// </summary>
    static AplicacionDePrueba()
    {
        var conexion = Environment.GetEnvironmentVariable("DISTRIBUIDORA_TEST_CONNECTION");

        var valores = new Dictionary<string, string?>
        {
            // Sintácticamente válida: alcanza para construir el origen de datos,
            // y ninguna de estas pruebas llega a abrir una conexión.
            ["ConnectionStrings__DefaultConnection"] = conexion
                ?? "Host=localhost;Port=5432;Database=distribuidora;Username=app;Password=placeholder",
            ["Authentication__PasswordHashing__Algorithm"] = "PBKDF2-HMAC-SHA256",
            ["Authentication__PasswordHashing__Iterations"] = "100000",
            ["Authentication__PasswordHashing__Pepper"] = "pepper-solo-de-pruebas",
            ["Authentication__Jwt__Issuer"] = Emisor,
            ["Authentication__Jwt__Audience"] = Audiencia,
            ["Authentication__Jwt__SigningKey"] =
                "clave-de-firma-solo-para-pruebas-de-autorizacion-32+",
            ["Authentication__Jwt__AccessTokenMinutes"] = "15",

            // Los trabajos solo se encienden si hay PostgreSQL: Hangfire prepara
            // su esquema al arrancar, así que sin base no levantaría el host y se
            // caerían también las pruebas de rutas, que no lo necesitan para
            // nada. El tablero viaja con ellos porque sin servidor no se monta.
            ["Trabajos__Habilitados"] = conexion is null ? "false" : "true",
            ["Trabajos__DashboardHabilitado"] = "true",
        };

        foreach (var (clave, valor) in valores)
        {
            Environment.SetEnvironmentVariable(clave, valor);
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
    }

    /// <summary>
    /// Un token con el rol pedido, firmado por el mismo servicio que los emite en
    /// producción. Armarlo a mano acá dejaría la prueba pasando el día que
    /// cambien los claims.
    /// </summary>
    public string Token(string codigoRol)
    {
        var emisor = Services.GetRequiredService<AccessTokenService>();

        return emisor.Create(new SessionUser(
            IdUsuario: 1,
            NombreUsuario: $"Prueba{codigoRol}",
            Email: "prueba@distribuidora.local",
            CodigoRol: codigoRol,
            UsuarioActivo: true,
            RolActivo: true,
            CredencialPendiente: false)).Token;
    }
}
