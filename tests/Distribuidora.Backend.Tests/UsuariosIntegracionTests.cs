using Distribuidora.Backend.Configuration;
using Distribuidora.Backend.Identity;
using Distribuidora.Backend.Identity.Administracion;
using Distribuidora.Backend.Identity.Sessions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using Xunit;

namespace Distribuidora.Backend.Tests;

/// <summary>
/// Administración de usuarios contra PostgreSQL real. Las dos reglas que no se
/// pueden probar con dobles viven en el motor: la unicidad sin distinguir
/// mayúsculas de V006 y la protección del último administrador, que es una
/// condición dentro del <c>UPDATE</c>.
/// </summary>
public sealed class UsuariosIntegracionTests : IAsyncLifetime
{
    private const string VariableConexion = "DISTRIBUIDORA_TEST_CONNECTION";
    private const string Pepper = "prueba-usuarios";
    private const string PasswordValido = "Cambio2026";

    private readonly string prefijo = $"US{Guid.NewGuid():N}"[..10].ToUpperInvariant();
    private NpgsqlDataSource? dataSource;

    private NpgsqlUsuarioAdministracionRepository repositorio = null!;
    private UsuarioAdministracionService servicio = null!;
    private AuthenticationService autenticacion = null!;
    private SessionService sesiones = null!;
    private PasswordHashVerifier hasher = null!;

    private int idAdministrador;
    private int idAdministracion;

    private bool HayBase => dataSource is not null;

    public async Task InitializeAsync()
    {
        var cadena = Environment.GetEnvironmentVariable(VariableConexion);
        if (string.IsNullOrWhiteSpace(cadena))
        {
            return;
        }

        dataSource = NpgsqlDataSource.Create(cadena);

        hasher = new PasswordHashVerifier(Options.Create(new PasswordHashingOptions
        {
            Algorithm = "PBKDF2-HMAC-SHA256",
            Iterations = 1_000,
            Pepper = Pepper
        }));

        var opcionesSesion = Options.Create(new Distribuidora.Backend.Configuration.SessionOptions());
        var repositorioSesiones = new NpgsqlUserSessionRepository(dataSource);
        sesiones = new SessionService(
            repositorioSesiones,
            new CryptographicRefreshTokenGenerator(),
            new Sha256RefreshTokenHasher(),
            opcionesSesion,
            new SystemClock(),
            NullLogger<SessionService>.Instance);

        repositorio = new NpgsqlUsuarioAdministracionRepository(dataSource);
        autenticacion = new AuthenticationService(
            new NpgsqlUserAuthenticationRepository(dataSource),
            hasher,
            new SystemClock());

        servicio = new UsuarioAdministracionService(
            repositorio,
            hasher,
            sesiones,
            new NpgsqlUserAuthenticationRepository(dataSource),
            new SystemClock(),
            opcionesSesion);

        // Dos ejecutores de prueba: uno con el rol que puede todo y otro con el
        // que administra usuarios pero no toca administradores.
        idAdministrador = await CrearDirectoAsync("ADM", "ADMINISTRADOR");
        idAdministracion = await CrearDirectoAsync("BOF", "ADMINISTRACION");
    }

    public async Task DisposeAsync()
    {
        if (dataSource is null)
        {
            return;
        }

        await EjecutarAsync($"""
            DELETE FROM evento_usuario WHERE id_usuario IN (
                SELECT id_usuario FROM usuarios WHERE nombre_usuario LIKE '{prefijo}%')
               OR id_usuario_ejecutor IN (
                SELECT id_usuario FROM usuarios WHERE nombre_usuario LIKE '{prefijo}%');
            DELETE FROM sesiones_usuario WHERE id_usuario IN (
                SELECT id_usuario FROM usuarios WHERE nombre_usuario LIKE '{prefijo}%');
            DELETE FROM usuarios WHERE nombre_usuario LIKE '{prefijo}%';
            """);

        await dataSource.DisposeAsync();
    }

    // ------------------------------------------------------------ padrón

    [Fact]
    public async Task UnAltaNoDefinePasswordYLaCuentaNoAutentica()
    {
        if (!HayBase)
        {
            return;
        }

        var creado = await servicio.CrearAsync(Solicitud("NUEVO"), Administrador());

        Assert.True(creado.EsExito, creado.Mensaje);
        Assert.False(creado.Valor!.TieneCredencial);
        Assert.Null(await autenticacion.AuthenticateAsync($"{prefijo}NUEVO", PasswordValido));
    }

