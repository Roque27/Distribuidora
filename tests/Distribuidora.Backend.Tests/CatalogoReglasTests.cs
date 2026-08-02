using Distribuidora.Backend.Catalogo;
using Xunit;

namespace Distribuidora.Backend.Tests;

public sealed class CatalogoReglasTests
{
    private static readonly UnidadMedida Unidad =
        new(1, 1, TiposMedicion.Cantidad, "UNIDAD", "Unidad", "u", 1m, 0, true, true);

    private static readonly UnidadMedida Kilogramo =
        new(2, 2, TiposMedicion.Masa, "KILOGRAMO", "Kilogramo", "kg", 1m, 3, true, true);

    private static readonly UnidadMedida Gramo =
        new(3, 2, TiposMedicion.Masa, "GRAMO", "Gramo", "g", 0.001m, 3, false, true);

    private static Producto CrearProducto(
        string tipoFisico,
        int idUnidadBase,
        bool comprable = false,
        bool vendible = true,
        bool elaborable = false,
        bool ventaGranel = false,
        decimal? minimo = null,
        decimal? incremento = null,
        string estado = EstadosProducto.Borrador)
    {
        return new Producto(
            1,
            "COD",
            "Producto",
            1,
            null,
            idUnidadBase,
            tipoFisico,
            comprable,
            vendible,
            elaborable,
            estado,
            ventaGranel,
            minimo,
            incremento);
    }

    private static Presentacion CrearPresentacion(
        int id,
        string? nivel,
        decimal factorBase,
        bool venta = true,
        bool compra = false,
        bool activo = true)
    {
        return new Presentacion(
            id,
            1,
            $"SKU{id}",
            $"Presentacion {id}",
            nivel,
            factorBase,
            1,
            factorBase,
            compra,
            venta,
            factorBase == 1m,
            false,
            false,
            false,
            activo);
    }

    [Fact]
    public void ProductoUnitarioEmpaquetadoExigeUnidadBaseDeCantidad()
    {
        var producto = CrearProducto(TiposFisicos.UnitarioEmpaquetado, Kilogramo.IdUnidad);

        var resultado = ReglasProducto.ValidarConfiguracion(producto, Kilogramo);

        Assert.False(resultado.EsExito);
        Assert.Equal(ErroresCatalogo.DimensionIncompatible, resultado.Codigo);
    }

    [Fact]
    public void ProductoAGranelExigeUnidadBaseDeMasaOVolumen()
    {
        var producto = CrearProducto(TiposFisicos.Granel, Unidad.IdUnidad);

        var resultado = ReglasProducto.ValidarConfiguracion(producto, Unidad);

        Assert.False(resultado.EsExito);
        Assert.Equal(ErroresCatalogo.DimensionIncompatible, resultado.Codigo);
    }

    [Fact]
    public void ProductoAGranelValidoAceptaMinimoEIncremento()
    {
        var producto = CrearProducto(
            TiposFisicos.Granel,
            Kilogramo.IdUnidad,
            ventaGranel: true,
            minimo: 0.100m,
            incremento: 0.050m);

        Assert.True(ReglasProducto.ValidarConfiguracion(producto, Kilogramo).EsExito);
    }

    [Fact]
    public void VentaAGranelSinMinimoNoSeAcepta()
    {
        var producto = CrearProducto(TiposFisicos.Granel, Kilogramo.IdUnidad, ventaGranel: true);

        var resultado = ReglasProducto.ValidarConfiguracion(producto, Kilogramo);

        Assert.False(resultado.EsExito);
        Assert.Equal(ErroresCatalogo.ConfiguracionIncompleta, resultado.Codigo);
    }

    [Fact]
    public void UnProductoSimpleNoHabilitaVentaVariableAGranel()
    {
        var producto = CrearProducto(
            TiposFisicos.Simple,
            Kilogramo.IdUnidad,
            ventaGranel: true,
            minimo: 0.100m,
            incremento: 0.050m);

        var resultado = ReglasProducto.ValidarConfiguracion(producto, Kilogramo);

        Assert.False(resultado.EsExito);
        Assert.Equal(ErroresCatalogo.ConfiguracionIncompleta, resultado.Codigo);
    }

    [Fact]
    public void MinimoConMasDecimalesQueLaUnidadSeRechaza()
    {
        var producto = CrearProducto(
            TiposFisicos.Granel,
            Kilogramo.IdUnidad,
            ventaGranel: true,
            minimo: 0.1005m,
            incremento: 0.050m);

        var resultado = ReglasProducto.ValidarConfiguracion(producto, Kilogramo);

        Assert.False(resultado.EsExito);
        Assert.Equal(ErroresCatalogo.PrecisionInvalida, resultado.Codigo);
    }

