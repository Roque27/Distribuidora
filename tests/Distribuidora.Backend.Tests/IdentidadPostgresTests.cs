using System.Security.Cryptography;
using System.Text;
using Distribuidora.Backend.Configuration;
using Distribuidora.Backend.Identity;
using Distribuidora.Backend.Identity.Sessions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using Xunit;
using SessionConfiguration = Distribuidora.Backend.Configuration.SessionOptions;

namespace Distribuidora.Backend.Tests;

/// <summary>
/// Autenticación y sesiones contra PostgreSQL real. Los datos se crean con un
/// prefijo propio y se borran al terminar; no se tocan los usuarios del seed de
/// desarrollo.
/// </summary>
public sealed class IdentidadPostgresTests : IAsyncLifetime
{
    private const string VariableConexion = "DISTRIBUIDORA_TEST_CONNECTION";
    private const string Pepper = "pepper-de-prueba";
    private const string Password = "PasswordDePrueba1";

    private readonly string prefijo = $"IT{Guid.NewGuid():N}"[..10].ToUpperInvariant();
    private NpgsqlDataSource? dataSource;

    private bool HayBase => dataSource is not null;

    public Task InitializeAsync()
    {
        var cadena = Environment.GetEnvironmentVariable(VariableConexion);
        if (!string.IsNullOrWhiteSpace(cadena))
        {
            dataSource = NpgsqlDataSource.Create(cadena);
        }

        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        if (dataSource is null)
        {
            return;
        }

        await using (var limpieza = dataSource.CreateCommand($"""
            DELETE FROM sesiones_usuario WHERE id_usuario IN (
                SELECT id_usuario FROM usuarios WHERE nombre_usuario LIKE '{prefijo}%');
            DELETE FROM usuarios WHERE nombre_usuario LIKE '{prefijo}%';
            DELETE FROM roles WHERE codigo LIKE '{prefijo}%';
            """))
        {
            await limpieza.ExecuteNonQueryAsync();
        }

        await dataSource.DisposeAsync();
    }

