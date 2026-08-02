namespace Distribuidora.Backend.Catalogo;

/// <summary>
/// Conversión entre unidades y validación de cantidades. Es la pieza que
/// reutilizan inventario, compras, pedidos, producción y trazabilidad, así que
/// toda la aritmética es decimal exacta: no se usa punto flotante binario en
/// ningún paso intermedio.
/// </summary>
public static class Cantidades
{
    /// <summary>Decimales máximos de una cantidad en unidad base (decisión D001).</summary>
    public const int DecimalesMaximos = 3;

    /// <summary>Decimales de un factor de conversión (decisión D001).</summary>
    public const int DecimalesFactor = 6;

    /// <summary>
    /// Convierte una cantidad entre dos unidades del mismo tipo de medición.
    /// Devuelve <c>null</c> si los tipos difieren: masa y volumen no se
    /// relacionan por densidad en este alcance.
    /// </summary>
    public static decimal? Convertir(decimal cantidad, UnidadMedida origen, UnidadMedida destino)
    {
        if (origen.IdTipoMedicion != destino.IdTipoMedicion)
        {
            return null;
        }

        if (destino.Factor <= 0)
        {
            return null;
        }

        return cantidad * origen.Factor / destino.Factor;
    }

    /// <summary>
    /// Comprueba que el valor no tenga más decimales significativos que los
    /// permitidos. No redondea: una cantidad fuera de precisión se rechaza.
    /// </summary>
    public static bool RespetaPrecision(decimal valor, int decimales)
    {
        if (decimales < 0)
        {
            return false;
        }

        return decimal.Round(valor, decimales, MidpointRounding.ToEven) == valor;
    }

    /// <summary>
    /// Valida una cantidad expresada en la unidad base de un producto.
    /// </summary>
    public static bool EsCantidadBaseValida(decimal cantidad, UnidadMedida unidadBase)
    {
        return cantidad > 0 && RespetaPrecision(cantidad, unidadBase.Decimales);
    }

    /// <summary>
    /// Valida una cantidad de venta a granel contra el mínimo y el incremento
    /// configurados. Una cantidad fuera del incremento se rechaza; nunca se
    /// redondea al múltiplo más cercano.
    /// </summary>
    public static bool EsCantidadGranelValida(
        decimal cantidad,
        decimal minimo,
        decimal incremento,
        UnidadMedida unidadBase)
    {
        if (minimo <= 0 || incremento <= 0)
        {
            return false;
        }

        if (!EsCantidadBaseValida(cantidad, unidadBase))
        {
            return false;
        }

        if (cantidad < minimo)
        {
            return false;
        }

        return (cantidad - minimo) % incremento == 0m;
    }

    /// <summary>
    /// Factor total de una presentación hacia la unidad base del producto. La
    /// cantidad contenida se expresa en <paramref name="unidadContenida"/>, que
    /// debe pertenecer al mismo tipo de medición que la unidad base.
    /// </summary>
    public static decimal? CalcularFactorBase(
        decimal cantidadContenida,
        UnidadMedida unidadContenida,
        UnidadMedida unidadBase)
    {
        if (cantidadContenida <= 0)
        {
            return null;
        }

        var factor = Convertir(cantidadContenida, unidadContenida, unidadBase);
        if (factor is null || factor <= 0)
        {
            return null;
        }

        return RespetaPrecision(factor.Value, DecimalesFactor) ? factor : null;
    }
}
