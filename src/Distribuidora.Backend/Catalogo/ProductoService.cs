namespace Distribuidora.Backend.Catalogo;

public sealed class ProductoService
{
    private readonly IProductoRepository productos;
    private readonly ICategoriaRepository categorias;
    private readonly IMarcaRepository marcas;
    private readonly IUnidadRepository unidades;
    private readonly IPresentacionRepository presentaciones;

    public ProductoService(
        IProductoRepository productos,
        ICategoriaRepository categorias,
        IMarcaRepository marcas,
        IUnidadRepository unidades,
        IPresentacionRepository presentaciones)
    {
        this.productos = productos;
        this.categorias = categorias;
        this.marcas = marcas;
        this.unidades = unidades;
        this.presentaciones = presentaciones;
    }

    public Task<Pagina<Producto>> BuscarAsync(
        FiltroProductos filtro,
        CancellationToken cancellationToken = default)
    {
        return productos.BuscarAsync(filtro, cancellationToken);
    }

    public Task<Producto?> ObtenerAsync(int idProducto, CancellationToken cancellationToken = default)
    {
        return productos.ObtenerAsync(idProducto, cancellationToken);
    }

    public async Task<Resultado<Producto>> CrearAsync(
        ProductoRequest request,
        CancellationToken cancellationToken = default)
    {
        var borrador = Construir(0, request, EstadosProducto.Borrador);
        var referencias = await ValidarReferenciasAsync(borrador, cancellationToken);
        if (!referencias.EsExito)
        {
            return Resultado<Producto>.Error(referencias.Codigo!, referencias.Mensaje!);
        }

        var unidadBase = (await unidades.ObtenerUnidadAsync(borrador.IdUnidadBase, cancellationToken))!;
        var configuracion = ReglasProducto.ValidarConfiguracion(borrador, unidadBase);
        if (!configuracion.EsExito)
        {
            return Resultado<Producto>.Error(configuracion.Codigo!, configuracion.Mensaje!);
        }

        var id = await productos.CrearAsync(borrador, cancellationToken);
        if (id is null)
        {
            return Resultado<Producto>.Error(
                ErroresCatalogo.CodigoDuplicado,
                "Ya existe un producto con ese código.");
        }

        var creado = await productos.ObtenerAsync(id.Value, cancellationToken);
        return Resultado<Producto>.Exito(creado!);
    }

    public async Task<Resultado<Producto>> ActualizarAsync(
        int idProducto,
        ProductoRequest request,
        CancellationToken cancellationToken = default)
    {
        var actual = await productos.ObtenerAsync(idProducto, cancellationToken);
        if (actual is null)
        {
            return Resultado<Producto>.Error(ErroresCatalogo.NoEncontrado, "El producto no existe.");
        }

        if (actual.Estado == EstadosProducto.Inactivo)
        {
            return Resultado<Producto>.Error(
                ErroresCatalogo.TransicionInvalida,
                "Un producto inactivo no se modifica.");
        }

        var propuesto = Construir(idProducto, request, actual.Estado);

        // La unidad base es la referencia de todas las cantidades ya registradas.
        if (propuesto.IdUnidadBase != actual.IdUnidadBase
            && await productos.TieneReferenciasAsync(idProducto, cancellationToken))
        {
            return Resultado<Producto>.Error(
                ErroresCatalogo.TransicionInvalida,
                "No puede cambiarse la unidad base de un producto con presentaciones registradas.");
        }

        var referencias = await ValidarReferenciasAsync(propuesto, cancellationToken);
        if (!referencias.EsExito)
        {
            return Resultado<Producto>.Error(referencias.Codigo!, referencias.Mensaje!);
        }

        var unidadBase = (await unidades.ObtenerUnidadAsync(propuesto.IdUnidadBase, cancellationToken))!;
        var configuracion = ReglasProducto.ValidarConfiguracion(propuesto, unidadBase);
        if (!configuracion.EsExito)
        {
            return Resultado<Producto>.Error(configuracion.Codigo!, configuracion.Mensaje!);
        }

        if (!await productos.ActualizarAsync(propuesto, cancellationToken))
        {
            return Resultado<Producto>.Error(
                ErroresCatalogo.CodigoDuplicado,
                "Ya existe un producto con ese código.");
        }

        var actualizado = await productos.ObtenerAsync(idProducto, cancellationToken);
        return Resultado<Producto>.Exito(actualizado!);
    }

    public async Task<Resultado<Producto>> ActivarAsync(
        int idProducto,
        CancellationToken cancellationToken = default)
    {
        var producto = await productos.ObtenerAsync(idProducto, cancellationToken);
        if (producto is null)
        {
            return Resultado<Producto>.Error(ErroresCatalogo.NoEncontrado, "El producto no existe.");
        }

        if (producto.Estado == EstadosProducto.Activo)
        {
            return Resultado<Producto>.Exito(producto);
        }

        var unidadBase = await unidades.ObtenerUnidadAsync(producto.IdUnidadBase, cancellationToken);
        if (unidadBase is null)
        {
            return Resultado<Producto>.Error(
                ErroresCatalogo.ReferenciaInvalida,
                "La unidad base del producto no existe.");
        }

        var lista = await presentaciones.ListarPorProductoAsync(idProducto, cancellationToken);
        var activacion = ReglasProducto.ValidarActivacion(producto, unidadBase, lista);
        if (!activacion.EsExito)
        {
            return Resultado<Producto>.Error(activacion.Codigo!, activacion.Mensaje!);
        }

        await productos.CambiarEstadoAsync(idProducto, EstadosProducto.Activo, cancellationToken);
        var activado = await productos.ObtenerAsync(idProducto, cancellationToken);
        return Resultado<Producto>.Exito(activado!);
    }

