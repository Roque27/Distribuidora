namespace Distribuidora.Backend.Logistica;

/// <summary>
/// Un eslabón de la cadena de empaques de un producto, del más chico al más
/// grande. <see cref="CantidadPorPadre"/> es cuántas unidades de este nivel
/// entrega abrir uno del nivel de arriba.
/// </summary>
public sealed record NivelEmpaque(
    int IdPresentacion,
    bool EsBase,

    /// <summary>
    /// Unidades base que entrega una unidad de este nivel. El resolutor no lo
    /// usa -- razona en unidades del nivel, no en base -- pero el movimiento de
    /// apertura lo necesita para expresar cuánta mercadería cambió de forma.
    /// </summary>
    decimal FactorBase,

    int? IdPresentacionPadre,
    decimal CantidadPorPadre,

    /// <summary>
    /// La presentación se controla cerrada. US011 lo dice sin rodeos: entregar la
    /// presentación cerrada no equivale a fraccionar su contenido, porque es una
    /// modalidad comercial con precio propio. Por eso una modalidad así **no se
    /// sustituye** por su equivalente suelto: no sería la misma venta.
    /// </summary>
    bool ControlaCerrada = false);

/// <summary>
/// Una apertura a ejecutar: abrir <see cref="CantidadPadre"/> empaques del padre
/// para obtener sus hijos.
/// </summary>
public sealed record Apertura(
    int IdPresentacionPadre,
    decimal CantidadPadre,
    int IdPresentacionHija,
    decimal CantidadHijaPorPadre,
    bool HijaEsBase);

/// <summary>
/// Cómo separar un renglón con lo que hay físicamente en el depósito.
///
/// <see cref="Aperturas"/> viene en el orden en que hay que ejecutarlas: de
/// arriba hacia abajo, porque abrir una caja necesita que la caja exista, y
/// puede haber sido producida por la apertura anterior.
/// </summary>
public sealed record PlanSeparacion(
    IReadOnlyList<Apertura> Aperturas,
    bool EsPosible,
    string? Motivo,

    /// <summary>
    /// Modalidad de la que se toma la mercadería. Coincide con la pedida salvo
    /// que haya sustitución por equivalencia.
    /// </summary>
    int IdPresentacionEntregada = 0,

    /// <summary>Cuánto se toma, en unidades de la modalidad entregada.</summary>
    decimal CantidadEntregada = 0,

    /// <summary>
    /// Se entrega una forma distinta de la pedida: un pack cumplido con unidades
    /// sueltas. El precio no cambia -- es la misma mercadería en otra forma --
    /// pero queda registrado para que el comprobante pueda explicarlo.
    /// </summary>
    bool EsSustitucion = false)
{
    public static PlanSeparacion Imposible(string motivo) =>
        new(Array.Empty<Apertura>(), false, motivo);
}

/// <summary>
/// Resuelve qué hay que abrir para poder separar un renglón, sin tocar la base.
///
/// El orden de prioridad es el que pide la historia y no es arbitrario: **primero
/// el empaque cerrado exacto solicitado, después lo suelto, y solo al final se
/// abre**. Abrir es irreversible -- US012 no permite rearmar una caja --, así que
/// una caja abierta de más es mercadería que deja de poder venderse como caja.
///
/// Es una función pura sobre una foto de la composición. Está separada del
/// repositorio a propósito: el cálculo tiene bastantes casos de borde -- cadenas
/// de tres niveles, sobrantes que alcanzan para el renglón siguiente, cantidades
/// que no son múltiplos -- y probarlos contra PostgreSQL uno por uno sería lento
/// sin agregar nada, porque acá no hay nada que el motor decida.
/// </summary>
public static class ResolutorSeparacion
{
    /// <summary>
    /// Plan para obtener <paramref name="cantidad"/> unidades de la presentación
    /// pedida, consumiendo <paramref name="disponible"/>.
    ///
    /// <paramref name="disponible"/> se recibe por nivel y se **modifica**: lo que
    /// el plan consume queda descontado, y los sobrantes de una apertura quedan
    /// sumados. Así, resolver los renglones de un pedido uno tras otro sobre el
    /// mismo diccionario no abre dos veces lo que la primera apertura ya dejó
    /// disponible para el segundo.
    /// </summary>
    public static PlanSeparacion Resolver(
        IReadOnlyDictionary<int, NivelEmpaque> cadena,
        IDictionary<int, decimal> disponible,
        int idPresentacion,
        decimal cantidad)
    {
        if (cantidad <= 0)
        {
            return PlanSeparacion.Imposible("La cantidad a separar tiene que ser positiva.");
        }

        if (!cadena.ContainsKey(idPresentacion))
        {
            return PlanSeparacion.Imposible("La modalidad no pertenece a la cadena de empaques del producto.");
        }

        // Se trabaja sobre una copia y recién se vuelca si el plan cerró. Un
        // intento fallido consume niveles antes de descubrir que el de más arriba
        // no alcanzaba, y dejar eso escrito envenenaría el renglón siguiente con
        // una disponibilidad que nunca se usó.
        var tentativo = new Dictionary<int, decimal>(disponible);
        var aperturas = new List<Apertura>();

        if (Obtener(cadena, tentativo, idPresentacion, cantidad, aperturas))
        {
            Volcar(tentativo, disponible);
            return new PlanSeparacion(aperturas, true, null, idPresentacion, cantidad);
        }

        return Sustituir(cadena, disponible, idPresentacion, cantidad);
    }

