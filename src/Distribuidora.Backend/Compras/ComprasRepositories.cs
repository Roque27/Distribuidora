using Distribuidora.Backend.Catalogo;
using Distribuidora.Backend.Inventario;

namespace Distribuidora.Backend.Compras;

public enum AltaProveedor
{
    Confirmada,
    NoEncontrado,
    CodigoDuplicado,
    IdentificacionDuplicada
}

public interface IProveedorRepository
{
    Task<IReadOnlyList<Proveedor>> ListarAsync(
        bool soloActivos,
        string? texto,
        CancellationToken cancellationToken = default);

    Task<Proveedor?> ObtenerAsync(int idProveedor, CancellationToken cancellationToken = default);

    /// <summary>
    /// Da de alta el proveedor y le asigna el código interno a partir de su
    /// propio identificador, dentro de la misma sentencia: no hay una ventana en
    /// la que el proveedor exista sin código.
    /// </summary>
    Task<(AltaProveedor Estado, int? IdProveedor)> CrearAsync(
        Proveedor proveedor,
        CancellationToken cancellationToken = default);

    Task<AltaProveedor> ActualizarAsync(Proveedor proveedor, CancellationToken cancellationToken = default);

    Task<AltaProveedor> CambiarEstadoAsync(
        int idProveedor,
        bool activo,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ProveedorProducto>> ListarCodigosAsync(
        int idProveedor,
        CancellationToken cancellationToken = default);

    Task<bool> AsociarCodigoAsync(ProveedorProducto asociacion, CancellationToken cancellationToken = default);
}

/// <summary>
/// Renglón listo para persistirse: la instantánea del catálogo todavía no se
/// tomó, porque eso ocurre al emitir.
/// </summary>
public sealed record RenglonParaGuardar(
    int IdProducto,
    int IdPresentacion,
    decimal Cantidad,
    decimal CostoUnitario,
    decimal Subtotal);

public interface IOrdenCompraRepository
{
    Task<Pagina<OrdenCompra>> BuscarAsync(FiltroOrdenes filtro, CancellationToken cancellationToken = default);

    Task<OrdenCompra?> ObtenerAsync(int idOrden, CancellationToken cancellationToken = default);

    Task<int> CrearAsync(
        int idProveedor,
        int idSucursal,
        string? observacion,
        DateTimeOffset fechaDocumento,
        int idUsuario,
        IReadOnlyList<RenglonParaGuardar> renglones,
        decimal total,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Reemplaza los renglones de un borrador. Solo actúa mientras la orden está
    /// en <c>BORRADOR</c>: una orden emitida ya no admite cambios de cantidades
    /// ni de importes.
    /// </summary>
    Task<bool> ReemplazarRenglonesAsync(
        int idOrden,
        string? observacion,
        IReadOnlyList<RenglonParaGuardar> renglones,
        decimal total,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Pasa el borrador a emitida y copia la instantánea del catálogo a cada
    /// renglón. Ambas cosas ocurren en la misma transacción: una orden emitida
    /// sin instantánea no podría recibirse con el factor que se pactó.
    /// </summary>
    Task<bool> EmitirAsync(int idOrden, CancellationToken cancellationToken = default);

    Task<bool> CancelarAsync(int idOrden, CancellationToken cancellationToken = default);
}

public enum ResultadoRecepcion
{
    Confirmada,

    /// <summary>La orden dejó de admitir recepciones entre la validación y el commit.</summary>
    OrdenNoDisponible,

    /// <summary>La cantidad supera lo pendiente del renglón.</summary>
    SobreEntrega,

    /// <summary>El renglón informado no pertenece a la orden.</summary>
    RenglonAjeno,

    StockInsuficiente,

    ComposicionInsuficiente
}

/// <summary>
/// Renglón de recepción ya resuelto: el servicio convirtió la cantidad a unidad
/// base y calculó cómo afecta la composición física. El repositorio solo aplica.
/// </summary>
public sealed record MovimientoRecepcion(
    SolicitudRenglonRecepcion Renglon,
    SolicitudMovimiento Movimiento,
    EfectoComposicion Efecto);

public interface IRecepcionRepository
{
    /// <summary>
    /// Confirma la recepción completa en una sola transacción: los movimientos de
    /// inventario, las filas de recepción, la cantidad recibida de cada renglón y
    /// el nuevo estado de la orden. Si cualquier parte falla no queda ninguna.
    /// </summary>
    Task<(ResultadoRecepcion Estado, Recepcion? Recepcion)> ConfirmarAsync(
        SolicitudRecepcion solicitud,
        int idProveedor,
        int idSucursal,
        int idUsuario,
        IReadOnlyList<MovimientoRecepcion> renglones,
        CancellationToken cancellationToken = default);

    Task<Recepcion?> ObtenerAsync(int idRecepcion, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Recepcion>> ListarPorOrdenAsync(int idOrden, CancellationToken cancellationToken = default);

    /// <summary>
    /// Recepciones ya cargadas para el mismo proveedor y número de remito. La
    /// historia pide advertir el posible duplicado, no impedirlo: el proveedor
    /// puede reutilizar un número legítimamente.
    /// </summary>
    Task<IReadOnlyList<int>> BuscarPorRemitoAsync(
        int idProveedor,
        string numeroRemito,
        CancellationToken cancellationToken = default);
}
