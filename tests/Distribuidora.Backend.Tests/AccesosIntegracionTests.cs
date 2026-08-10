using Distribuidora.Backend.Clientes;
using Distribuidora.Backend.Configuration;
using Distribuidora.Backend.Identity;
using Distribuidora.Backend.Identity.Administracion;
using Distribuidora.Backend.Identity.Sessions;
using Distribuidora.Backend.Inventario;
using Distribuidora.Backend.Precios;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using Xunit;

namespace Distribuidora.Backend.Tests;

/// <summary>
/// Accesos al portal contra PostgreSQL real.
///
/// Las pruebas de aislamiento piden el dato ajeno de frente en lugar de contar
/// filas de una lista: un filtro que se olvida devuelve todo, y una prueba que
/// solo cuenta no lo nota.
/// </summary>
public sealed class AccesosIntegracionTests : IAsyncLifetime
{
    private const string VariableConexion = "DISTRIBUIDORA_TEST_CONNECTION";
    private const string PasswordValido = "Portal2026";

    private readonly string prefijo = $"AC{Guid.NewGuid():N}"[..10].ToUpperInvariant();
    private NpgsqlDataSource? dataSource;

    private AccesoService accesos = null!;
    private ClienteService clientes = null!;
    private AsignacionComercialService comercial = null!;
    private SessionService sesiones = null!;
    private AuthenticationService autenticacion = null!;

    private int idAdministrador;
    private int idVendedor;
    private int idPreventista;
    private int idSucursal;
    private int idSucursalAjena;
    private int idLista;
    private int idClientePropio;
    private int idClienteAjeno;

    private bool HayBase => dataSource is not null;

    public async Task InitializeAsync()
    {
        var cadena = Environment.GetEnvironmentVariable(VariableConexion);
        if (string.IsNullOrWhiteSpace(cadena))
        {
            return;
        }

        dataSource = NpgsqlDataSource.Create(cadena);

        var hasher = new PasswordHashVerifier(Options.Create(new PasswordHashingOptions
        {
            Algorithm = "PBKDF2-HMAC-SHA256",
            Iterations = 1_000,
            Pepper = "prueba-accesos"
        }));

        var opcionesSesion = Options.Create(new Distribuidora.Backend.Configuration.SessionOptions());
        sesiones = new SessionService(
            new NpgsqlUserSessionRepository(dataSource),
            new CryptographicRefreshTokenGenerator(),
            new Sha256RefreshTokenHasher(),
            opcionesSesion,
            new SystemClock(),
            NullLogger<SessionService>.Instance);

        var repositorioClientes = new NpgsqlClienteRepository(dataSource);
        var repositorioAsignaciones = new NpgsqlAsignacionComercialRepository(dataSource);
        var repositorioAccesos = new NpgsqlAccesoRepository(dataSource);

        clientes = new ClienteService(repositorioClientes, new NpgsqlListaPreciosRepository(dataSource));
        comercial = new AsignacionComercialService(
            repositorioAsignaciones,
            repositorioClientes,
            new NpgsqlUsuarioAdministracionRepository(dataSource),
            new NpgsqlAdministracionRepository(dataSource));

        accesos = new AccesoService(
            repositorioAccesos, repositorioClientes, repositorioAsignaciones, comercial, hasher, sesiones);

        autenticacion = new AuthenticationService(
            new NpgsqlUserAuthenticationRepository(dataSource), hasher, new SystemClock());

        // ADMINISTRACION alcanza para revisar solicitudes, y evita interferir
        // con la prueba de US020 que cuenta administradores activos.
        idAdministrador = await CrearUsuarioAsync("ADM", "ADMINISTRACION");
        idVendedor = await CrearUsuarioAsync("VEN", "VENDEDOR");
        idPreventista = await CrearUsuarioAsync("PRE", "PREVENTISTA");

        idSucursal = await EscalarAsync<int>(
            $"INSERT INTO sucursal (codigo, nombre) VALUES ('{prefijo}S1', 'Central') RETURNING id_sucursal;");
        idSucursalAjena = await EscalarAsync<int>(
            $"INSERT INTO sucursal (codigo, nombre) VALUES ('{prefijo}S2', 'Norte') RETURNING id_sucursal;");
        idLista = await EscalarAsync<int>(
            $"INSERT INTO lista_precios (codigo, nombre, activo) VALUES ('{prefijo}L', 'Lista', TRUE) RETURNING id_lista;");

        idClientePropio = (await clientes.CrearAsync(Solicitud("C1"), idAdministrador)).Valor!.IdCliente;
        idClienteAjeno = (await clientes.CrearAsync(Solicitud("C2"), idAdministrador)).Valor!.IdCliente;
    }