    [Fact]
    public void ActivarExigeAlMenosUnaCapacidadOperativa()
    {
        var producto = CrearProducto(TiposFisicos.Simple, Unidad.IdUnidad, vendible: false);

        var resultado = ReglasProducto.ValidarActivacion(producto, Unidad, Array.Empty<Presentacion>());

        Assert.False(resultado.EsExito);
        Assert.Equal(ErroresCatalogo.ConfiguracionIncompleta, resultado.Codigo);
    }

    [Fact]
    public void ActivarUnProductoVendibleSinModalidadSeRechaza()
    {
        var producto = CrearProducto(TiposFisicos.Simple, Unidad.IdUnidad);

        var resultado = ReglasProducto.ValidarActivacion(producto, Unidad, Array.Empty<Presentacion>());

        Assert.False(resultado.EsExito);
        Assert.Equal(ErroresCatalogo.ConfiguracionIncompleta, resultado.Codigo);
    }

    [Fact]
    public void ActivarUnProductoComprableSinPresentacionDeCompraSeRechaza()
    {
        var producto = CrearProducto(TiposFisicos.Simple, Unidad.IdUnidad, comprable: true, vendible: false);
        var soloVenta = new[] { CrearPresentacion(1, null, 1m, venta: true, compra: false) };

        var resultado = ReglasProducto.ValidarActivacion(producto, Unidad, soloVenta);

        Assert.False(resultado.EsExito);
        Assert.Equal(ErroresCatalogo.ConfiguracionIncompleta, resultado.Codigo);
    }

    [Fact]
    public void UnaPresentacionInactivaNoHabilitaLaActivacion()
    {
        var producto = CrearProducto(TiposFisicos.Simple, Unidad.IdUnidad);
        var inactiva = new[] { CrearPresentacion(1, null, 1m, venta: true, activo: false) };

        Assert.False(ReglasProducto.ValidarActivacion(producto, Unidad, inactiva).EsExito);
    }

    [Fact]
    public void UnProductoAGranelSeActivaSinPresentacionDeVenta()
    {
        var producto = CrearProducto(
            TiposFisicos.Granel,
            Kilogramo.IdUnidad,
            ventaGranel: true,
            minimo: 0.100m,
            incremento: 0.050m);

        Assert.True(ReglasProducto.ValidarActivacion(producto, Kilogramo, Array.Empty<Presentacion>()).EsExito);
    }

    [Fact]
    public void UnProductoInactivoNoSeReactivaPorEstaOperacion()
    {
        var producto = CrearProducto(TiposFisicos.Simple, Unidad.IdUnidad, estado: EstadosProducto.Inactivo);

        var resultado = ReglasProducto.ValidarActivacion(producto, Unidad, Array.Empty<Presentacion>());

        Assert.False(resultado.EsExito);
        Assert.Equal(ErroresCatalogo.TransicionInvalida, resultado.Codigo);
    }

    [Fact]
    public void LaPresentacionCalculaSuFactorHaciaLaUnidadBase()
    {
        var producto = CrearProducto(TiposFisicos.Granel, Kilogramo.IdUnidad);
        var request = new PresentacionRequest
        {
            Sku = "BOLSA500",
            Nombre = "Bolsa 500 g",
            CantidadContenida = 500m,
            IdUnidadContenida = Gramo.IdUnidad
        };

        var resultado = ReglasPresentacion.ValidarYCalcularFactor(producto, request, Kilogramo, Gramo);

        Assert.True(resultado.EsExito);
        Assert.Equal(0.500m, resultado.Valor);
    }

    [Fact]
    public void UnaPresentacionDeOtroTipoDeMedicionSeRechaza()
    {
        var producto = CrearProducto(TiposFisicos.Simple, Unidad.IdUnidad);
        var request = new PresentacionRequest
        {
            Sku = "X",
            Nombre = "X",
            CantidadContenida = 500m,
            IdUnidadContenida = Gramo.IdUnidad
        };

        var resultado = ReglasPresentacion.ValidarYCalcularFactor(producto, request, Unidad, Gramo);

        Assert.False(resultado.EsExito);
        Assert.Equal(ErroresCatalogo.DimensionIncompatible, resultado.Codigo);
    }

    [Fact]
    public void LaPresentacionBaseDebeEquivalerAUnaUnidadBase()
    {
        var producto = CrearProducto(TiposFisicos.Simple, Unidad.IdUnidad);
        var request = new PresentacionRequest
        {
            Sku = "PACK6",
            Nombre = "Pack x6",
            CantidadContenida = 6m,
            IdUnidadContenida = Unidad.IdUnidad,
            EsBase = true
        };

        var resultado = ReglasPresentacion.ValidarYCalcularFactor(producto, request, Unidad, Unidad);

        Assert.False(resultado.EsExito);
        Assert.Equal(ErroresCatalogo.ConfiguracionIncompleta, resultado.Codigo);
    }

