namespace Distribuidora.Backend.Produccion;

public static class ErroresProduccion
{
    public const string NoEncontrado = "no_encontrado";
    public const string DatosInvalidos = "datos_invalidos";
    public const string TransicionInvalida = "transicion_invalida";

    /// <summary>El producto no está marcado como elaborable en US011.</summary>
    public const string ProductoNoElaborable = "producto_no_elaborable";

    /// <summary>Ya existe una receta para ese producto, o un insumo repetido.</summary>
    public const string Duplicado = "duplicado";

    public const string SinInsumos = "sin_insumos";

    /// <summary>
    /// El producto terminado aparece entre sus propios insumos, directa o
    /// indirectamente. Es distinto de un dato inválido: la receta está bien
    /// escrita y lo que está mal es la red que forma con las otras.
    /// </summary>
    public const string CicloDeRecetas = "ciclo_de_recetas";

    public const string PrecisionInvalida = "precision_invalida";

    /// <summary>
    /// La cantidad pedida no respeta el mínimo o el incremento de fabricación de
    /// la receta.
    /// </summary>
    public const string EscalaInvalida = "escala_invalida";

    /// <summary>
    /// No hay disponible suficiente de algún insumo. Es un conflicto con el
    /// estado del depósito y no un dato mal formado: la misma orden se aprueba
    /// sola en cuanto alguien reponga o libere mercadería.
    /// </summary>
    public const string StockInsuficiente = "stock_insuficiente";
}

public static class EstadosReceta
{
    public const string Borrador = "BORRADOR";
    public const string Activa = "ACTIVA";
    public const string Inactiva = "INACTIVA";
}

/// <summary>
/// Un insumo de una versión de receta, con la cantidad para un lote entero. La
/// unidad viaja con él porque el escalado redondea a la precisión de esa unidad
/// y no a una precisión global.
/// </summary>
public sealed record InsumoDeReceta(
    int IdProducto,
    string CodigoProducto,
    string NombreProducto,
    decimal CantidadBase,
    string UnidadBase,
    int DecimalesUnidad);

public sealed record VersionDeReceta(
    int IdRecetaVersion,
    int IdReceta,
    int Version,
    string Estado,
    decimal CantidadSalida,
    decimal CantidadMinima,
    decimal Incremento,
    DateTimeOffset? VigenciaDesde,
    DateTimeOffset? VigenciaHasta,
    IReadOnlyList<InsumoDeReceta> Insumos);

public sealed record Receta(
    int IdReceta,
    int IdProducto,
    string CodigoProducto,
    string NombreProducto,
    string UnidadBase,
    int DecimalesUnidad,
    IReadOnlyList<VersionDeReceta> Versiones)
{
    public VersionDeReceta? Activa =>
        Versiones.FirstOrDefault(version => version.Estado == EstadosReceta.Activa);
}

/// <summary>Alta o modificación de una versión: sus números y sus insumos.</summary>
public sealed record SolicitudVersion(
    decimal CantidadSalida,
    decimal CantidadMinima,
    decimal Incremento,
    IReadOnlyList<SolicitudInsumo> Insumos);

public sealed record SolicitudInsumo(int IdProducto, decimal CantidadBase);

/// <summary>
/// Un insumo escalado a la cantidad que se quiere fabricar.
///
/// Todavía no dice si alcanza: la disponibilidad depende del depósito y llega
/// con la orden de producción. Se calcula sobre la marcha y no se guarda --
/// guardarlo lo dejaría viejo en cuanto otra operación mueva stock.
/// </summary>
public sealed record InsumoEscalado(
    int IdProducto,
    string CodigoProducto,
    string NombreProducto,
    string UnidadBase,
    decimal CantidadRequerida);

public sealed record Requerimiento(
    int IdRecetaVersion,
    int Version,
    decimal CantidadPlanificada,
    IReadOnlyList<InsumoEscalado> Insumos);

public static class EstadosOrden
{
    public const string Borrador = "BORRADOR";
    public const string Aprobada = "APROBADA";
    public const string Completada = "COMPLETADA";
    public const string Cancelada = "CANCELADA";
}

public sealed record SolicitudOrden(
    int IdProducto,
    int IdRecetaVersion,
    int IdSucursal,
    int IdDeposito,
    decimal CantidadPlanificada);

/// <summary>
/// Un insumo de la orden: lo planificado al crearla y lo realmente consumido al
/// completarla, lado a lado.
///
/// La diferencia entre los dos se calcula al leer y no se guarda. La historia es
/// explícita en que una diferencia no se clasifica como merma ni bloquea nada, y
/// guardarla como dato invitaría a interpretarla.
/// </summary>
public sealed record InsumoDeOrden(
    int IdProducto,
    string CodigoProducto,
    string NombreProducto,
    string UnidadBase,
    decimal CantidadPlanificada,
    decimal? CantidadConsumida)
{
    public decimal? Diferencia => CantidadConsumida - CantidadPlanificada;
}

public sealed record OrdenProduccion(
    int IdOrden,
    string Numero,
    int IdRecetaVersion,
    int Version,
    int IdProducto,
    string CodigoProducto,
    string NombreProducto,
    int IdSucursal,
    int IdDeposito,
    decimal CantidadPlanificada,
    decimal? CantidadProducida,
    string Estado,
    string? Motivo,
    DateTimeOffset FechaAlta,
    DateTimeOffset? FechaAprobacion,
    DateTimeOffset? FechaCompletada,
    DateTimeOffset? FechaCancelacion,
    IReadOnlyList<InsumoDeOrden> Insumos)
{
    public decimal? DiferenciaSalida => CantidadProducida - CantidadPlanificada;
}

/// <summary>
/// La orden con la disponibilidad de cada insumo al lado. Se arma para la
/// pantalla previa a aprobar y no se guarda: la decisión se toma contra la
/// disponibilidad del momento de aprobar, no contra la de cuando alguien miró.
/// </summary>
public sealed record OrdenConDisponibilidad(
    OrdenProduccion Orden,
    IReadOnlyList<DisponibilidadInsumo> Insumos)
{
    public bool AlcanzaTodo => Insumos.All(insumo => insumo.Alcanza);
}

public sealed record DisponibilidadInsumo(
    int IdProducto,
    string CodigoProducto,
    string NombreProducto,
    string UnidadBase,
    decimal CantidadRequerida,
    decimal CantidadDisponible)
{
    public bool Alcanza => CantidadDisponible >= CantidadRequerida;
}
