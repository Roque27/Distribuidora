using System.ComponentModel.DataAnnotations;

namespace Distribuidora.Backend.Catalogo;

public sealed class CategoriaRequest
{
    [Required]
    [StringLength(50, MinimumLength = 1)]
    public string? Codigo { get; init; }

    [Required]
    [StringLength(100, MinimumLength = 1)]
    public string? Nombre { get; init; }

    public int? IdCategoriaPadre { get; init; }
}

public sealed class MarcaRequest
{
    [Required]
    [StringLength(50, MinimumLength = 1)]
    public string? Codigo { get; init; }

    [Required]
    [StringLength(100, MinimumLength = 1)]
    public string? Nombre { get; init; }
}

public sealed class ProductoRequest
{
    [Required]
    [StringLength(50, MinimumLength = 1)]
    public string? Codigo { get; init; }

    [Required]
    [StringLength(200, MinimumLength = 1)]
    public string? Nombre { get; init; }

    [Range(1, int.MaxValue)]
    public int IdCategoria { get; init; }

    public int? IdMarca { get; init; }

    [Range(1, int.MaxValue)]
    public int IdUnidadBase { get; init; }

    [Required]
    public string? TipoFisico { get; init; }

    public bool Comprable { get; init; }

    public bool Vendible { get; init; }

    public bool Elaborable { get; init; }

    public bool VentaGranel { get; init; }

    public decimal? CantidadMinimaVenta { get; init; }

    public decimal? IncrementoVenta { get; init; }
}

public sealed class PresentacionRequest
{
    [Required]
    [StringLength(50, MinimumLength = 1)]
    public string? Sku { get; init; }

    [Required]
    [StringLength(200, MinimumLength = 1)]
    public string? Nombre { get; init; }

    public string? Nivel { get; init; }

    public decimal CantidadContenida { get; init; }

    [Range(1, int.MaxValue)]
    public int IdUnidadContenida { get; init; }

    public bool HabilitadaCompra { get; init; }

    public bool HabilitadaVenta { get; init; }

    public bool EsBase { get; init; }

    public bool ContenedorReposicion { get; init; }

    public bool ControlaCerrada { get; init; }

    public bool PermiteApertura { get; init; }
}

/// <summary>
/// Corrección de una presentación existente. No incluye cantidad, unidad,
/// nivel ni condición de base: cambiarlos alteraría el factor y con él las
/// operaciones ya registradas.
/// </summary>
public sealed class ActualizarPresentacionRequest
{
    [Required]
    [StringLength(200, MinimumLength = 1)]
    public string? Nombre { get; init; }

    public bool HabilitadaCompra { get; init; }

    public bool HabilitadaVenta { get; init; }

    public bool ControlaCerrada { get; init; }

    public bool PermiteApertura { get; init; }
}

public sealed class ComposicionRequest
{
    [Range(1, int.MaxValue)]
    public int IdPresentacionHija { get; init; }

    public decimal Cantidad { get; init; }
}

public sealed class CodigoBarrasRequest
{
    [Required]
    [StringLength(64, MinimumLength = 1)]
    public string? Codigo { get; init; }
}

/// <summary>
/// Proyección para consumidores comerciales: expone lo necesario para operar y
/// omite las reglas internas del catálogo.
/// </summary>
public sealed record ProductoComercial(
    int IdProducto,
    string Codigo,
    string Nombre,
    string UnidadBase,
    string SimboloUnidadBase,
    bool VentaGranel,
    decimal? CantidadMinimaVenta,
    decimal? IncrementoVenta,
    IReadOnlyList<ModalidadComercial> Modalidades);

public sealed record ModalidadComercial(
    int IdPresentacion,
    string Sku,
    string Nombre,
    decimal FactorBase);
