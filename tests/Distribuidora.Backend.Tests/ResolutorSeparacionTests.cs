using Distribuidora.Backend.Logistica;
using Xunit;

namespace Distribuidora.Backend.Tests;

/// <summary>
/// El cálculo de qué abrir para separar un renglón.
///
/// Va sin base de datos a propósito: acá no hay nada que el motor decida, y los
/// casos de borde -- cadenas de tres niveles, sobrantes que alcanzan para el
/// renglón siguiente, cantidades que no son múltiplos -- se cubren mucho mejor
/// enumerándolos que armando existencias reales una por una.
///
/// La cadena de las pruebas imita a la del producto de demostración:
/// unidad suelta, blíster de diez, caja de veinte blísteres.
/// </summary>
public sealed class ResolutorSeparacionTests
{
    private const int Unidad = 4;
    private const int Blister = 5;
    private const int Caja = 6;

    private static readonly Dictionary<int, NivelEmpaque> Cadena = new()
    {
        [Unidad] = new NivelEmpaque(Unidad, EsBase: true, FactorBase: 1m, IdPresentacionPadre: Blister, CantidadPorPadre: 10m),
        [Blister] = new NivelEmpaque(Blister, EsBase: false, FactorBase: 10m, IdPresentacionPadre: Caja, CantidadPorPadre: 20m),
        [Caja] = new NivelEmpaque(Caja, EsBase: false, FactorBase: 200m, IdPresentacionPadre: null, CantidadPorPadre: 0m)
    };

    [Fact]
    public void ElEmpaqueCerradoExactoSeUsaAntesQueAbrirNada()
    {
        var disponible = Disponible((Blister, 5m), (Caja, 3m));

        var plan = ResolutorSeparacion.Resolver(Cadena, disponible, Blister, 3m);

        Assert.True(plan.EsPosible);
        Assert.Empty(plan.Aperturas);
        Assert.Equal(2m, disponible[Blister]);

        // No se tocó la caja: abrir es irreversible y no hacía falta.
        Assert.Equal(3m, disponible[Caja]);
    }

    [Fact]
    public void LoSueltoSeUsaAntesQueAbrirUnEmpaque()
    {
        var disponible = Disponible((Unidad, 8m), (Blister, 4m));

        var plan = ResolutorSeparacion.Resolver(Cadena, disponible, Unidad, 8m);

        Assert.True(plan.EsPosible);
        Assert.Empty(plan.Aperturas);
        Assert.Equal(4m, disponible[Blister]);
    }

    [Fact]
    public void CuandoNoAlcanzaLoSueltoSeAbreElMinimoNecesario()
    {
        var disponible = Disponible((Unidad, 3m), (Blister, 5m));

        // Faltan siete: alcanza con abrir un solo blíster de diez.
        var plan = ResolutorSeparacion.Resolver(Cadena, disponible, Unidad, 10m);

        Assert.True(plan.EsPosible);
        var apertura = Assert.Single(plan.Aperturas);
        Assert.Equal(Blister, apertura.IdPresentacionPadre);
        Assert.Equal(1m, apertura.CantidadPadre);
        Assert.Equal(Unidad, apertura.IdPresentacionHija);
        Assert.True(apertura.HijaEsBase);

        // Quedan tres sueltas del blíster abierto y cuatro blísteres cerrados.
        Assert.Equal(3m, disponible[Unidad]);
        Assert.Equal(4m, disponible[Blister]);
    }

    /// <summary>
    /// El caso del depósito de demostración: solo cajas cerradas y un pedido de
    /// tres unidades. Hay que bajar dos escalones.
    /// </summary>
    [Fact]
    public void SoloConCajasCerradasSeAbreEnCascadaHastaLaUnidad()
    {
        var disponible = Disponible((Caja, 2m));

        var plan = ResolutorSeparacion.Resolver(Cadena, disponible, Unidad, 3m);

        Assert.True(plan.EsPosible);
        Assert.Equal(2, plan.Aperturas.Count);

        // El orden importa: primero la caja, que es lo que produce el blíster que
        // la segunda apertura necesita.
        Assert.Equal(Caja, plan.Aperturas[0].IdPresentacionPadre);
        Assert.Equal(1m, plan.Aperturas[0].CantidadPadre);
        Assert.Equal(Blister, plan.Aperturas[1].IdPresentacionPadre);
        Assert.Equal(1m, plan.Aperturas[1].CantidadPadre);

        Assert.Equal(1m, disponible[Caja]);
        Assert.Equal(19m, disponible[Blister]);
        Assert.Equal(7m, disponible[Unidad]);
    }