    public async Task DisposeAsync()
    {
        if (dataSource is null)
        {
            return;
        }

        await EjecutarAsync($"""
            DELETE FROM cliente_usuario WHERE id_cliente IN (
                SELECT id_cliente FROM cliente WHERE codigo LIKE '{prefijo}%');
            DELETE FROM solicitud_acceso WHERE id_usuario IN (
                SELECT id_usuario FROM usuarios WHERE nombre_usuario LIKE '{prefijo}%');
            DELETE FROM cliente_preventista WHERE id_cliente IN (
                SELECT id_cliente FROM cliente WHERE codigo LIKE '{prefijo}%');
            DELETE FROM cliente_vendedor WHERE id_cliente IN (
                SELECT id_cliente FROM cliente WHERE codigo LIKE '{prefijo}%');
            DELETE FROM cliente_sucursal WHERE id_cliente IN (
                SELECT id_cliente FROM cliente WHERE codigo LIKE '{prefijo}%');
            DELETE FROM cliente WHERE codigo LIKE '{prefijo}%';
            DELETE FROM lista_precios WHERE codigo LIKE '{prefijo}%';
            DELETE FROM sesiones_usuario WHERE id_usuario IN (
                SELECT id_usuario FROM usuarios WHERE nombre_usuario LIKE '{prefijo}%');
            DELETE FROM usuario_sucursal WHERE id_sucursal IN (
                SELECT id_sucursal FROM sucursal WHERE codigo LIKE '{prefijo}%');
            DELETE FROM sucursal WHERE codigo LIKE '{prefijo}%';
            DELETE FROM evento_usuario WHERE id_usuario IN (
                SELECT id_usuario FROM usuarios WHERE nombre_usuario LIKE '{prefijo}%');
            DELETE FROM usuarios WHERE nombre_usuario LIKE '{prefijo}%';
            """);

        await dataSource.DisposeAsync();
    }

    // ------------------------------------------------------------ autorregistro

    [Fact]
    public async Task ElAutorregistroDejaLaCuentaInactivaYLaSolicitudPendiente()
    {
        if (!HayBase)
        {
            return;
        }

        Assert.True((await accesos.RegistrarAsync(Autorregistro("A1"))).EsExito);

        var pendientes = await accesos.ListarSolicitudesAsync(EstadoSolicitud.Pendiente);
        var solicitud = pendientes.Single(s => s.NombreUsuario == $"{prefijo}A1");

        Assert.Equal("Comercio declarado", solicitud.ComercioDeclarado);

        // No accede a nada antes de la aprobación: ni siquiera puede entrar.
        Assert.Null(await autenticacion.AuthenticateAsync($"{prefijo}A1", PasswordValido));
    }

    [Fact]
    public async Task ElAutorregistroRechazaUnNombreDeUsuarioYaTomado()
    {
        if (!HayBase)
        {
            return;
        }

        Assert.True((await accesos.RegistrarAsync(Autorregistro("A1"))).EsExito);
        var repetido = await accesos.RegistrarAsync(Autorregistro("A1"));

        Assert.Equal(ErroresClientes.CodigoDuplicado, repetido.Codigo);
    }

    [Fact]
    public async Task ElAutorregistroAplicaLaPoliticaDePassword()
    {
        if (!HayBase)
        {
            return;
        }

        var debil = await accesos.RegistrarAsync(Autorregistro("A1") with { Password = "corto1A" });

        Assert.Equal(ErroresClientes.DatosInvalidos, debil.Codigo);
    }

