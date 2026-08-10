using Distribuidora.Backend.Precios;

namespace Distribuidora.Backend.Pedidos;

/// <summary>
/// Una forma de comprar el producto, ya cotizada para la sucursal. Es la unidad
/// que el usuario elige y la que después identifica al renglón del pedido:
/// <see cref="IdPresentacion"/> nulo es el granel, igual que en los precios de
/// V013 y en <see cref="RenglonPedido"/>.
/// </summary>
public sealed record ModalidadCotizable(
    int? IdPresentacion,
    string? Sku,
    string? Nombre,
    bool EsGranel,
    string? Unidad,

    /// <summary>
    /// Unidades base que entrega una unidad de esta modalidad. Sirve para
    /// mostrar equivalencias y es lo que la señal de stock compara contra la
    /// existencia de la sucursal.
    /// </summary>
    decimal Factor,

    /// <summary>Mínimo e incremento del granel. Nulos en una presentación.</summary>
    decimal? CantidadMinima,
    decimal? Incremento,

    decimal Precio,
    OrigenPrecio Origen,

    /// <summary>
    /// Si alcanza para al menos una unidad de esta modalidad. **Es un booleano y
    /// nunca una cantidad**: la historia prohíbe exponer existencias exactas al
    /// portal, y la forma más simple de no exponerlas es que el tipo que viaja no
    /// las tenga.
    ///
    /// No reserva nada. Un producto con señal verde puede quedarse sin stock
    /// entre la consulta y la confirmación; eso lo resuelve la aprobación de
    /// US017, no el catálogo.
    /// </summary>
    bool HayStock);

public sealed record ProductoCotizable(
    int IdProducto,
    string Codigo,
    string Nombre,
    int? IdCategoria,
    string? Categoria,
    IReadOnlyList<ModalidadCotizable> Modalidades);

public sealed record FiltroCatalogo(
    int IdCliente,
    int IdSucursal,
    string? Texto,
    int? IdCategoria,

    /// <summary>
    /// Deja fuera las modalidades sin stock. Un producto cuyas modalidades caen
    /// todas por este filtro no aparece.
    /// </summary>
    bool SoloConStock,

    int Numero,
    int Tamano);

/// <summary>
/// Página del catálogo. **No trae el total y eso es deliberado.** Contarlo exige
/// evaluar la vigencia de los precios de cada producto: medido contra 5.000
/// productos, la página cuesta 0,5 ms y el conteo 88 ms, y el conteo crece con el
/// catálogo mientras la página no. <see cref="HayMas"/> sale de pedir un producto
/// de más y descartarlo, que es lo que un catálogo que se recorre buscando y
/// bajando necesita saber.
/// </summary>
public sealed record PaginaCatalogo(
    IReadOnlyList<ProductoCotizable> Productos,
    int Numero,
    int Tamano,
    bool HayMas);
