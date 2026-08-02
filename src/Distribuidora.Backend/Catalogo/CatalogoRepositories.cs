namespace Distribuidora.Backend.Catalogo;

public interface IUnidadRepository
{
    Task<IReadOnlyList<TipoMedicion>> ListarTiposAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<UnidadMedida>> ListarUnidadesAsync(CancellationToken cancellationToken = default);

    Task<UnidadMedida?> ObtenerUnidadAsync(int idUnidad, CancellationToken cancellationToken = default);
}

public interface ICategoriaRepository
{
    Task<IReadOnlyList<Categoria>> ListarAsync(bool soloActivas, CancellationToken cancellationToken = default);

    Task<Categoria?> ObtenerAsync(int idCategoria, CancellationToken cancellationToken = default);

    Task<int?> CrearAsync(string codigo, string nombre, int? idCategoriaPadre, CancellationToken cancellationToken = default);

    /// <summary>
    /// Reasigna padre y datos dentro de una transacción con advisory lock. El
    /// lock es necesario: dos reasignaciones concurrentes pueden validar contra
    /// el estado previo y formar un ciclo al confirmar.
    /// </summary>
    Task<ActualizacionCategoria> ActualizarAsync(
        int idCategoria,
        string codigo,
        string nombre,
        int? idCategoriaPadre,
        CancellationToken cancellationToken = default);

    Task<bool> CambiarEstadoAsync(int idCategoria, bool activo, CancellationToken cancellationToken = default);
}

public enum ActualizacionCategoria
{
    Actualizada,
    NoEncontrada,
    CodigoDuplicado,
    PadreInexistente,
    Ciclo
}

public interface IMarcaRepository
{
    Task<IReadOnlyList<Marca>> ListarAsync(bool soloActivas, CancellationToken cancellationToken = default);

    Task<Marca?> ObtenerAsync(int idMarca, CancellationToken cancellationToken = default);

    Task<int?> CrearAsync(string codigo, string nombre, CancellationToken cancellationToken = default);

    Task<bool> ActualizarAsync(int idMarca, string codigo, string nombre, CancellationToken cancellationToken = default);

    Task<bool> CambiarEstadoAsync(int idMarca, bool activo, CancellationToken cancellationToken = default);
}

public interface IProductoRepository
{
    Task<Pagina<Producto>> BuscarAsync(FiltroProductos filtro, CancellationToken cancellationToken = default);

    Task<Producto?> ObtenerAsync(int idProducto, CancellationToken cancellationToken = default);

    Task<int?> CrearAsync(Producto producto, CancellationToken cancellationToken = default);

    Task<bool> ActualizarAsync(Producto producto, CancellationToken cancellationToken = default);

    Task<bool> CambiarEstadoAsync(int idProducto, string estado, CancellationToken cancellationToken = default);

    Task<bool> TieneReferenciasAsync(int idProducto, CancellationToken cancellationToken = default);
}

public interface IPresentacionRepository
{
    Task<IReadOnlyList<Presentacion>> ListarPorProductoAsync(int idProducto, CancellationToken cancellationToken = default);

    Task<Presentacion?> ObtenerAsync(int idPresentacion, CancellationToken cancellationToken = default);

    Task<int?> CrearAsync(Presentacion presentacion, CancellationToken cancellationToken = default);

    /// <summary>
    /// Corrige nombre y habilitaciones. La cantidad, la unidad, el factor, el
    /// nivel y la condición de base son inmutables: cambiarlos reescribiría el
    /// historial, así que exigen inactivar y crear otra presentación.
    /// </summary>
    Task<bool> ActualizarAsync(
        int idPresentacion,
        string nombre,
        bool habilitadaCompra,
        bool habilitadaVenta,
        bool controlaCerrada,
        bool permiteApertura,
        CancellationToken cancellationToken = default);

    Task<bool> CambiarEstadoAsync(int idPresentacion, bool activo, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<CodigoBarras>> ListarCodigosAsync(int idPresentacion, CancellationToken cancellationToken = default);

    Task<int?> AgregarCodigoAsync(int idPresentacion, string codigo, CancellationToken cancellationToken = default);

    Task<bool> InactivarCodigoAsync(int idCodigoBarras, CancellationToken cancellationToken = default);

    Task<(int? IdHija, decimal Cantidad)> ObtenerComposicionAsync(int idPresentacionPadre, CancellationToken cancellationToken = default);

    Task<bool> DefinirComposicionAsync(int idPadre, int idHija, decimal cantidad, CancellationToken cancellationToken = default);
}