    [Fact]
    public async Task AprobarActivaLaCuentaYCreaElVinculo()
    {
        if (!HayBase)
        {
            return;
        }

        var idSolicitud = await RegistrarAsync("A1");

        Assert.True((await accesos.AprobarAsync(
            idSolicitud, idClientePropio, idAdministrador, null)).EsExito);

        var autenticado = await autenticacion.AuthenticateAsync($"{prefijo}A1", PasswordValido);
        Assert.NotNull(autenticado);

        var contexto = await accesos.ResolverContextoAsync(autenticado!.IdUsuario, autenticado.NombreUsuario);
        Assert.True(contexto.EsExito, contexto.Mensaje);
        Assert.Equal(idClientePropio, contexto.Valor!.IdCliente);
    }

    [Fact]
    public async Task RechazarDejaLaCuentaSinAccesoYLaSolicitudNoSeRevisaDosVeces()
    {
        if (!HayBase)
        {
            return;
        }

        var idSolicitud = await RegistrarAsync("A1");

        Assert.True((await accesos.RechazarAsync(idSolicitud, idAdministrador, "Sin relación")).EsExito);
        Assert.Null(await autenticacion.AuthenticateAsync($"{prefijo}A1", PasswordValido));

        // Una solicitud ya revisada no se vuelve a revisar.
        var segunda = await accesos.AprobarAsync(idSolicitud, idClientePropio, idAdministrador, null);
        Assert.Equal(ErroresClientes.NoEncontrado, segunda.Codigo);
    }

    [Fact]
    public async Task DosAprobacionesConcurrentesDeLaMismaCuentaDejanEntrarUnaSola()
    {
        if (!HayBase)
        {
            return;
        }

        var repositorio = new NpgsqlAccesoRepository(dataSource!);
        var idSolicitud = await RegistrarAsync("A1");

        // Las dos aprueban la misma solicitud contra comercios distintos. La
        // condición sobre el estado va dentro del UPDATE, así que solo una
        // encuentra la solicitud pendiente.
        var resultados = await Task.WhenAll(
            repositorio.AprobarAsync(idSolicitud, idClientePropio, idAdministrador, null),
            repositorio.AprobarAsync(idSolicitud, idClienteAjeno, idAdministrador, null));

        Assert.Equal(1, resultados.Count(estado => estado == AltaCliente.Confirmada));

        // Se cuenta por comercio y no sobre toda la tabla: otra clase de pruebas
        // corriendo en paralelo tiene sus propios vínculos, y un conteo global
        // convertiría eso en un fallo de esta prueba.
        var propios = await accesos.ListarVinculosAsync(idClientePropio);
        var ajenos = await accesos.ListarVinculosAsync(idClienteAjeno);
        Assert.Single(propios.Concat(ajenos));
    }

    // ------------------------------------------------------------ aislamiento

    [Fact]
    public async Task UnaCuentaAprobadaResuelveSuComercioYNingunOtro()
    {
        if (!HayBase)
        {
            return;
        }

        var idUsuario = await AprobarAsync("A1", idClientePropio);

        var contexto = await accesos.ResolverContextoAsync(idUsuario, $"{prefijo}A1");

        // El identificador del comercio sale del vínculo, no de un parámetro:
        // pedir el ajeno no es una operación que exista.
        Assert.Equal(idClientePropio, contexto.Valor!.IdCliente);
        Assert.NotEqual(idClienteAjeno, contexto.Valor.IdCliente);
    }

    [Fact]
    public async Task VariasCuentasDelMismoComercioResuelvenElMismoContexto()
    {
        if (!HayBase)
        {
            return;
        }

        var primera = await AprobarAsync("A1", idClientePropio);
        var segunda = await AprobarAsync("A2", idClientePropio);

        var contextoPrimera = await accesos.ResolverContextoAsync(primera, $"{prefijo}A1");
        var contextoSegunda = await accesos.ResolverContextoAsync(segunda, $"{prefijo}A2");

        Assert.Equal(contextoPrimera.Valor!.IdCliente, contextoSegunda.Valor!.IdCliente);
    }

