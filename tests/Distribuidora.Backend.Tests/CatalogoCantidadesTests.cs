using Distribuidora.Backend.Catalogo;
using Xunit;

namespace Distribuidora.Backend.Tests;

public sealed class CatalogoCantidadesTests
{
    private static readonly UnidadMedida Unidad =
        new(1, 1, TiposMedicion.Cantidad, "UNIDAD", "Unidad", "u", 1m, 0, true, true);

    private static readonly UnidadMedida Kilogramo =
        new(2, 2, TiposMedicion.Masa, "KILOGRAMO", "Kilogramo", "kg", 1m, 3, true, true);

    private static readonly UnidadMedida Gramo =
        new(3, 2, TiposMedicion.Masa, "GRAMO", "Gramo", "g", 0.001m, 3, false, true);

    private static readonly UnidadMedida Litro =
        new(4, 3, TiposMedicion.Volumen, "LITRO", "Litro", "L", 1m, 3, true, true);

    private static readonly UnidadMedida Mililitro =
        new(5, 3, TiposMedicion.Volumen, "MILILITRO", "Mililitro", "ml", 0.001m, 3, false, true);

    [Theory]
    [InlineData(500, 0.500)]
    [InlineData(1500, 1.500)]
    [InlineData(1, 0.001)]
    public void ConvierteGramosAKilogramosSinPerdida(decimal gramos, decimal esperado)
    {
        Assert.Equal(esperado, Cantidades.Convertir(gramos, Gramo, Kilogramo));
    }

    [Fact]
    public void ConvierteMililitrosALitros()
    {
        Assert.Equal(1.500m, Cantidades.Convertir(1500m, Mililitro, Litro));
    }

    [Fact]
    public void ConvierteEnAmbosSentidos()
    {
        Assert.Equal(2500m, Cantidades.Convertir(2.5m, Kilogramo, Gramo));
    }

    [Fact]
    public void RechazaConversionEntreTiposDeMedicionDistintos()
    {
        Assert.Null(Cantidades.Convertir(1m, Kilogramo, Litro));
        Assert.Null(Cantidades.Convertir(1m, Unidad, Gramo));
    }

    [Theory]
    [InlineData("0.350", 3, true)]
    [InlineData("0.3505", 3, false)]
    [InlineData("2", 0, true)]
    [InlineData("2.5", 0, false)]
    public void ValidaPrecisionSinRedondear(string valor, int decimales, bool esperado)
    {
        Assert.Equal(esperado, Cantidades.RespetaPrecision(decimal.Parse(valor, System.Globalization.CultureInfo.InvariantCulture), decimales));
    }

    [Fact]
    public void CantidadBaseDeUnidadDebeSerEntera()
    {
        Assert.True(Cantidades.EsCantidadBaseValida(3m, Unidad));
        Assert.False(Cantidades.EsCantidadBaseValida(3.5m, Unidad));
        Assert.False(Cantidades.EsCantidadBaseValida(0m, Unidad));
    }

    [Theory]
    [InlineData("0.100", true)]
    [InlineData("0.350", true)]
    [InlineData("0.150", true)]
    [InlineData("0.370", false)]
    [InlineData("0.050", false)]
    public void ValidaCantidadAGranelContraMinimoEIncremento(string cantidad, bool esperado)
    {
        var valor = decimal.Parse(cantidad, System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal(esperado, Cantidades.EsCantidadGranelValida(valor, 0.100m, 0.050m, Kilogramo));
    }

    [Fact]
    public void NoRedondeaUnaCantidadFueraDelIncremento()
    {
        // 0,370 no se acepta ni se convierte silenciosamente en 0,350 o 0,400.
        Assert.False(Cantidades.EsCantidadGranelValida(0.370m, 0.100m, 0.050m, Kilogramo));
    }

    [Fact]
    public void CalculaElFactorDeUnPackDeSeisUnidades()
    {
        Assert.Equal(6m, Cantidades.CalcularFactorBase(6m, Unidad, Unidad));
    }

    [Fact]
    public void CalculaElFactorDeUnaBolsaDeQuinientosGramos()
    {
        Assert.Equal(0.500m, Cantidades.CalcularFactorBase(500m, Gramo, Kilogramo));
    }

    [Fact]
    public void RechazaFactorDeCantidadNoPositiva()
    {
        Assert.Null(Cantidades.CalcularFactorBase(0m, Unidad, Unidad));
        Assert.Null(Cantidades.CalcularFactorBase(-1m, Unidad, Unidad));
    }

    [Fact]
    public void RechazaFactorEntreTiposIncompatibles()
    {
        Assert.Null(Cantidades.CalcularFactorBase(500m, Gramo, Litro));
    }
}

public sealed class CatalogoNormalizacionTests
{
    [Theory]
    [InlineData("  GAS500  ", "GAS500")]
    [InlineData("gas  500", "gas 500")]
    [InlineData("\tGas\n500 ", "Gas 500")]
    public void NormalizaRecortandoYColapsandoEspacios(string entrada, string esperado)
    {
        Assert.Equal(esperado, Normalizacion.Codigo(entrada));
    }

    [Theory]
    [InlineData("  gas500  ", "GAS500")]
    [InlineData("Gas  500", "GAS 500")]
    public void LaClaveCoincideConElIndiceFuncionalDelMotor(string entrada, string esperado)
    {
        Assert.Equal(esperado, Normalizacion.Clave(entrada));
    }

    [Fact]
    public void DosEscriturasDelMismoCodigoCompartenClave()
    {
        Assert.Equal(Normalizacion.Clave("  gas500 "), Normalizacion.Clave("GAS500"));
    }
}
