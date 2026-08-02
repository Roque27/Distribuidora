namespace Distribuidora.Backend.Catalogo;

public static class TiposFisicos
{
    public const string Simple = "SIMPLE";
    public const string UnitarioEmpaquetado = "UNITARIO_EMPAQUETADO";
    public const string Granel = "GRANEL";

    public static readonly IReadOnlyCollection<string> Todos = new[]
    {
        Simple,
        UnitarioEmpaquetado,
        Granel
    };

    public static bool EsConocido(string valor)
    {
        return Todos.Contains(valor, StringComparer.Ordinal);
    }
}

public static class EstadosProducto
{
    public const string Borrador = "BORRADOR";
    public const string Activo = "ACTIVO";
    public const string Inactivo = "INACTIVO";
}

public static class NivelesPresentacion
{
    public const string Caja = "CAJA";
    public const string Blister = "BLISTER";
    public const string Unidad = "UNIDAD";

    public static readonly IReadOnlyCollection<string> Todos = new[]
    {
        Caja,
        Blister,
        Unidad
    };

    public static bool EsConocido(string valor)
    {
        return Todos.Contains(valor, StringComparer.Ordinal);
    }

    /// <summary>
    /// Contenido admitido por cada nivel. La caja contiene blísteres o
    /// unidades, el blíster contiene unidades y la unidad no compone nada.
    /// Es lo que acota la jerarquía a tres niveles.
    /// </summary>
    public static bool PuedeContener(string nivelPadre, string nivelHijo)
    {
        return (nivelPadre, nivelHijo) switch
        {
            (Caja, Blister) => true,
            (Caja, Unidad) => true,
            (Blister, Unidad) => true,
            _ => false
        };
    }
}

public static class TiposMedicion
{
    public const string Cantidad = "CANTIDAD";
    public const string Masa = "MASA";
    public const string Volumen = "VOLUMEN";
}

public sealed record TipoMedicion(
    int IdTipoMedicion,
    string Codigo,
    string Nombre,
    bool Activo);

public sealed record UnidadMedida(
    int IdUnidad,
    int IdTipoMedicion,
    string CodigoTipoMedicion,
    string Codigo,
    string Nombre,
    string Simbolo,
    decimal Factor,
    int Decimales,
    bool EsReferencia,
    bool Activo);

public sealed record Categoria(
    int IdCategoria,
    string Codigo,
    string Nombre,
    int? IdCategoriaPadre,
    bool Activo);

public sealed record Marca(
    int IdMarca,
    string Codigo,
    string Nombre,
    bool Activo);

public sealed record Producto(
    int IdProducto,
    string Codigo,
    string Nombre,
    int IdCategoria,
    int? IdMarca,
    int IdUnidadBase,
    string TipoFisico,
    bool Comprable,
    bool Vendible,
    bool Elaborable,
    string Estado,
    bool VentaGranel,
    decimal? CantidadMinimaVenta,
    decimal? IncrementoVenta);

public sealed record Presentacion(
    int IdPresentacion,
    int IdProducto,
    string Sku,
    string Nombre,
    string? Nivel,
    decimal CantidadContenida,
    int IdUnidadContenida,
    decimal FactorBase,
    bool HabilitadaCompra,
    bool HabilitadaVenta,
    bool EsBase,
    bool ContenedorReposicion,
    bool ControlaCerrada,
    bool PermiteApertura,
    bool Activo);

public sealed record CodigoBarras(
    int IdCodigoBarras,
    int IdPresentacion,
    string Codigo,
    bool Activo);

public sealed record Pagina<T>(
    IReadOnlyList<T> Elementos,
    int Total,
    int Numero,
    int Tamano);

public sealed record FiltroProductos(
    string? Texto,
    int? IdCategoria,
    string? Estado,
    bool? Comprable,
    bool? Vendible,
    bool? Elaborable,
    int Numero,
    int Tamano);