    private static string GenerarHash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var derivado = Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(password + Pepper),
            salt,
            100_000,
            HashAlgorithmName.SHA256,
            32);

        return $"PBKDF2-SHA256$100000${Convert.ToBase64String(salt)}${Convert.ToBase64String(derivado)}";
    }

    private async Task<int> CrearUsuarioAsync(string sufijo, bool usuarioActivo, bool rolActivo)
    {
        await using var comando = dataSource!.CreateCommand("""
            WITH rol AS (
                INSERT INTO roles (codigo, nombre, activo)
                VALUES (@codigoRol, 'Rol de prueba', @rolActivo)
                RETURNING id_rol
            )
            INSERT INTO usuarios (id_rol, email, nombre_usuario, password_hash, activo)
            SELECT rol.id_rol, @email, @usuario, @hash, @usuarioActivo FROM rol
            RETURNING id_usuario;
            """);
        comando.Parameters.AddWithValue("codigoRol", $"{prefijo}{sufijo}");
        comando.Parameters.AddWithValue("rolActivo", rolActivo);
        comando.Parameters.AddWithValue("email", $"{prefijo}{sufijo}@prueba.local".ToLowerInvariant());
        comando.Parameters.AddWithValue("usuario", $"{prefijo}{sufijo}");
        comando.Parameters.AddWithValue("hash", GenerarHash(Password));
        comando.Parameters.AddWithValue("usuarioActivo", usuarioActivo);

        return (int)(await comando.ExecuteScalarAsync())!;
    }

    private AuthenticationService CrearAutenticacion()
    {
        var verificador = new PasswordHashVerifier(Options.Create(new PasswordHashingOptions
        {
            Algorithm = "PBKDF2-HMAC-SHA256",
            Iterations = 100_000,
            Pepper = Pepper
        }));

        return new AuthenticationService(
            new NpgsqlUserAuthenticationRepository(dataSource!),
            verificador,
            new SystemClock());
    }

    /// <summary>
    /// Caso de control. Sin esto, las pruebas de rechazo podrían pasar por un
    /// hash mal construido en lugar de por la regla que dicen verificar.
    /// </summary>
    [Fact]
    public async Task UnUsuarioActivoConRolActivoSeAutentica()
    {
        if (!HayBase)
        {
            return;
        }

        await CrearUsuarioAsync("OK", usuarioActivo: true, rolActivo: true);

        var usuario = await CrearAutenticacion().AuthenticateAsync($"{prefijo}OK", Password);

        Assert.NotNull(usuario);
        Assert.True(usuario!.UsuarioActivo);
        Assert.True(usuario.RolActivo);
    }

    [Fact]
    public async Task UnUsuarioInactivoNoSeAutentica()
    {
        if (!HayBase)
        {
            return;
        }

        await CrearUsuarioAsync("INA", usuarioActivo: false, rolActivo: true);

        Assert.Null(await CrearAutenticacion().AuthenticateAsync($"{prefijo}INA", Password));
    }

    [Fact]
    public async Task UnUsuarioConRolInactivoNoSeAutentica()
    {
        if (!HayBase)
        {
            return;
        }

        await CrearUsuarioAsync("ROL", usuarioActivo: true, rolActivo: false);

        Assert.Null(await CrearAutenticacion().AuthenticateAsync($"{prefijo}ROL", Password));
    }

    [Fact]
    public async Task UnPasswordIncorrectoNoSeAutenticaAunqueElUsuarioEsteActivo()
    {
        if (!HayBase)
        {
            return;
        }

        await CrearUsuarioAsync("PWD", usuarioActivo: true, rolActivo: true);

        Assert.Null(await CrearAutenticacion().AuthenticateAsync($"{prefijo}PWD", "otra-cosa"));
    }

    /// <summary>
    /// Dos renovaciones simultáneas con el mismo refresh token. Solo una puede
    /// rotar; la otra es una reutilización y debe revocar toda la familia.
    ///
    /// La prueba tiene filo: quitando el <c>FOR UPDATE OF s</c> del repositorio
    /// falla en cuatro de cada seis corridas, porque ambas renovaciones leen la
    /// fila antes de que ninguna la marque como usada y rotan las dos. Es una
    /// carrera real, así que no la detecta el cien por ciento de las veces;
    /// conviene no relajar la aserción de que rota como máximo una.
    /// </summary>
    [Fact]
    public async Task DosRotacionesSimultaneasDelMismoTokenRevocanLaFamilia()
    {
        if (!HayBase)
        {
            return;
        }

        var idUsuario = await CrearUsuarioAsync("SES", usuarioActivo: true, rolActivo: true);
        var servicio = CrearSesiones();

        var inicio = await servicio.StartAsync(new AuthenticatedUser(
            idUsuario,
            $"{prefijo}SES",
            $"{prefijo}ses@prueba.local",
            "no-usado",
            true,
            $"{prefijo}SES",
            true));

        var resultados = await Task.WhenAll(
            servicio.RefreshAsync(inicio.RefreshToken),
            servicio.RefreshAsync(inicio.RefreshToken));

        var rotadas = resultados.Count(r => r.Status == SessionRotationStatus.Rotated);
        Assert.True(
            rotadas <= 1,
            $"El mismo refresh token rotó {rotadas} veces: la sesión se duplicó.");

        // Sea cual sea el orden, la familia queda revocada y ningún token
        // emitido en la carrera sigue sirviendo.
        foreach (var resultado in resultados.Where(r => r.RefreshToken is not null))
        {
            var posterior = await servicio.RefreshAsync(resultado.RefreshToken);
            Assert.NotEqual(SessionRotationStatus.Rotated, posterior.Status);
        }

        // El token original sigue registrado, revocado. Presentarlo otra vez se
        // reconoce como reutilización, no como token desconocido: la sesión
        // conserva la evidencia de lo que pasó.
        Assert.Equal(
            SessionRotationStatus.Reused,
            (await servicio.RefreshAsync(inicio.RefreshToken)).Status);

        await using var comando = dataSource!.CreateCommand(
            "SELECT count(*) FILTER (WHERE fecha_revocacion IS NULL) FROM sesiones_usuario WHERE id_usuario = @id;");
        comando.Parameters.AddWithValue("id", idUsuario);
        Assert.Equal(0L, Convert.ToInt64(await comando.ExecuteScalarAsync()));
    }

    private SessionService CrearSesiones()
    {
        return new SessionService(
            new NpgsqlUserSessionRepository(dataSource!),
            new CryptographicRefreshTokenGenerator(),
            new Sha256RefreshTokenHasher(),
            Options.Create(new SessionConfiguration
            {
                RefreshInactivityDays = 7,
                RefreshAbsoluteDays = 30,
                CleanupIntervalMinutes = 60,
                SessionRetentionDays = 30
            }),
            new SystemClock(),
            NullLogger<SessionService>.Instance);
    }
}