    /// <summary>
    /// Último recurso: cumplir el renglón con el equivalente suelto.
    ///
    /// Es el caso de la historia: un pedido de pack sin ningún pack cerrado
    /// disponible puede cumplirse con unidades sueltas, conservando el precio del
    /// pack. La cantidad se convierte con el factor a unidad base, que es lo que
    /// hace que sea la misma mercadería y no otra.
    ///
    /// **No se sustituye una modalidad que se controla cerrada.** US011 lo dice:
    /// entregar la presentación cerrada no equivale a fraccionar su contenido,
    /// porque tiene precio y modalidad propios. Cumplir una caja sellada con su
    /// contenido suelto sería vender otra cosa.
    /// </summary>
    private static PlanSeparacion Sustituir(
        IReadOnlyDictionary<int, NivelEmpaque> cadena,
        IDictionary<int, decimal> disponible,
        int idPresentacion,
        decimal cantidad)
    {
        var pedida = cadena[idPresentacion];

        if (pedida.EsBase)
        {
            // Ya se pidió la unidad más chica: no hay nada más suelto abajo.
            return PlanSeparacion.Imposible(
                "No hay empaques suficientes para separar el renglón, ni siquiera abriendo.");
        }

        if (pedida.ControlaCerrada)
        {
            return PlanSeparacion.Imposible(
                "No quedan empaques cerrados de esa modalidad, y no se puede cumplir con "
                + "unidades sueltas porque se vende cerrada.");
        }

        var baseNivel = cadena.Values.FirstOrDefault(nivel => nivel.EsBase);
        if (baseNivel is null)
        {
            return PlanSeparacion.Imposible("El producto no tiene una modalidad base.");
        }

        var equivalente = cantidad * pedida.FactorBase;
        var tentativo = new Dictionary<int, decimal>(disponible);
        var aperturas = new List<Apertura>();

        if (!Obtener(cadena, tentativo, baseNivel.IdPresentacion, equivalente, aperturas))
        {
            return PlanSeparacion.Imposible(
                "No hay empaques suficientes para separar el renglón, ni siquiera abriendo "
                + "ni cumpliendo con unidades sueltas.");
        }

        Volcar(tentativo, disponible);
        return new PlanSeparacion(
            aperturas, true, null, baseNivel.IdPresentacion, equivalente, EsSustitucion: true);
    }

    private static void Volcar(
        Dictionary<int, decimal> tentativo,
        IDictionary<int, decimal> disponible)
    {
        foreach (var (presentacion, cantidadRestante) in tentativo)
        {
            disponible[presentacion] = cantidadRestante;
        }
    }

    /// <summary>
    /// Consume del nivel pedido y, si no alcanza, sube a pedirle al padre. La
    /// recursión termina en el nivel más grande, que no tiene a quién pedirle.
    /// </summary>
    private static bool Obtener(
        IReadOnlyDictionary<int, NivelEmpaque> cadena,
        IDictionary<int, decimal> disponible,
        int idPresentacion,
        decimal cantidad,
        List<Apertura> aperturas)
    {
        var enMano = disponible.TryGetValue(idPresentacion, out var hay) ? hay : 0m;
        var tomado = Math.Min(enMano, cantidad);
        var falta = cantidad - tomado;

        if (falta <= 0)
        {
            disponible[idPresentacion] = enMano - tomado;
            return true;
        }

        var nivel = cadena[idPresentacion];
        if (nivel.IdPresentacionPadre is not { } idPadre || nivel.CantidadPorPadre <= 0)
        {
            return false;
        }

        // Se abre el mínimo: la cantidad de padres que cubre lo que falta,
        // redondeada hacia arriba. Medio empaque no existe.
        var padresNecesarios = Math.Ceiling(falta / nivel.CantidadPorPadre);

        if (!Obtener(cadena, disponible, idPadre, padresNecesarios, aperturas))
        {
            return false;
        }

        aperturas.Add(new Apertura(
            idPadre,
            padresNecesarios,
            idPresentacion,
            nivel.CantidadPorPadre,
            nivel.EsBase));

        // Lo que la apertura entregó de más queda disponible. Es lo que hace que
        // pedir tres unidades de una caja de doscientas abra una sola vez: el
        // resto de esa caja sirve para el renglón siguiente.
        var entregado = padresNecesarios * nivel.CantidadPorPadre;
        disponible[idPresentacion] = enMano - tomado + entregado - falta;
        return true;
    }
}
