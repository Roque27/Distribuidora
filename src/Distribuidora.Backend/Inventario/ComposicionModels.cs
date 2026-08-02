namespace Distribuidora.Backend.Inventario;

public static class EstadosEmpaque
{
    public const string Cerrado = "CERRADO";

    /// <summary>
    /// Reservado. La apertura de un empaque unitario consume el padre cerrado y
    /// entrega sus hijos, así que una caja abierta deja de existir como caja: se
    /// convierte en los blísteres o unidades que contenía. US012 no permite
    /// rearmarla.
    /// </summary>
    public const string Abierto = "ABIERTO";

    /// <summary>Unidades sueltas, sin empaque que las agrupe.</summary>
    public const string Suelto = "SUELTO";
}

public static class EstadosContenedor
{
    public const string Cerrado = "CERRADO";
    public const string Abierto = "ABIERTO";
    public const string Vacio = "VACIO";
}

public sealed record EmpaqueEnDeposito(
    int IdPresentacion,
    string Sku,
    string NombrePresentacion,
    decimal FactorBase,
    string Estado,
    decimal Cantidad);

public sealed record ContenedorEnDeposito(
    long IdContenedor,
    int IdPresentacion,
    string Sku,
    decimal ContenidoInicial,
    decimal Remanente,
    string Estado);

/// <summary>
/// Composición física de un producto en un depósito. La suma de sus partes debe
/// coincidir con la cantidad base: no son dos stocks distintos sino dos vistas
/// conciliadas de la misma mercadería.
/// </summary>
public sealed record ComposicionFisica(
    int IdProducto,
    int IdDeposito,
    string TipoFisico,
    decimal CantidadBase,
    decimal CantidadCompuesta,
    IReadOnlyList<EmpaqueEnDeposito> Empaques,
    IReadOnlyList<ContenedorEnDeposito> Contenedores)
{
    /// <summary>
    /// Un producto simple no lleva desglose físico: se controla solo por su
    /// cantidad base, así que no hay nada que conciliar y siempre concilia.
    /// Informar lo contrario haría parecer inconsistente a todo el catálogo
    /// simple.
    /// </summary>
    public bool Concilia =>
        TipoFisico == Catalogo.TiposFisicos.Simple || CantidadBase == CantidadCompuesta;
}

/// <summary>
/// Describe cómo un movimiento afecta la composición física. Lo arma el servicio
/// a partir del producto y la presentación, y lo aplica el repositorio dentro de
/// la misma transacción que el movimiento.
/// </summary>
public sealed record EfectoComposicion(
    string TipoFisico,
    int? IdPresentacion,
    decimal FactorPresentacion,
    decimal CantidadPresentaciones,
    bool EsContenedorReposicion,
    bool EsPresentacionBase)
{
    public static EfectoComposicion Ninguno { get; } =
        new(Catalogo.TiposFisicos.Simple, null, 0m, 0m, false, false);

    public bool RequiereEmpaques => TipoFisico == Catalogo.TiposFisicos.UnitarioEmpaquetado;

    public bool RequiereContenedores =>
        TipoFisico == Catalogo.TiposFisicos.Granel && EsContenedorReposicion;
}

public sealed record SolicitudApertura(
    int IdProducto,
    int IdDeposito,
    int IdPresentacion,
    decimal Cantidad,
    long? IdContenedor,
    string? Observacion);
