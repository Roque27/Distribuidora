using Distribuidora.Backend.Catalogo;
using Distribuidora.Backend.Produccion;
using Xunit;

namespace Distribuidora.Backend.Tests;

/// <summary>
/// La aritmética de escalar una receta. Sin base: una receta y dos números
/// alcanzan, y los casos que importan son de redondeo y de borde.
/// </summary>
public sealed class EscaladoTests
{
    private static readonly UnidadMedida Kilogramo =
        new(1, 1, "MASA", "KG", "Kilogramo", "kg", 1m, 3, true, true);

    private static readonly UnidadMedida Unidad =
        new(2, 2, "CONTEO", "UN", "Unidad", "u", 1m, 0, true, true);

    /// <summary>
    /// El ejemplo de la historia: un lote rinde 12 unidades de facturas y consume
    /// 1,000 kg de harina, 0,300 de manteca y 0,200 de azúcar.
    /// </summary>
    private static VersionDeReceta Facturas(decimal salida = 12m)
    {
        return new VersionDeReceta(
            IdRecetaVersion: 1,
            IdReceta: 1,
            Version: 1,
            Estado: EstadosReceta.Activa,
            CantidadSalida: salida,
            CantidadMinima: 12m,
            Incremento: 6m,
            VigenciaDesde: DateTimeOffset.UtcNow,
            VigenciaHasta: null,
            Insumos: new[]
            {
                new InsumoDeReceta(10, "HAR", "Harina", 1.000m, "kg", 3),
                new InsumoDeReceta(11, "MAN", "Manteca", 0.300m, "kg", 3),
                new InsumoDeReceta(12, "AZU", "Azúcar", 0.200m, "kg", 3),
            });
    }

    [Fact]
    public void UnLoteEnteroPideExactamenteLoQueDiceLaReceta()
    {
        var escalado = Escalado.Escalar(Facturas(), 12m);

        Assert.True(escalado.EsExito, escalado.Mensaje);
        Assert.Equal(
            new[] { 1.000m, 0.300m, 0.200m },
            escalado.Valor!.Select(par => par.Requerido).ToArray());
    }

    [Fact]
    public void MedioLoteEscalaCadaInsumoALaMitad()
    {
        var escalado = Escalado.Escalar(Facturas(), 6m);

        Assert.True(escalado.EsExito, escalado.Mensaje);
        Assert.Equal(
            new[] { 0.500m, 0.150m, 0.100m },
            escalado.Valor!.Select(par => par.Requerido).ToArray());
    }

    /// <summary>
    /// El redondeo es por insumo y a la precisión de su unidad base. Un tercio de
    /// lote pide 0,1 de manteca exacto, pero 0,0666… de azúcar, que en kilogramos
    /// con tres decimales es 0,067.
    /// </summary>
    [Fact]
    public void ElRedondeoEsPorInsumoYALaPrecisionDeSuUnidad()
    {
        var escalado = Escalado.Escalar(Facturas(), 4m);

        Assert.True(escalado.EsExito, escalado.Mensaje);

        var requeridos = escalado.Valor!.ToDictionary(
            par => par.Insumo.NombreProducto, par => par.Requerido);

        Assert.Equal(0.333m, requeridos["Harina"]);
        Assert.Equal(0.100m, requeridos["Manteca"]);
        Assert.Equal(0.067m, requeridos["Azúcar"]);
    }

    /// <summary>
    /// A una escala suficientemente chica, un insumo redondea a cero. Fabricar
    /// igual produciría un lote que dice haber usado algo que no usó, así que se
    /// rechaza en lugar de consumir cero.
    /// </summary>
    [Fact]
    public void UnInsumoQueRedondeaACeroRechazaLaEscala()
    {
        var receta = Facturas(salida: 1_000_000m);

        var escalado = Escalado.Escalar(receta, 1m);

        Assert.False(escalado.EsExito);
        Assert.Equal(ErroresProduccion.EscalaInvalida, escalado.Codigo);
        Assert.Contains("Harina", escalado.Mensaje, StringComparison.Ordinal);
    }

    [Fact]
    public void UnaRecetaSinInsumosNoEscala()
    {
        var receta = Facturas() with { Insumos = Array.Empty<InsumoDeReceta>() };

        var escalado = Escalado.Escalar(receta, 12m);

        Assert.False(escalado.EsExito);
        Assert.Equal(ErroresProduccion.SinInsumos, escalado.Codigo);
    }

    [Theory]
    [InlineData(12, true)]   // el mínimo
    [InlineData(18, true)]   // mínimo más un incremento
    [InlineData(6, false)]   // por debajo del mínimo
    [InlineData(15, false)]  // fuera del incremento
    public void LaCantidadRespetaElMinimoYElIncremento(int cantidad, bool esperado)
    {
        Assert.Equal(
            esperado,
            Escalado.EsCantidadFabricable(cantidad, Facturas(), Unidad));
    }

    /// <summary>
    /// Una receta que rinde en masa se escala igual, pero su cantidad se valida
    /// con la precisión del kilogramo y no con la de una unidad contable.
    /// </summary>
    [Fact]
    public void UnaRecetaQueRindeEnMasaAdmiteCantidadesConDecimales()
    {
        var mezcla = new VersionDeReceta(
            1, 1, 1, EstadosReceta.Activa,
            CantidadSalida: 5.000m,
            CantidadMinima: 2.500m,
            Incremento: 0.500m,
            DateTimeOffset.UtcNow,
            null,
            new[] { new InsumoDeReceta(20, "ALM", "Almendras", 3.000m, "kg", 3) });

        Assert.True(Escalado.EsCantidadFabricable(3.500m, mezcla, Kilogramo));
        Assert.False(Escalado.EsCantidadFabricable(3.250m, mezcla, Kilogramo));

        var escalado = Escalado.Escalar(mezcla, 2.500m);

        Assert.True(escalado.EsExito, escalado.Mensaje);
        Assert.Equal(1.500m, Assert.Single(escalado.Valor!).Requerido);
    }

    /// <summary>
    /// El factor no se redondea: redondearlo arrastraría el error a todos los
    /// insumos a la vez, en lugar de dejarlo en el último decimal de cada uno.
    /// </summary>
    [Fact]
    public void ElFactorNoSeRedondea()
    {
        var factor = Escalado.Factor(1m, 3m);

        Assert.NotEqual(0.333m, factor);
        Assert.True(factor > 0.3333m);
    }
}
