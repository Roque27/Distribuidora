using Distribuidora.Backend.Catalogo;
using Xunit;

namespace Distribuidora.Backend.Tests;

/// <summary>
/// Fija la regla monetaria de la decisión D001. Estas pruebas existen para que
/// un cambio de criterio de redondeo no pase inadvertido: la diferencia entre
/// al par y hacia afuera es de un centavo y no rompe ninguna otra prueba.
/// </summary>
public sealed class CatalogoImportesTests
{
    [Fact]
    public void LaMonedaDeLaInstalacionUsaDosDecimales()
    {
        Assert.Equal(2, Importes.Decimales);
    }

    /// <summary>
    /// El medio centavo se resuelve hacia el dígito par. Con redondeo hacia
    /// afuera, 2,125 daría 2,13 y 2,135 daría 2,14: los dos casos se irían para
    /// arriba y el error se acumularía siempre en la misma dirección.
    /// </summary>
    [Theory]
    [InlineData(2.125, 2.12)]
    [InlineData(2.135, 2.14)]
    [InlineData(0.005, 0.00)]
    [InlineData(0.015, 0.02)]
    [InlineData(-2.125, -2.12)]
    [InlineData(-2.135, -2.14)]
    public void ElMedioCentavoSeRedondeaAlPar(decimal valor, decimal esperado)
    {
        Assert.Equal(esperado, Importes.Redondear(valor));
    }

    [Theory]
    [InlineData(2.124, 2.12)]
    [InlineData(2.126, 2.13)]
    [InlineData(1000, 1000.00)]
    public void LoQueNoEsMedioCentavoSeRedondeaAlMasCercano(decimal valor, decimal esperado)
    {
        Assert.Equal(esperado, Importes.Redondear(valor));
    }

    /// <summary>
    /// Un subtotal se redondea una sola vez. Redondear el precio unitario antes
    /// de multiplicar produce otro importe, y esa es exactamente la diferencia
    /// que la regla evita.
    /// </summary>
    [Fact]
    public void ElRedondeoSeAplicaSobreElSubtotalYNoSobreCadaFactor()
    {
        const decimal cantidad = 3m;
        const decimal precio = 1.005m;

        var unaSolaVez = Importes.Redondear(cantidad * precio);
        var encadenado = Importes.Redondear(cantidad * Importes.Redondear(precio));

        Assert.Equal(3.02m, unaSolaVez);
        Assert.Equal(3.00m, encadenado);
        Assert.NotEqual(unaSolaVez, encadenado);
    }

    [Theory]
    [InlineData(120.50, true)]
    [InlineData(120, true)]
    [InlineData(120.505, false)]
    [InlineData(0.001, false)]
    public void UnImporteFueraDeEscalaSeDetectaEnLugarDeRedondearse(decimal valor, bool esperado)
    {
        Assert.Equal(esperado, Importes.RespetaPrecision(valor));
    }
}