    /// <summary>
    /// Lo que sobra de una apertura sirve para el renglón siguiente. Sin esto, un
    /// pedido de tres unidades y después otro de tres abriría dos cajas.
    /// </summary>
    [Fact]
    public void ElSobranteDeUnaAperturaAlcanzaParaElRenglonSiguiente()
    {
        var disponible = Disponible((Caja, 2m));

        var primero = ResolutorSeparacion.Resolver(Cadena, disponible, Unidad, 3m);
        var segundo = ResolutorSeparacion.Resolver(Cadena, disponible, Unidad, 4m);

        Assert.True(primero.EsPosible);
        Assert.True(segundo.EsPosible);

        // El segundo no abre nada: se sirve de las siete que quedaron sueltas.
        Assert.Empty(segundo.Aperturas);
        Assert.Equal(3m, disponible[Unidad]);
        Assert.Equal(1m, disponible[Caja]);
    }

    [Fact]
    public void UnaCantidadQueNoEsMultiploAbreUnEmpaqueDeMas()
    {
        var disponible = Disponible((Blister, 3m));

        // Doce unidades no son dos blísteres justos: hacen falta dos, y sobran
        // ocho.
        var plan = ResolutorSeparacion.Resolver(Cadena, disponible, Unidad, 12m);

        Assert.True(plan.EsPosible);
        Assert.Equal(2m, Assert.Single(plan.Aperturas).CantidadPadre);
        Assert.Equal(8m, disponible[Unidad]);
        Assert.Equal(1m, disponible[Blister]);
    }

    [Fact]
    public void SinEmpaquesSuficientesNiAbriendoElPlanEsImposible()
    {
        var disponible = Disponible((Unidad, 2m), (Blister, 1m));

        var plan = ResolutorSeparacion.Resolver(Cadena, disponible, Unidad, 50m);

        Assert.False(plan.EsPosible);
        Assert.NotNull(plan.Motivo);

        // Un plan imposible no consume nada: no se abre a medias para después
        // descubrir que faltaba.
        Assert.Empty(plan.Aperturas);

        // Y la disponibilidad queda intacta. El intento consume niveles antes de
        // descubrir que el de más arriba no alcanzaba; si eso quedara escrito, el
        // renglón siguiente se resolvería contra un depósito que nunca existió.
        Assert.Equal(2m, disponible[Unidad]);
        Assert.Equal(1m, disponible[Blister]);
    }

    [Fact]
    public void UnPlanImposibleNoLeQuitaMercaderiaAlRenglonSiguiente()
    {
        var disponible = Disponible((Unidad, 2m), (Blister, 1m));

        Assert.False(ResolutorSeparacion.Resolver(Cadena, disponible, Unidad, 50m).EsPosible);

        // Las doce unidades que había siguen ahí: dos sueltas y un blíster.
        var plan = ResolutorSeparacion.Resolver(Cadena, disponible, Unidad, 12m);

        Assert.True(plan.EsPosible);
        Assert.Equal(0m, disponible[Unidad]);
    }

    [Fact]
    public void PedirUnaCajaEnteraNoAbreNadaSiLaHay()
    {
        var disponible = Disponible((Caja, 1m));

        var plan = ResolutorSeparacion.Resolver(Cadena, disponible, Caja, 1m);

        Assert.True(plan.EsPosible);
        Assert.Empty(plan.Aperturas);
        Assert.Equal(0m, disponible[Caja]);
    }

    [Fact]
    public void PedirMasCajasDeLasQueHayNoTienePadreAlQuePedirle()
    {
        var disponible = Disponible((Caja, 1m));

        var plan = ResolutorSeparacion.Resolver(Cadena, disponible, Caja, 2m);

        Assert.False(plan.EsPosible);
    }

    [Fact]
    public void UnaCantidadNoPositivaSeRechaza()
    {
        var disponible = Disponible((Caja, 5m));

        Assert.False(ResolutorSeparacion.Resolver(Cadena, disponible, Unidad, 0m).EsPosible);
        Assert.False(ResolutorSeparacion.Resolver(Cadena, disponible, Unidad, -1m).EsPosible);
    }

