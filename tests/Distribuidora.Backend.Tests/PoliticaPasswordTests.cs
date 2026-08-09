using Distribuidora.Backend.Configuration;
using Distribuidora.Backend.Identity;
using Microsoft.Extensions.Options;
using Xunit;

namespace Distribuidora.Backend.Tests;

public sealed class PoliticaPasswordTests
{
    [Theory]
    [InlineData("Cambio2026")]
    [InlineData("aA1bbbbb")]
    public void AceptaLosPasswordsQueCumplenLaPolitica(string password)
    {
        Assert.True(PoliticaPassword.EsValido(password));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Corto1A")]          // siete caracteres
    [InlineData("sinmayuscula1")]
    [InlineData("SINMINUSCULA1")]
    [InlineData("SinDigitoAqui")]
    public void RechazaLosQueNoCumplen(string password)
    {
        Assert.False(PoliticaPassword.EsValido(password));
        Assert.NotNull(PoliticaPassword.Describir(password));
    }

    [Fact]
    public void ElMotivoDelRechazoNoRepiteElPassword()
    {
        const string Password = "secreto";

        var motivo = PoliticaPassword.Describir(Password);

        Assert.NotNull(motivo);
        Assert.DoesNotContain(Password, motivo!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ElPasswordTemporalCumpleLaPoliticaQueSeLeVaAExigirDespues()
    {
        // Si el temporal no cumpliera la política, el usuario podría quedar sin
        // poder repetirlo y, peor, la generación estaría produciendo algo que el
        // propio sistema considera débil.
        for (var intento = 0; intento < 200; intento++)
        {
            Assert.True(PoliticaPassword.EsValido(PoliticaPassword.GenerarTemporal()));
        }
    }

    [Fact]
    public void ElPasswordTemporalNoUsaCaracteresQueSeConfundenAlDictarlo()
    {
        for (var intento = 0; intento < 200; intento++)
        {
            Assert.DoesNotContain(
                PoliticaPassword.GenerarTemporal(),
                caracter => caracter is '0' or 'O' or '1' or 'l' or 'I');
        }
    }

    [Fact]
    public void DosPasswordsTemporalesNoSeRepiten()
    {
        var generados = new HashSet<string>(StringComparer.Ordinal);

        for (var intento = 0; intento < 500; intento++)
        {
            Assert.True(generados.Add(PoliticaPassword.GenerarTemporal()));
        }
    }

    [Fact]
    public void ElHashGeneradoSeVerificaConElMismoVerificador()
    {
        var verificador = Verificador("pepper-de-prueba");

        var hash = verificador.Hash("Cambio2026");

        Assert.True(verificador.Verify("Cambio2026", hash));
        Assert.False(verificador.Verify("Cambio2027", hash));
    }

    [Fact]
    public void CadaHashLlevaSuPropioSalt()
    {
        var verificador = Verificador("pepper-de-prueba");

        var primero = verificador.Hash("Cambio2026");
        var segundo = verificador.Hash("Cambio2026");

        // Mismo password, hashes distintos: sin salt propio, dos usuarios con la
        // misma clave compartirían hash y una tabla precalculada los rompería a
        // los dos de una vez.
        Assert.NotEqual(primero, segundo);
        Assert.True(verificador.Verify("Cambio2026", primero));
        Assert.True(verificador.Verify("Cambio2026", segundo));
    }

    [Fact]
    public void UnHashGeneradoConOtroPepperNoVerifica()
    {
        var hash = Verificador("pepper-uno").Hash("Cambio2026");

        Assert.False(Verificador("pepper-dos").Verify("Cambio2026", hash));
    }

    [Fact]
    public void UnAlgoritmoDistintoNoProduceHashesQueNadiePuedaVerificar()
    {
        var verificador = new PasswordHashVerifier(Options.Create(new PasswordHashingOptions
        {
            Algorithm = "ALGO-INEXISTENTE",
            Iterations = 1_000,
            Pepper = "pepper"
        }));

        Assert.Throws<InvalidOperationException>(() => verificador.Hash("Cambio2026"));
    }

    private static PasswordHashVerifier Verificador(string pepper)
    {
        return new PasswordHashVerifier(Options.Create(new PasswordHashingOptions
        {
            Algorithm = "PBKDF2-HMAC-SHA256",
            Iterations = 1_000,
            Pepper = pepper
        }));
    }
}