    [Fact]
    public async Task ElEmailYElNombreDeUsuarioSonUnicosSinDistinguirMayusculas()
    {
        if (!HayBase)
        {
            return;
        }

        Assert.True((await servicio.CrearAsync(Solicitud("UNICO"), Administrador())).EsExito);

        var mismoNombre = await servicio.CrearAsync(
            Solicitud("UNICO") with { Email = $"{prefijo}otro@prueba.local" }, Administrador());
        var mismoEmail = await servicio.CrearAsync(
            Solicitud("OTRO") with { Email = $"{prefijo}unico@prueba.local".ToUpperInvariant() },
            Administrador());

        Assert.Equal(ErroresUsuarios.NombreUsuarioDuplicado, mismoNombre.Codigo);
        Assert.Equal(ErroresUsuarios.EmailDuplicado, mismoEmail.Codigo);
    }

    [Fact]
    public async Task UnRolInexistenteSeRechaza()
    {
        if (!HayBase)
        {
            return;
        }

        // El caso original de la historia era PREVENTISTA, que no existía hasta
        // que V015 lo incorporó. La regla que importa no era ese rol sino que un
        // código sin fila en `roles` se rechace, así que la prueba usa uno que
        // no va a existir nunca.
        var invalido = await servicio.CrearAsync(
            Solicitud("SINROL") with { CodigoRol = "ROL_QUE_NO_EXISTE" }, Administrador());

        Assert.Equal(ErroresUsuarios.RolInvalido, invalido.Codigo);

        // Y con el rol recién agregado sí se puede crear: la migración no dejó
        // el rol inactivo por accidente.
        var conPreventista = await servicio.CrearAsync(
            Solicitud("PREV") with { CodigoRol = RoleCodes.Preventista }, Administrador());

        Assert.True(conPreventista.EsExito, conPreventista.Mensaje);
    }

    // ------------------------------------------------------------ credencial

    [Fact]
    public async Task LaCredencialInicialAutenticaYQuedaPendienteDeCambio()
    {
        if (!HayBase)
        {
            return;
        }

        var creado = await servicio.CrearAsync(Solicitud("CRED"), Administrador());
        var credencial = await servicio.GenerarCredencialAsync(creado.Valor!.IdUsuario, Administrador());

        Assert.True(credencial.EsExito, credencial.Mensaje);

        var autenticado = await autenticacion.AuthenticateAsync(
            $"{prefijo}CRED", credencial.Valor!.PasswordTemporal);

        Assert.NotNull(autenticado);
        Assert.True(autenticado!.CredencialPendiente);
    }

    [Fact]
    public async Task UnPasswordTemporalVencidoNoAutentica()
    {
        if (!HayBase)
        {
            return;
        }

        var creado = await servicio.CrearAsync(Solicitud("VENCE"), Administrador());
        var credencial = await servicio.GenerarCredencialAsync(creado.Valor!.IdUsuario, Administrador());

        await EjecutarAsync($"""
            UPDATE usuarios SET password_expira = NOW() - INTERVAL '1 minute'
            WHERE id_usuario = {creado.Valor.IdUsuario};
            """);

        Assert.Null(await autenticacion.AuthenticateAsync(
            $"{prefijo}VENCE", credencial.Valor!.PasswordTemporal));
    }

    [Fact]
    public async Task ElCambioPropioExigeElPasswordActualYAplicaLaPolitica()
    {
        if (!HayBase)
        {
            return;
        }

        var creado = await servicio.CrearAsync(Solicitud("CAMBIO"), Administrador());
        var credencial = await servicio.GenerarCredencialAsync(creado.Valor!.IdUsuario, Administrador());
        var nombreUsuario = creado.Valor.NombreUsuario;

        var actualIncorrecto = await servicio.CambiarPasswordPropioAsync(
            creado.Valor.IdUsuario,
            nombreUsuario,
            new SolicitudCambioPropio("no-es-el-actual", PasswordValido),
            null);

        var debil = await servicio.CambiarPasswordPropioAsync(
            creado.Valor.IdUsuario,
            nombreUsuario,
            new SolicitudCambioPropio(credencial.Valor!.PasswordTemporal, "corto1A"),
            null);

        Assert.Equal(ErroresUsuarios.PasswordIncorrecto, actualIncorrecto.Codigo);
        Assert.Equal(ErroresUsuarios.PasswordDebil, debil.Codigo);
    }

