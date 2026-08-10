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

    private static Dictionary<int, decimal> Disponible(params (int Presentacion, decimal Cantidad)[] filas)
    {
        return filas.ToDictionary(f => f.Presentacion, f => f.Cantidad);
    }
}