    [Fact]
    public async Task UnaCuentaSuspendidaORevocadaDejaDeResolverContexto()
    {
        if (!HayBase)
        {
            return;
        }

        var idUsuario = await AprobarAsync("A1", idClientePropio);
        var vinculo = (await accesos.ListarVinculosAsync(idClientePropio)).Single();

        Assert.True((await accesos.CambiarEstadoVinculoAsync(
            vinculo.IdClienteUsuario, EstadoVinculo.Suspendida, idAdministrador, "En revisión")).EsExito);

        var suspendida = await accesos.ResolverContextoAsync(idUsuario, $"{prefijo}A1");
        Assert.Equal(ErroresClientes.NoEncontrado, suspendida.Codigo);

        Assert.True((await accesos.CambiarEstadoVinculoAsync(
            vinculo.IdClienteUsuario, EstadoVinculo.Revocada, idAdministrador, null)).EsExito);

        var revocada = await accesos.ResolverContextoAsync(idUsuario, $"{prefijo}A1");
        Assert.Equal(ErroresClientes.NoEncontrado, revocada.Codigo);
    }

    [Fact]
    public async Task SuspenderElVinculoCierraLasSesionesDeEsaCuenta()
    {
        if (!HayBase)
        {
            return;
        }

        var idUsuario = await AprobarAsync("A1", idClientePropio);
        var autenticado = (await autenticacion.AuthenticateAsync($"{prefijo}A1", PasswordValido))!;
        var sesion = await sesiones.StartAsync(autenticado);

        var vinculo = (await accesos.ListarVinculosAsync(idClientePropio)).Single();
        Assert.True((await accesos.CambiarEstadoVinculoAsync(
            vinculo.IdClienteUsuario, EstadoVinculo.Revocada, idAdministrador, null)).EsExito);

        // Sin esto, la cuenta seguiría operando sobre datos que ya no le
        // corresponden hasta que su token venciera.
        Assert.Equal(SessionRotationStatus.Invalid, (await sesiones.RefreshAsync(sesion.RefreshToken)).Status);
    }

    [Fact]
    public async Task UnaCuentaRevocadaSePuedeVincularConOtroComercio()
    {
        if (!HayBase)
        {
            return;
        }

        var idUsuario = await AprobarAsync("A1", idClientePropio);
        var vinculo = (await accesos.ListarVinculosAsync(idClientePropio)).Single();
        Assert.True((await accesos.CambiarEstadoVinculoAsync(
            vinculo.IdClienteUsuario, EstadoVinculo.Revocada, idAdministrador, null)).EsExito);

        await EjecutarAsync($"""
            INSERT INTO cliente_usuario (id_cliente, id_usuario, id_usuario_reviso)
            VALUES ({idClienteAjeno}, {idUsuario}, {idAdministrador});
            """);

        var contexto = await accesos.ResolverContextoAsync(idUsuario, $"{prefijo}A1");
        Assert.Equal(idClienteAjeno, contexto.Valor!.IdCliente);
    }

    // ------------------------------------------------------------ cartera

    [Fact]
    public async Task LaCarteraDelPreventistaTraeSusComerciosYNingunOtro()
    {
        if (!HayBase)
        {
            return;
        }

        Assert.True((await comercial.AsignarAsync(
            idClientePropio,
            TipoAsignacion.Preventista,
            new SolicitudAsignacion(idPreventista, DateTimeOffset.UtcNow.AddDays(-1), null),
            idAdministrador)).EsExito);

        var cartera = await accesos.ResolverCarteraAsync(idPreventista, TipoAsignacion.Preventista);

        Assert.Equal(idClientePropio, Assert.Single(cartera).IdCliente);
        Assert.DoesNotContain(cartera, cliente => cliente.IdCliente == idClienteAjeno);
    }