    [Fact]
    public async Task ElCambioPropioLimpiaLaMarcaDeTemporalYRevocaLasDemasSesiones()
    {
        if (!HayBase)
        {
            return;
        }

        var creado = await servicio.CrearAsync(Solicitud("SESION"), Administrador());
        var credencial = await servicio.GenerarCredencialAsync(creado.Valor!.IdUsuario, Administrador());

        var autenticado = (await autenticacion.AuthenticateAsync(
            $"{prefijo}SESION", credencial.Valor!.PasswordTemporal))!;

        var conservada = await sesiones.StartAsync(autenticado);
        var otra = await sesiones.StartAsync(autenticado);

        var cambio = await servicio.CambiarPasswordPropioAsync(
            creado.Valor.IdUsuario,
            creado.Valor.NombreUsuario,
            new SolicitudCambioPropio(credencial.Valor.PasswordTemporal, PasswordValido),
            conservada.RefreshToken);

        Assert.True(cambio.EsExito, cambio.Mensaje);

        // La sesión que originó el cambio sigue viva; la otra no.
        Assert.Equal(SessionRotationStatus.Rotated, (await sesiones.RefreshAsync(conservada.RefreshToken)).Status);
        Assert.Equal(SessionRotationStatus.Invalid, (await sesiones.RefreshAsync(otra.RefreshToken)).Status);

        var conNuevo = await autenticacion.AuthenticateAsync($"{prefijo}SESION", PasswordValido);
        Assert.NotNull(conNuevo);
        Assert.False(conNuevo!.CredencialPendiente);
    }

    [Fact]
    public async Task ElReseteoRevocaTodasLasSesiones()
    {
        if (!HayBase)
        {
            return;
        }

        var creado = await servicio.CrearAsync(Solicitud("RESET"), Administrador());
        var primera = await servicio.GenerarCredencialAsync(creado.Valor!.IdUsuario, Administrador());
        var autenticado = (await autenticacion.AuthenticateAsync(
            $"{prefijo}RESET", primera.Valor!.PasswordTemporal))!;
        var sesion = await sesiones.StartAsync(autenticado);

        var segunda = await servicio.GenerarCredencialAsync(creado.Valor.IdUsuario, Administrador());

        Assert.True(segunda.EsExito, segunda.Mensaje);
        Assert.Equal(SessionRotationStatus.Invalid, (await sesiones.RefreshAsync(sesion.RefreshToken)).Status);

        // Solo la última credencial generada autentica.
        Assert.Null(await autenticacion.AuthenticateAsync($"{prefijo}RESET", primera.Valor.PasswordTemporal));
        Assert.NotNull(await autenticacion.AuthenticateAsync($"{prefijo}RESET", segunda.Valor!.PasswordTemporal));
    }

    [Fact]
    public async Task NoSeGeneraCredencialSobreUnUsuarioInactivo()
    {
        if (!HayBase)
        {
            return;
        }

        var creado = await servicio.CrearAsync(Solicitud("INACT"), Administrador());
        Assert.True((await servicio.InactivarAsync(creado.Valor!.IdUsuario, Administrador())).EsExito);

        var credencial = await servicio.GenerarCredencialAsync(creado.Valor.IdUsuario, Administrador());

        Assert.Equal(ErroresUsuarios.UsuarioInactivo, credencial.Codigo);
    }

    [Fact]
    public async Task ReactivarBorraLaCredencialYExigeUnaNueva()
    {
        if (!HayBase)
        {
            return;
        }

        var creado = await servicio.CrearAsync(Solicitud("REACT"), Administrador());
        var credencial = await servicio.GenerarCredencialAsync(creado.Valor!.IdUsuario, Administrador());

        Assert.True((await servicio.InactivarAsync(creado.Valor.IdUsuario, Administrador())).EsExito);
        Assert.True((await servicio.ReactivarAsync(creado.Valor.IdUsuario, Administrador())).EsExito);

        var reactivado = await servicio.ObtenerAsync(creado.Valor.IdUsuario);

        Assert.True(reactivado!.Activo);
        Assert.False(reactivado.TieneCredencial);
        Assert.Null(await autenticacion.AuthenticateAsync(
            $"{prefijo}REACT", credencial.Valor!.PasswordTemporal));
    }

    // ------------------------------------------------------------ protecciones

    [Fact]
    public async Task NadieSeInactivaNiSeCambiaElRolASiMismo()
    {
        if (!HayBase)
        {
            return;
        }

        var baja = await servicio.InactivarAsync(idAdministrador, Administrador());
        var rol = await servicio.CambiarRolAsync(idAdministrador, "VENDEDOR", Administrador());

        Assert.Equal(ErroresUsuarios.OperacionSobreSiMismo, baja.Codigo);
        Assert.Equal(ErroresUsuarios.OperacionSobreSiMismo, rol.Codigo);
    }

