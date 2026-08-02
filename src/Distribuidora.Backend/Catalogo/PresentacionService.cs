namespace Distribuidora.Backend.Catalogo;

public sealed class PresentacionService
{
    private readonly IPresentacionRepository presentaciones;
    private readonly IProductoRepository productos;
    private readonly IUnidadRepository unidades;

    public PresentacionService(
        IPresentacionRepository presentaciones,
        IProductoRepository productos,
        IUnidadRepository unidades)
    {
        this.presentaciones = presentaciones;
        this.productos = productos;
        this.unidades = unidades;
    }

    public Task<IReadOnlyList<Presentacion>> ListarAsync(
        int idProducto,
        CancellationToken cancellationToken = default)
    {
        return presentaciones.ListarPorProductoAsync(idProducto, cancellationToken);
    }

    public async Task<Resultado<Presentacion>> CrearAsync(
        int idProducto,
        PresentacionRequest request,
        CancellationToken cancellationToken = default)
    {
        var producto = await productos.ObtenerAsync(idProducto, cancellationToken);
        if (producto is null)
        {
            return Resultado<Presentacion>.Error(ErroresCatalogo.NoEncontrado, "El producto no existe.");
        }

        var unidadBase = await unidades.ObtenerUnidadAsync(producto.IdUnidadBase, cancellationToken);
        var unidadContenida = await unidades.ObtenerUnidadAsync(request.IdUnidadContenida, cancellationToken);
        if (unidadBase is null || unidadContenida is null)
        {
            return Resultado<Presentacion>.Error(
                ErroresCatalogo.ReferenciaInvalida,
                "La unidad indicada no existe.");
        }

        var factor = ReglasPresentacion.ValidarYCalcularFactor(producto, request, unidadBase, unidadContenida);
        if (!factor.EsExito)
        {
            return Resultado<Presentacion>.Error(factor.Codigo!, factor.Mensaje!);
        }

        var sku = Normalizacion.Codigo(request.Sku!);
        var nombre = Normalizacion.Texto(request.Nombre!);
        if (sku.Length == 0 || nombre.Length == 0)
        {
            return Resultado<Presentacion>.Error(
                ErroresCatalogo.DatosInvalidos,
                "El SKU y el nombre no pueden quedar vacíos tras normalizarlos.");
        }

        var nivel = string.IsNullOrWhiteSpace(request.Nivel)
            ? null
            : request.Nivel.Trim().ToUpperInvariant();

        var nueva = new Presentacion(
            0,
            idProducto,
            sku,
            nombre,
            nivel,
            request.CantidadContenida,
            request.IdUnidadContenida,
            factor.Valor,
            request.HabilitadaCompra,
            request.HabilitadaVenta,
            request.EsBase,
            request.ContenedorReposicion,
            request.ControlaCerrada,
            request.PermiteApertura,
            true);

        var id = await presentaciones.CrearAsync(nueva, cancellationToken);
        if (id is null)
        {
            return Resultado<Presentacion>.Error(
                ErroresCatalogo.SkuDuplicado,
                "Ya existe una presentación con ese SKU, o el producto ya tiene una presentación base.");
        }

        var creada = await presentaciones.ObtenerAsync(id.Value, cancellationToken);
        return Resultado<Presentacion>.Exito(creada!);
    }

    public async Task<Resultado<Presentacion>> ActualizarAsync(
        int idPresentacion,
        ActualizarPresentacionRequest request,
        CancellationToken cancellationToken = default)
    {
        var presentacion = await presentaciones.ObtenerAsync(idPresentacion, cancellationToken);
        if (presentacion is null)
        {
            return Resultado<Presentacion>.Error(ErroresCatalogo.NoEncontrado, "La presentación no existe.");
        }

        var producto = await productos.ObtenerAsync(presentacion.IdProducto, cancellationToken);
        if (producto is null)
        {
            return Resultado<Presentacion>.Error(ErroresCatalogo.NoEncontrado, "El producto no existe.");
        }

        if (producto.Estado == EstadosProducto.Inactivo)
        {
            return Resultado<Presentacion>.Error(
                ErroresCatalogo.TransicionInvalida,
                "Un producto inactivo no admite cambios en sus presentaciones.");
        }

        var nombre = Normalizacion.Texto(request.Nombre!);
        if (nombre.Length == 0)
        {
            return Resultado<Presentacion>.Error(
                ErroresCatalogo.DatosInvalidos,
                "El nombre no puede quedar vacío tras normalizarlo.");
        }

        if (request.PermiteApertura && !request.ControlaCerrada)
        {
            return Resultado<Presentacion>.Error(
                ErroresCatalogo.ConfiguracionIncompleta,
                "Solo puede abrirse una presentación que se controla cerrada.");
        }

        var proyectada = presentacion with
        {
            Nombre = nombre,
            HabilitadaCompra = request.HabilitadaCompra,
            HabilitadaVenta = request.HabilitadaVenta,
            ControlaCerrada = request.ControlaCerrada,
            PermiteApertura = request.PermiteApertura
        };

        var coherencia = await ValidarProductoActivoAsync(producto, proyectada, cancellationToken);
        if (!coherencia.EsExito)
        {
            return Resultado<Presentacion>.Error(coherencia.Codigo!, coherencia.Mensaje!);
        }

        await presentaciones.ActualizarAsync(
            idPresentacion,
            nombre,
            request.HabilitadaCompra,
            request.HabilitadaVenta,
            request.ControlaCerrada,
            request.PermiteApertura,
            cancellationToken);

        var actualizada = await presentaciones.ObtenerAsync(idPresentacion, cancellationToken);
        return Resultado<Presentacion>.Exito(actualizada!);
    }