    public async Task<Resultado<Producto>> InactivarAsync(
        int idProducto,
        CancellationToken cancellationToken = default)
    {
        var producto = await productos.ObtenerAsync(idProducto, cancellationToken);
        if (producto is null)
        {
            return Resultado<Producto>.Error(ErroresCatalogo.NoEncontrado, "El producto no existe.");
        }

        if (producto.Estado == EstadosProducto.Inactivo)
        {
            return Resultado<Producto>.Exito(producto);
        }

        await productos.CambiarEstadoAsync(idProducto, EstadosProducto.Inactivo, cancellationToken);
        var inactivado = await productos.ObtenerAsync(idProducto, cancellationToken);
        return Resultado<Producto>.Exito(inactivado!);
    }

    /// <summary>
    /// Proyección para consumidores comerciales: solo productos activos con la
    /// operación pedida habilitada y sus modalidades activas.
    /// </summary>
    public async Task<IReadOnlyList<ProductoComercial>> ListarComercialAsync(
        bool paraVenta,
        CancellationToken cancellationToken = default)
    {
        var filtro = new FiltroProductos(
            null,
            null,
            EstadosProducto.Activo,
            paraVenta ? null : true,
            paraVenta ? true : null,
            null,
            1,
            500);

        var pagina = await productos.BuscarAsync(filtro, cancellationToken);
        var todasLasUnidades = await unidades.ListarUnidadesAsync(cancellationToken);
        var resultado = new List<ProductoComercial>(pagina.Elementos.Count);

        foreach (var producto in pagina.Elementos)
        {
            var unidadBase = todasLasUnidades.First(u => u.IdUnidad == producto.IdUnidadBase);
            var lista = await presentaciones.ListarPorProductoAsync(producto.IdProducto, cancellationToken);
            var modalidades = lista
                .Where(p => p.Activo && (paraVenta ? p.HabilitadaVenta : p.HabilitadaCompra))
                .Select(p => new ModalidadComercial(p.IdPresentacion, p.Sku, p.Nombre, p.FactorBase))
                .ToArray();

            if (modalidades.Length == 0 && !(paraVenta && producto.VentaGranel))
            {
                continue;
            }

            resultado.Add(new ProductoComercial(
                producto.IdProducto,
                producto.Codigo,
                producto.Nombre,
                unidadBase.Codigo,
                unidadBase.Simbolo,
                paraVenta && producto.VentaGranel,
                paraVenta && producto.VentaGranel ? producto.CantidadMinimaVenta : null,
                paraVenta && producto.VentaGranel ? producto.IncrementoVenta : null,
                modalidades));
        }

        return resultado;
    }

    private async Task<Resultado> ValidarReferenciasAsync(
        Producto producto,
        CancellationToken cancellationToken)
    {
        if (producto.Codigo.Length == 0 || producto.Nombre.Length == 0)
        {
            return Resultado.Error(
                ErroresCatalogo.DatosInvalidos,
                "El código y el nombre no pueden quedar vacíos tras normalizarlos.");
        }

        var categoria = await categorias.ObtenerAsync(producto.IdCategoria, cancellationToken);
        if (categoria is null)
        {
            return Resultado.Error(ErroresCatalogo.ReferenciaInvalida, "La categoría indicada no existe.");
        }

        if (!categoria.Activo)
        {
            return Resultado.Error(ErroresCatalogo.ReferenciaInactiva, "La categoría indicada está inactiva.");
        }

        if (producto.IdMarca is { } idMarca)
        {
            var marca = await marcas.ObtenerAsync(idMarca, cancellationToken);
            if (marca is null)
            {
                return Resultado.Error(ErroresCatalogo.ReferenciaInvalida, "La marca indicada no existe.");
            }

            if (!marca.Activo)
            {
                return Resultado.Error(ErroresCatalogo.ReferenciaInactiva, "La marca indicada está inactiva.");
            }
        }

        var unidad = await unidades.ObtenerUnidadAsync(producto.IdUnidadBase, cancellationToken);
        if (unidad is null)
        {
            return Resultado.Error(ErroresCatalogo.ReferenciaInvalida, "La unidad base indicada no existe.");
        }

        return Resultado.Exito();
    }

    private static Producto Construir(int idProducto, ProductoRequest request, string estado)
    {
        return new Producto(
            idProducto,
            Normalizacion.Codigo(request.Codigo!),
            Normalizacion.Texto(request.Nombre!),
            request.IdCategoria,
            request.IdMarca,
            request.IdUnidadBase,
            (request.TipoFisico ?? string.Empty).Trim().ToUpperInvariant(),
            request.Comprable,
            request.Vendible,
            request.Elaborable,
            estado,
            request.VentaGranel,
            request.CantidadMinimaVenta,
            request.IncrementoVenta);
    }
}