    [Fact]
    public async Task AdministracionNoOperaSobreLaCuentaDeUnAdministrador()
    {
        if (!HayBase)
        {
            return;
        }

        var backoffice = new Ejecutor(idAdministracion, "ADMINISTRACION");

        var alta = await servicio.CrearAsync(
            Solicitud("PROMO") with { CodigoRol = "ADMINISTRADOR" }, backoffice);
        var promocion = await servicio.CambiarRolAsync(idAdministrador, "ADMINISTRADOR", backoffice);
        var reseteo = await servicio.GenerarCredencialAsync(idAdministrador, backoffice);
        var baja = await servicio.InactivarAsync(idAdministrador, backoffice);

        // Las cuatro puertas del mismo camino: crear un administrador, promover
        // a uno, quedarse con su credencial o sacarlo de circulación.
        Assert.Equal(ErroresUsuarios.PrivilegioInsuficiente, alta.Codigo);
        Assert.Equal(ErroresUsuarios.PrivilegioInsuficiente, promocion.Codigo);
        Assert.Equal(ErroresUsuarios.PrivilegioInsuficiente, reseteo.Codigo);
        Assert.Equal(ErroresUsuarios.PrivilegioInsuficiente, baja.Codigo);
    }

    [Fact]
    public async Task AdministracionSigueAdministrandoAlRestoDeLosUsuarios()
    {
        if (!HayBase)
        {
            return;
        }

        var backoffice = new Ejecutor(idAdministracion, "ADMINISTRACION");
        var creado = await servicio.CrearAsync(Solicitud("BOFOK"), backoffice);

        Assert.True(creado.EsExito, creado.Mensaje);
        Assert.True((await servicio.GenerarCredencialAsync(creado.Valor!.IdUsuario, backoffice)).EsExito);
        Assert.True((await servicio.CambiarRolAsync(creado.Valor.IdUsuario, "REPARTIDOR", backoffice)).EsExito);
    }

    [Fact]
    public async Task DosInactivacionesConcurrentesDejanAlMenosUnAdministradorActivo()
    {
        if (!HayBase)
        {
            return;
        }

        var primero = await CrearDirectoAsync("CC1", "ADMINISTRADOR");
        var segundo = await CrearDirectoAsync("CC2", "ADMINISTRADOR");

        // La protección es global —"la instalación no se queda sin
        // administradores"— así que para ejercitarla hay que dejar activos
        // únicamente los dos de la prueba. Los demás se restauran en el finally
        // pase lo que pase con las aserciones.
        //
        // Esta prueba falló de forma intermitente hasta que el repositorio empezó
        // a bloquear a los administradores activos antes de contarlos: la
        // condición dentro del UPDATE no alcanzaba, porque en READ COMMITTED la
        // subconsulta sobre filas ajenas no se reevalúa y las dos inactivaciones
        // se veían la una a la otra todavía activas. Fallaba solo bajo carga, que
        // es cuando las dos llegaban a superponerse de verdad.
        //
        // Sigue asumiendo que ninguna otra clase de prueba crea usuarios con rol
        // ADMINISTRADOR mientras esta corre: xUnit las ejecuta en paralelo y un
        // administrador nuevo haría que ninguna de las dos inactivaciones sea la
        // última. Si hace falta uno, que sea ADMINISTRACION.
        var apartados = await ApartarOtrosAdministradoresAsync(primero, segundo);
        try
        {
            var resultados = await Task.WhenAll(
                repositorio.InactivarAsync(primero, idAdministrador),
                repositorio.InactivarAsync(segundo, idAdministrador));

            Assert.Equal(1, resultados.Count(estado => estado == AltaUsuario.Confirmada));
            Assert.Equal(1, resultados.Count(estado => estado == AltaUsuario.UltimoAdministrador));
            Assert.Equal(1, await AdministradoresActivosAsync());
        }
        finally
        {
            await RestaurarAsync(apartados);
        }
    }

    // ------------------------------------------------------------ auditoría

