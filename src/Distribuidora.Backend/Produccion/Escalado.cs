using Distribuidora.Backend.Catalogo;

namespace Distribuidora.Backend.Produccion;

/// <summary>
/// Cuánto insumo hace falta para fabricar una cantidad distinta de la que rinde
/// un lote de la receta.
///
/// Es aritmética pura y vive aparte del servicio a propósito: es la parte de la
/// historia con más casos de borde -- decimales que no cierran, escalas que
/// redondean un insumo a cero, cantidades fuera del incremento -- y probarla
/// necesita una receta y dos números, no una base de datos.
/// </summary>
public static class Escalado
{
    /// <summary>
    /// Comprueba que la cantidad pedida sea fabricable con esa receta.
    ///
    /// Es la misma aritmética que la cantidad de venta a granel de US011, y se
    /// reusa por eso: mínimo, incremento y precisión de la unidad base. Una
    /// cantidad fuera del incremento se rechaza y **nunca se redondea al múltiplo
    /// más cercano**: producir de más consume insumo que nadie autorizó, y
    /// producir de menos incumple lo que alguien pidió.
    /// </summary>
    public static bool EsCantidadFabricable(
        decimal cantidad,
        VersionDeReceta version,
        UnidadMedida unidadSalida)
    {
        return Cantidades.EsCantidadGranelValida(
            cantidad, version.CantidadMinima, version.Incremento, unidadSalida);
    }

    /// <summary>
    /// El factor por el que se multiplica cada insumo. Fabricar dos lotes y medio
    /// de una receta que rinde 12 unidades es pedir 30.
    ///
    /// No se redondea: el redondeo se aplica al resultado por insumo y no al
    /// factor. Redondear acá arrastraría el error a todos los insumos a la vez.
    /// </summary>
    public static decimal Factor(decimal cantidadPlanificada, decimal cantidadSalida)
    {
        return cantidadPlanificada / cantidadSalida;
    }

    /// <summary>
    /// La cantidad de un insumo para la escala pedida, redondeada a la precisión
    /// de **su propia** unidad base.
    ///
    /// El redondeo es por insumo y no repartido para que el total cuadre. Repartir
    /// suena más prolijo y es peor: cada insumo se egresa contra su propia
    /// existencia, y una cantidad que no es válida para ese producto no se puede
    /// mover.
    ///
    /// Devuelve <c>null</c> si el resultado redondea a cero. Un insumo declarado
    /// en la receta tiene que consumirse; que la escala pedida lo vuelva
    /// despreciable significa que esa escala es demasiado chica para esta receta,
    /// y fabricar igual produciría un lote que dice haber usado algo que no usó.
    /// </summary>
    public static decimal? Requerido(decimal cantidadInsumo, decimal factor, int decimales)
    {
        var escalada = decimal.Round(cantidadInsumo * factor, decimales, MidpointRounding.ToEven);

        return escalada > 0 ? escalada : null;
    }

    /// <summary>
    /// Todos los insumos de una versión escalados a la cantidad pedida, o el
    /// primero que no se puede escalar.
    ///
    /// Devuelve todo o nada: una lista con un insumo faltante se vería igual que
    /// una receta que no lo declaraba.
    /// </summary>
    public static Resultado<IReadOnlyList<(InsumoDeReceta Insumo, decimal Requerido)>> Escalar(
        VersionDeReceta version,
        decimal cantidadPlanificada)
    {
        if (version.Insumos.Count == 0)
        {
            return Resultado<IReadOnlyList<(InsumoDeReceta, decimal)>>.Error(
                ErroresProduccion.SinInsumos,
                "La receta no declara ningún insumo.");
        }

        var factor = Factor(cantidadPlanificada, version.CantidadSalida);
        var escalados = new List<(InsumoDeReceta, decimal)>(version.Insumos.Count);

        foreach (var insumo in version.Insumos)
        {
            if (Requerido(insumo.CantidadBase, factor, insumo.DecimalesUnidad) is not { } requerido)
            {
                return Resultado<IReadOnlyList<(InsumoDeReceta, decimal)>>.Error(
                    ErroresProduccion.EscalaInvalida,
                    $"A esta escala {insumo.NombreProducto} no llega a una cantidad "
                    + $"representable en {insumo.UnidadBase.ToLowerInvariant()}. "
                    + "Hay que fabricar una cantidad mayor.");
            }

            escalados.Add((insumo, requerido));
        }

        return Resultado<IReadOnlyList<(InsumoDeReceta, decimal)>>.Exito(escalados);
    }
}