    public async Task<Resultado> CambiarEstadoAsync(
        int idPresentacion,
        bool activo,
        CancellationToken cancellationToken = default)
    {
        var presentacion = await presentaciones.ObtenerAsync(idPresentacion, cancellationToken);
        if (presentacion is null)
        {
            return Resultado.Error(ErroresCatalogo.NoEncontrado, "La presentación no existe.");
        }

        var producto = await productos.ObtenerAsync(presentacion.IdProducto, cancellationToken);
        if (producto is not null)
        {
            var coherencia = await ValidarProductoActivoAsync(
                producto,
                presentacion with { Activo = activo },
                cancellationToken);
            if (!coherencia.EsExito)
            {
                return coherencia;
            }
        }

        await presentaciones.CambiarEstadoAsync(idPresentacion, activo, cancellationToken);
        return Resultado.Exito();
    }

    /// <summary>
    /// Un producto activo no puede quedar sin una configuración que habilite sus
    /// capacidades. Inactivar o deshabilitar la última modalidad exige antes
    /// inactivar el producto.
    /// </summary>
    private async Task<Resultado> ValidarProductoActivoAsync(
        Producto producto,
        Presentacion proyectada,
        CancellationToken cancellationToken)
    {
        if (producto.Estado != EstadosProducto.Activo)
        {
            return Resultado.Exito();
        }

        var unidadBase = await unidades.ObtenerUnidadAsync(producto.IdUnidadBase, cancellationToken);
        if (unidadBase is null)
        {
            return Resultado.Error(ErroresCatalogo.ReferenciaInvalida, "La unidad base del producto no existe.");
        }

        var actuales = await presentaciones.ListarPorProductoAsync(producto.IdProducto, cancellationToken);
        var resultantes = actuales
            .Select(p => p.IdPresentacion == proyectada.IdPresentacion ? proyectada : p)
            .ToArray();

        var validacion = ReglasProducto.ValidarActivacion(producto, unidadBase, resultantes);
        return validacion.EsExito
            ? Resultado.Exito()
            : Resultado.Error(
                ErroresCatalogo.ConfiguracionIncompleta,
                $"El cambio dejaría al producto activo sin configuración válida: {validacion.Mensaje}");
    }

    public async Task<Resultado> DefinirComposicionAsync(
        int idPresentacionPadre,
        ComposicionRequest request,
        CancellationToken cancellationToken = default)
    {
        var padre = await presentaciones.ObtenerAsync(idPresentacionPadre, cancellationToken);
        var hija = await presentaciones.ObtenerAsync(request.IdPresentacionHija, cancellationToken);
        if (padre is null || hija is null)
        {
            return Resultado.Error(ErroresCatalogo.NoEncontrado, "La presentación no existe.");
        }

        var producto = await productos.ObtenerAsync(padre.IdProducto, cancellationToken);
        if (producto is null)
        {
            return Resultado.Error(ErroresCatalogo.NoEncontrado, "El producto no existe.");
        }

        var validacion = ReglasPresentacion.ValidarComposicion(producto, padre, hija, request.Cantidad);
        if (!validacion.EsExito)
        {
            return validacion;
        }

        var definida = await presentaciones.DefinirComposicionAsync(
            idPresentacionPadre,
            request.IdPresentacionHija,
            request.Cantidad,
            cancellationToken);

        return definida
            ? Resultado.Exito()
            : Resultado.Error(ErroresCatalogo.ComposicionInvalida, "No se pudo registrar la composición.");
    }

    public Task<IReadOnlyList<CodigoBarras>> ListarCodigosAsync(
        int idPresentacion,
        CancellationToken cancellationToken = default)
    {
        return presentaciones.ListarCodigosAsync(idPresentacion, cancellationToken);
    }

    public async Task<Resultado<CodigoBarras>> AgregarCodigoAsync(
        int idPresentacion,
        CodigoBarrasRequest request,
        CancellationToken cancellationToken = default)
    {
        var presentacion = await presentaciones.ObtenerAsync(idPresentacion, cancellationToken);
        if (presentacion is null)
        {
            return Resultado<CodigoBarras>.Error(ErroresCatalogo.NoEncontrado, "La presentación no existe.");
        }

        var codigo = Normalizacion.Codigo(request.Codigo!);
        if (codigo.Length == 0)
        {
            return Resultado<CodigoBarras>.Error(
                ErroresCatalogo.DatosInvalidos,
                "El código de barras no puede quedar vacío tras normalizarlo.");
        }

        var id = await presentaciones.AgregarCodigoAsync(idPresentacion, codigo, cancellationToken);
        if (id is null)
        {
            return Resultado<CodigoBarras>.Error(
                ErroresCatalogo.CodigoBarrasDuplicado,
                "Ese código de barras ya pertenece a una presentación y no se reutiliza.");
        }

        var codigos = await presentaciones.ListarCodigosAsync(idPresentacion, cancellationToken);
        return Resultado<CodigoBarras>.Exito(codigos.First(c => c.IdCodigoBarras == id.Value));
    }

    public async Task<Resultado> InactivarCodigoAsync(
        int idCodigoBarras,
        CancellationToken cancellationToken = default)
    {
        var inactivado = await presentaciones.InactivarCodigoAsync(idCodigoBarras, cancellationToken);
        return inactivado
            ? Resultado.Exito()
            : Resultado.Error(ErroresCatalogo.NoEncontrado, "El código de barras no existe.");
    }
}