    [Fact]
    public async Task CadaOperacionDejaSuEventoSinElPasswordNiSuHash()
    {
        if (!HayBase)
        {
            return;
        }

        var creado = await servicio.CrearAsync(Solicitud("AUDIT"), Administrador());
        await servicio.GenerarCredencialAsync(creado.Valor!.IdUsuario, Administrador());
        await servicio.CambiarRolAsync(creado.Valor.IdUsuario, "REPARTIDOR", Administrador());

        var eventos = await servicio.ListarEventosAsync(creado.Valor.IdUsuario);

        Assert.Contains(eventos, evento => evento.Tipo == TiposEventoUsuario.Alta);
        Assert.Contains(eventos, evento => evento.Tipo == TiposEventoUsuario.CredencialInicial);
        Assert.Contains(eventos, evento => evento.Tipo == TiposEventoUsuario.CambioRol);

        var cambioRol = eventos.Single(evento => evento.Tipo == TiposEventoUsuario.CambioRol);
        Assert.Equal("VENDEDOR", cambioRol.ValorAnterior);
        Assert.Equal("REPARTIDOR", cambioRol.ValorNuevo);
        Assert.Equal(idAdministrador, cambioRol.IdUsuarioEjecutor);

        // Ningún evento guarda el password ni fragmentos de un hash.
        Assert.DoesNotContain(
            eventos,
            evento => (evento.ValorAnterior ?? string.Empty).Contains("PBKDF2", StringComparison.Ordinal)
                   || (evento.ValorNuevo ?? string.Empty).Contains("PBKDF2", StringComparison.Ordinal));
    }

    [Fact]
    public async Task LaVistaAdministrativaNoExponeElHash()
    {
        if (!HayBase)
        {
            return;
        }

        var creado = await servicio.CrearAsync(Solicitud("SINHASH"), Administrador());
        await servicio.GenerarCredencialAsync(creado.Valor!.IdUsuario, Administrador());

        var usuario = await servicio.ObtenerAsync(creado.Valor.IdUsuario);

        // El tipo que viaja no tiene dónde guardar un hash: es la garantía, no
        // una aserción sobre el contenido.
        Assert.True(usuario!.TieneCredencial);
        Assert.DoesNotContain(
            typeof(UsuarioInterno).GetProperties(),
            propiedad => propiedad.Name.Contains("Hash", StringComparison.OrdinalIgnoreCase)
                      || propiedad.Name.Contains("Password", StringComparison.OrdinalIgnoreCase));
    }

    // ------------------------------------------------------------ auxiliares

    private Ejecutor Administrador()
    {
        return new Ejecutor(idAdministrador, "ADMINISTRADOR");
    }

    private SolicitudUsuario Solicitud(string sufijo)
    {
        return new SolicitudUsuario(
            $"{prefijo}{sufijo}",
            $"{prefijo}{sufijo}@prueba.local".ToLowerInvariant(),
            "Usuario",
            "Prueba",
            "VENDEDOR");
    }

    private async Task<int> CrearDirectoAsync(string sufijo, string codigoRol)
    {
        return await EscalarAsync<int>($"""
            INSERT INTO usuarios (id_rol, email, nombre_usuario, password_hash)
            SELECT r.id_rol, '{prefijo.ToLowerInvariant()}{sufijo.ToLowerInvariant()}@prueba.local',
                   '{prefijo}{sufijo}', NULL
            FROM roles r WHERE r.codigo = '{codigoRol}'
            RETURNING id_usuario;
            """);
    }

    private async Task<IReadOnlyList<int>> ApartarOtrosAdministradoresAsync(params int[] conservados)
    {
        var lista = string.Join(", ", conservados);
        var apartados = new List<int>();

        await using var comando = dataSource!.CreateCommand($"""
            UPDATE usuarios u SET activo = FALSE
            FROM roles r
            WHERE r.id_rol = u.id_rol
              AND r.codigo = 'ADMINISTRADOR'
              AND u.activo
              AND u.id_usuario NOT IN ({lista})
            RETURNING u.id_usuario;
            """);

        await using var reader = await comando.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            apartados.Add(reader.GetInt32(0));
        }

        return apartados;
    }

    private async Task RestaurarAsync(IReadOnlyList<int> apartados)
    {
        if (apartados.Count == 0)
        {
            return;
        }

        await EjecutarAsync($"""
            UPDATE usuarios SET activo = TRUE, fecha_baja = NULL
            WHERE id_usuario IN ({string.Join(", ", apartados)});
            """);
    }

    private Task<int> AdministradoresActivosAsync()
    {
        return EscalarAsync<int>("""
            SELECT count(*)::int FROM usuarios u
            INNER JOIN roles r ON r.id_rol = u.id_rol
            WHERE u.activo AND r.codigo = 'ADMINISTRADOR';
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
