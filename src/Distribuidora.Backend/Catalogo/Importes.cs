namespace Distribuidora.Backend.Catalogo;

/// <summary>
/// Aritmética monetaria de la instalación, según la decisión D001: una sola
/// moneda, dos decimales y redondeo al par.
///
/// Vive acá y no en cada módulo porque compras, precios y pedidos tienen que
/// redondear igual. Dos criterios conviviendo producen documentos que difieren
/// en un centavo según qué módulo los calculó, y esa diferencia es imposible de
/// explicarle a quien concilia.
/// </summary>
public static class Importes
{
    /// <summary>Decimales de un importe monetario (decisión D001).</summary>
    public const int Decimales = 2;

    /// <summary>
    /// Redondea al par. Se aplica una sola vez sobre el subtotal: encadenar
    /// redondeos sobre valores intermedios acumula el error que la regla evita.
    /// </summary>
    public static decimal Redondear(decimal valor)
    {
        return decimal.Round(valor, Decimales, MidpointRounding.ToEven);
    }

    /// <summary>
    /// Comprueba que un importe informado por el cliente no traiga más
    /// decimales de los que la moneda admite. No redondea: un importe fuera de
    /// escala se rechaza, porque corregirlo en silencio cambiaría lo que el
    /// usuario creyó estar cargando.
    /// </summary>
    public static bool RespetaPrecision(decimal valor)
    {
        return Cantidades.RespetaPrecision(valor, Decimales);
    }
}