    [Fact]
    public async Task CadaClienteDeLaCarteraTraeSoloLasSucursalesDeLaInterseccion()
    {
        if (!HayBase)
        {
            return;
        }

        Assert.True((await comercial.HabilitarSucursalAsync(
            idClientePropio, idSucursalAjena, false, idAdministrador)).EsExito);
        Assert.True((await comercial.AsignarAsync(
            idClientePropio,
            TipoAsignacion.Vendedor,
            new SolicitudAsignacion(idVendedor, DateTimeOffset.UtcNow.AddDays(-1), null),
            idAdministrador)).EsExito);

        await EjecutarAsync($"""
            INSERT INTO usuario_sucursal (id_usuario, id_sucursal, es_predeterminada)
            VALUES ({idVendedor}, {idSucursal}, TRUE);
            """);

        var cartera = await accesos.ResolverCarteraAsync(idVendedor, TipoAsignacion.Vendedor);

        Assert.Equal(idSucursal, Assert.Single(Assert.Single(cartera).Sucursales).IdSucursal);
    }

    [Fact]
    public async Task UnClienteSinInterseccionQuedaEnLaCarteraSinSucursales()
    {
        if (!HayBase)
        {
            return;
        }

        Assert.True((await comercial.AsignarAsync(
            idClientePropio,
            TipoAsignacion.Vendedor,
            new SolicitudAsignacion(idVendedor, DateTimeOffset.UtcNow.AddDays(-1), null),
            idAdministrador)).EsExito);

        // El vendedor opera en una sucursal que el cliente no tiene habilitada.
        await EjecutarAsync($"""
            INSERT INTO usuario_sucursal (id_usuario, id_sucursal, es_predeterminada)
            VALUES ({idVendedor}, {idSucursalAjena}, TRUE);
            """);

        var cartera = await accesos.ResolverCarteraAsync(idVendedor, TipoAsignacion.Vendedor);

        // El cliente aparece, pero sin sucursales: quien lo consume tiene que
        // traducir eso a un rechazo y no a "todavía no cargaron nada".
        Assert.Empty(Assert.Single(cartera).Sucursales);
    }

    // ------------------------------------------------------------ auxiliares

    private SolicitudCliente Solicitud(string sufijo)
    {
        return new SolicitudCliente(
            $"{prefijo}{sufijo}", $"Comercio {sufijo}", null, null, null, idLista, idSucursal);
    }

    private SolicitudAutorregistro Autorregistro(string sufijo)
    {
        return new SolicitudAutorregistro(
            $"{prefijo}{sufijo}",
            $"{prefijo.ToLowerInvariant()}{sufijo.ToLowerInvariant()}@prueba.local",
            PasswordValido,
            "Comercio declarado",
            "30-11111111-1",
            "Contacto declarado");
    }

    private async Task<int> RegistrarAsync(string sufijo)
    {
        Assert.True((await accesos.RegistrarAsync(Autorregistro(sufijo))).EsExito);

        var pendientes = await accesos.ListarSolicitudesAsync(EstadoSolicitud.Pendiente);
        return pendientes.Single(s => s.NombreUsuario == $"{prefijo}{sufijo}").IdSolicitud;
    }

    private async Task<int> AprobarAsync(string sufijo, int idCliente)
    {
        var idSolicitud = await RegistrarAsync(sufijo);
        Assert.True((await accesos.AprobarAsync(idSolicitud, idCliente, idAdministrador, null)).EsExito);

        return (await accesos.ListarSolicitudesAsync(EstadoSolicitud.Aprobada))
            .Single(s => s.NombreUsuario == $"{prefijo}{sufijo}")
            .IdUsuario;
    }

    private async Task<int> CrearUsuarioAsync(string sufijo, string codigoRol)
    {
        return await EscalarAsync<int>($"""
            INSERT INTO usuarios (id_rol, email, nombre_usuario, password_hash)
            SELECT r.id_rol, '{prefijo.ToLowerInvariant()}{sufijo.ToLowerInvariant()}@prueba.local',
                   '{prefijo}{sufijo}', NULL
            FROM roles r WHERE r.codigo = '{codigoRol}'
            RETURNING id_usuario;
            """);
    }

    private async Task<T> EscalarAsync<T>(string sql)
    {
        await using var comando = dataSource!.CreateCommand(sql);
        return (T)(await comando.ExecuteScalarAsync())!;
    }

    private async Task EjecutarAsync(string sql)
    {
        await using var comando = dataSource!.CreateCommand(sql);
        await comando.ExecuteNonQueryAsync();
    }
}