    [Fact]
    public void UnaModalidadAjenaAlProductoSeRechaza()
    {
        var disponible = Disponible((Caja, 5m));

        var plan = ResolutorSeparacion.Resolver(Cadena, disponible, 999, 1m);

        Assert.False(plan.EsPosible);
    }

    // ------------------------------------------- sustitucion por equivalencia

    /// <summary>
    /// El caso de la historia: un pedido de blíster sin ningún blíster cerrado ni
    /// caja que abrir, pero con unidades sueltas de sobra. Se cumple con las
    /// sueltas y queda marcado como sustitución.
    /// </summary>
    [Fact]
    public void UnBlisterSinBlisteresSeCumpleConUnidadesSueltas()
    {
        var disponible = Disponible((Unidad, 30m));

        var plan = ResolutorSeparacion.Resolver(Cadena, disponible, Blister, 2m);

        Assert.True(plan.EsPosible);
        Assert.True(plan.EsSustitucion);
        Assert.Empty(plan.Aperturas);

        // Dos blísteres de diez son veinte unidades.
        Assert.Equal(Unidad, plan.IdPresentacionEntregada);
        Assert.Equal(20m, plan.CantidadEntregada);
        Assert.Equal(10m, disponible[Unidad]);
    }

    [Fact]
    public void ElEmpaqueExactoSeUsaAntesQueLaSustitucion()
    {
        var disponible = Disponible((Blister, 2m), (Unidad, 30m));

        var plan = ResolutorSeparacion.Resolver(Cadena, disponible, Blister, 2m);

        Assert.True(plan.EsPosible);
        Assert.False(plan.EsSustitucion);
        Assert.Equal(Blister, plan.IdPresentacionEntregada);

        // Las sueltas no se tocaron.
        Assert.Equal(30m, disponible[Unidad]);
    }

    /// <summary>
    /// US011: entregar la presentación cerrada no equivale a fraccionar su
    /// contenido, porque es una modalidad comercial con precio propio. Cumplir
    /// una caja sellada con su contenido suelto sería vender otra cosa.
    /// </summary>
    [Fact]
    public void UnaModalidadQueSeControlaCerradaNoSeSustituye()
    {
        var cadena = new Dictionary<int, NivelEmpaque>(Cadena)
        {
            [Blister] = Cadena[Blister] with { ControlaCerrada = true }
        };

        var disponible = Disponible((Unidad, 30m));

        var plan = ResolutorSeparacion.Resolver(cadena, disponible, Blister, 2m);

        Assert.False(plan.EsPosible);
        Assert.Contains("cerrada", plan.Motivo!);

        // Y no consumió las sueltas.
        Assert.Equal(30m, disponible[Unidad]);
    }

    [Fact]
    public void LaSustitucionTambienPuedeNecesitarAbrir()
    {
        // Sin blísteres cerrados ni unidades sueltas, pero con una caja: se
        // sustituye por sueltas y para eso hay que abrir.
        var disponible = Disponible((Caja, 1m));

        var plan = ResolutorSeparacion.Resolver(Cadena, disponible, Blister, 25m);

        // Veinticinco blísteres son doscientas cincuenta unidades y la caja tiene
        // doscientas: no alcanza ni sustituyendo.
        Assert.False(plan.EsPosible);
    }

    [Fact]
    public void SinUnidadesSueltasSuficientesLaSustitucionNoSalva()
    {
        var disponible = Disponible((Unidad, 5m));

        var plan = ResolutorSeparacion.Resolver(Cadena, disponible, Blister, 2m);

        Assert.False(plan.EsPosible);
        Assert.Equal(5m, disponible[Unidad]);
    }

    [Fact]
    public void PedirLaUnidadBaseNoIntentaSustituirse()
    {
        var disponible = Disponible((Unidad, 2m));

        var plan = ResolutorSeparacion.Resolver(Cadena, disponible, Unidad, 5m);

        Assert.False(plan.EsPosible);
        Assert.False(plan.EsSustitucion);
    }

    private static Dictionary<int, decimal> Disponible(params (int Presentacion, decimal Cantidad)[] filas)
    {
        return filas.ToDictionary(f => f.Presentacion, f => f.Cantidad);
    }
}