    [Fact]
    public void ElNivelDeEmpaqueSoloAplicaAProductosUnitariosEmpaquetados()
    {
        var producto = CrearProducto(TiposFisicos.Simple, Unidad.IdUnidad);
        var request = new PresentacionRequest
        {
            Sku = "CAJA",
            Nombre = "Caja",
            CantidadContenida = 12m,
            IdUnidadContenida = Unidad.IdUnidad,
            Nivel = NivelesPresentacion.Caja
        };

        var resultado = ReglasPresentacion.ValidarYCalcularFactor(producto, request, Unidad, Unidad);

        Assert.False(resultado.EsExito);
        Assert.Equal(ErroresCatalogo.ConfiguracionIncompleta, resultado.Codigo);
    }

    [Fact]
    public void SoloPuedeAbrirseUnaPresentacionQueSeControlaCerrada()
    {
        var producto = CrearProducto(TiposFisicos.Simple, Unidad.IdUnidad);
        var request = new PresentacionRequest
        {
            Sku = "U",
            Nombre = "Unidad",
            CantidadContenida = 1m,
            IdUnidadContenida = Unidad.IdUnidad,
            PermiteApertura = true
        };

        Assert.False(ReglasPresentacion.ValidarYCalcularFactor(producto, request, Unidad, Unidad).EsExito);
    }

    [Fact]
    public void LaComposicionValidaConciliaConLosFactores()
    {
        var producto = CrearProducto(TiposFisicos.UnitarioEmpaquetado, Unidad.IdUnidad);
        var caja = CrearPresentacion(1, NivelesPresentacion.Caja, 200m);
        var blister = CrearPresentacion(2, NivelesPresentacion.Blister, 10m);

        Assert.True(ReglasPresentacion.ValidarComposicion(producto, caja, blister, 20m).EsExito);
    }

    [Fact]
    public void LaComposicionQueNoConciliaSeRechaza()
    {
        var producto = CrearProducto(TiposFisicos.UnitarioEmpaquetado, Unidad.IdUnidad);
        var caja = CrearPresentacion(1, NivelesPresentacion.Caja, 200m);
        var blister = CrearPresentacion(2, NivelesPresentacion.Blister, 10m);

        var resultado = ReglasPresentacion.ValidarComposicion(producto, caja, blister, 15m);

        Assert.False(resultado.EsExito);
        Assert.Equal(ErroresCatalogo.ComposicionInvalida, resultado.Codigo);
    }

    [Fact]
    public void UnBlisterNoPuedeContenerUnaCaja()
    {
        var producto = CrearProducto(TiposFisicos.UnitarioEmpaquetado, Unidad.IdUnidad);
        var blister = CrearPresentacion(1, NivelesPresentacion.Blister, 10m);
        var caja = CrearPresentacion(2, NivelesPresentacion.Caja, 200m);

        Assert.False(ReglasPresentacion.ValidarComposicion(producto, blister, caja, 1m).EsExito);
    }

    [Fact]
    public void UnaUnidadNoComponeNada()
    {
        var producto = CrearProducto(TiposFisicos.UnitarioEmpaquetado, Unidad.IdUnidad);
        var unidadPresentacion = CrearPresentacion(1, NivelesPresentacion.Unidad, 1m);
        var otra = CrearPresentacion(2, NivelesPresentacion.Unidad, 1m);

        Assert.False(ReglasPresentacion.ValidarComposicion(producto, unidadPresentacion, otra, 1m).EsExito);
    }

    [Fact]
    public void LaCantidadDeLaComposicionDebeSerEntera()
    {
        var producto = CrearProducto(TiposFisicos.UnitarioEmpaquetado, Unidad.IdUnidad);
        var caja = CrearPresentacion(1, NivelesPresentacion.Caja, 15m);
        var blister = CrearPresentacion(2, NivelesPresentacion.Blister, 10m);

        var resultado = ReglasPresentacion.ValidarComposicion(producto, caja, blister, 1.5m);

        Assert.False(resultado.EsExito);
        Assert.Equal(ErroresCatalogo.ComposicionInvalida, resultado.Codigo);
    }

    [Fact]
    public void SoloUnProductoUnitarioEmpaquetadoDeclaraComposicion()
    {
        var producto = CrearProducto(TiposFisicos.Simple, Unidad.IdUnidad);
        var caja = CrearPresentacion(1, NivelesPresentacion.Caja, 200m);
        var blister = CrearPresentacion(2, NivelesPresentacion.Blister, 10m);

        Assert.False(ReglasPresentacion.ValidarComposicion(producto, caja, blister, 20m).EsExito);
    }
}
