using Distribuidora.Backend.Catalogo;

namespace Distribuidora.Backend.Precios;

/// <summary>
/// Alta, reemplazo y baja de importes, en los dos niveles, y el surtido por
/// exclusión. La resolución vive aparte, en <see cref="CotizacionService"/>:
/// cargar precios y cotizar son operaciones con públicos distintos.
/// </summary>
public sealed class PrecioService
{
    private readonly IPrecioRepository precios;
    private readonly IListaPreciosRepository listas;
    private readonly IProductoRepository productos;
    private readonly IPresentacionRepository presentaciones;

    public PrecioService(
        IPrecioRepository precios,
        IListaPreciosRepository listas,
        IProductoRepository productos,
        IPresentacionRepository presentaciones)
    {
        this.precios = precios;
        this.listas = listas;
        this.productos = productos;
        this.presentaciones = presentaciones;
    }

    public Task<Pagina<PrecioDeLista>> BuscarAsync(
        FiltroPrecios filtro,
        CancellationToken cancellationToken = default)
    {
        return precios.BuscarAsync(filtro, cancellationToken);
    }

    /// <summary>
    /// Historial completo de una modalidad. Ninguna vigencia se borra, así que
    /// esto es la auditoría que pide la historia.
    /// </summary>
    public Task<IReadOnlyList<PrecioLista>> ListarVigenciasAsync(
        int idLista,
        int idProducto,
        int? idPresentacion,
        CancellationToken cancellationToken = default)
    {
        return precios.ListarVigenciasAsync(idLista, idProducto, idPresentacion, cancellationToken);
    }

    public Task<IReadOnlyList<ModalidadSinPrecio>> ListarFaltantesAsync(
        int idLista,
        DateTimeOffset fecha,
        CancellationToken cancellationToken = default)
    {
        return precios.ListarFaltantesAsync(idLista, fecha, cancellationToken);
    }

    /// <summary>
    /// Carga un importe global. Si ya hay uno rigiendo en el instante de arranque
    /// se lo termina ahí y el nuevo toma el relevo: el anterior conserva su
    /// importe y su tramo.
    /// </summary>
    public async Task<Resultado<PrecioLista>> RegistrarAsync(
        SolicitudPrecio solicitud,
        int idUsuario,
        CancellationToken cancellationToken = default)
    {
        var vigencia = new Vigencia(solicitud.Desde, solicitud.Hasta);
        var validacion = await ValidarAsync(
            solicitud.IdLista,
            solicitud.IdProducto,
            solicitud.IdPresentacion,
            solicitud.Importe,
            vigencia,
            cancellationToken);
        if (!validacion.EsExito)
        {
            return Resultado<PrecioLista>.Error(validacion.Codigo!, validacion.Mensaje!);
        }

        var (estado, idPrecio) = await precios.ReemplazarAsync(
            new PrecioLista(
                0,
                solicitud.IdLista,
                solicitud.IdProducto,
                solicitud.IdPresentacion,
                solicitud.Importe,
                vigencia,
                idUsuario,
                DateTimeOffset.UtcNow),
            cancellationToken);

        return estado == AltaPrecio.Confirmado
            ? Resultado<PrecioLista>.Exito((await precios.ObtenerAsync(idPrecio!.Value, cancellationToken))!)
            : Resultado<PrecioLista>.Error(Codigo(estado), Mensaje(estado));
    }

    /// <summary>
    /// Termina la vigencia de un importe global. No lo borra: los pedidos
    /// anteriores tienen que poder mostrar con qué precio se cerraron.
    /// </summary>
    public async Task<Resultado> CerrarAsync(
        long idPrecio,
        DateTimeOffset hasta,
        CancellationToken cancellationToken = default)
    {
        var precio = await precios.ObtenerAsync(idPrecio, cancellationToken);
        if (precio is null)
        {
            return Resultado.Error(ErroresPrecios.NoEncontrado, "El precio no existe.");
        }

        if (hasta <= precio.Vigencia.Desde)
        {
            return Resultado.Error(
                ErroresPrecios.VigenciaInvalida,
                "El fin de vigencia tiene que ser posterior a su inicio.");
        }

        var estado = await precios.CerrarAsync(idPrecio, hasta, cancellationToken);

        return estado == AltaPrecio.Confirmado
            ? Resultado.Exito()
            : Resultado.Error(Codigo(estado), Mensaje(estado));
    }

    public Task<IReadOnlyList<PrecioDeSucursal>> ListarOverridesAsync(
        int idLista,
        int idSucursal,
        CancellationToken cancellationToken = default)
    {
        return precios.ListarOverridesAsync(idLista, idSucursal, cancellationToken);
    }

    /// <summary>
    /// Carga el importe propio de una sucursal. No exige que exista el global: la
    /// historia contempla el caso, y entonces el producto se ofrece solo en esa
    /// sucursal.
    /// </summary>
    public async Task<Resultado<PrecioSucursal>> RegistrarOverrideAsync(
        SolicitudPrecioSucursal solicitud,
        int idUsuario,
        CancellationToken cancellationToken = default)
    {
        var vigencia = new Vigencia(solicitud.Desde, solicitud.Hasta);
        var validacion = await ValidarAsync(
            solicitud.IdLista,
            solicitud.IdProducto,
            solicitud.IdPresentacion,
            solicitud.Importe,
            vigencia,
            cancellationToken);
        if (!validacion.EsExito)
        {
            return Resultado<PrecioSucursal>.Error(validacion.Codigo!, validacion.Mensaje!);
        }

        var (estado, idPrecio) = await precios.ReemplazarOverrideAsync(
            new PrecioSucursal(
                0,
                solicitud.IdLista,
                solicitud.IdSucursal,
                solicitud.IdProducto,
                solicitud.IdPresentacion,
                solicitud.Importe,
                vigencia,
                idUsuario,
                DateTimeOffset.UtcNow),
            cancellationToken);

        return estado == AltaPrecio.Confirmado
            ? Resultado<PrecioSucursal>.Exito(
                (await precios.ObtenerOverrideAsync(idPrecio!.Value, cancellationToken))!)
            : Resultado<PrecioSucursal>.Error(Codigo(estado), Mensaje(estado));
    }

    /// <summary>
    /// Retira el override. A partir del instante informado la sucursal vuelve a
    /// cotizar con el importe global, sin copiarlo a ningún lado.
    /// </summary>
    public async Task<Resultado> CerrarOverrideAsync(
        long idPrecioSucursal,
        DateTimeOffset hasta,
        CancellationToken cancellationToken = default)
    {
        var precio = await precios.ObtenerOverrideAsync(idPrecioSucursal, cancellationToken);
        if (precio is null)
        {
            return Resultado.Error(ErroresPrecios.NoEncontrado, "El precio de sucursal no existe.");
        }

        if (hasta <= precio.Vigencia.Desde)
        {
            return Resultado.Error(
                ErroresPrecios.VigenciaInvalida,
                "El fin de vigencia tiene que ser posterior a su inicio.");
        }

        var estado = await precios.CerrarOverrideAsync(idPrecioSucursal, hasta, cancellationToken);

        return estado == AltaPrecio.Confirmado
            ? Resultado.Exito()
            : Resultado.Error(Codigo(estado), Mensaje(estado));
    }

    public Task<IReadOnlyList<ExclusionDeSurtido>> ListarExclusionesAsync(
        int idSucursal,
        CancellationToken cancellationToken = default)
    {
        return precios.ListarExclusionesAsync(idSucursal, cancellationToken);
    }

    /// <summary>
    /// Saca un producto, o una de sus modalidades, del surtido de una sucursal.
    /// Los pedidos anteriores no se tocan: la exclusión rige de acá en adelante.
    /// </summary>
    public async Task<Resultado> ExcluirAsync(
        ExclusionSurtido exclusion,
        CancellationToken cancellationToken = default)
    {
        if (await productos.ObtenerAsync(exclusion.IdProducto, cancellationToken) is null)
        {
            return Resultado.Error(ErroresPrecios.ReferenciaInvalida, "El producto no existe.");
        }

        if (exclusion.IdPresentacion is { } idPresentacion)
        {
            var presentacion = await presentaciones.ObtenerAsync(idPresentacion, cancellationToken);
            if (presentacion is null || presentacion.IdProducto != exclusion.IdProducto)
            {
                return Resultado.Error(
                    ErroresPrecios.ReferenciaInvalida,
                    "La presentación no existe o pertenece a otro producto.");
            }
        }

        return await precios.ExcluirAsync(exclusion, cancellationToken)
            ? Resultado.Exito()
            : Resultado.Error(
                ErroresPrecios.ReferenciaInvalida,
                "La exclusión referencia datos inexistentes.");
    }

    public async Task<Resultado> IncluirAsync(
        int idSucursal,
        int idProducto,
        int? idPresentacion,
        CancellationToken cancellationToken = default)
    {
        return await precios.IncluirAsync(idSucursal, idProducto, idPresentacion, cancellationToken)
            ? Resultado.Exito()
            : Resultado.Error(ErroresPrecios.NoEncontrado, "La sucursal no tenía esa exclusión.");
    }

    /// <summary>
    /// Reglas comunes a los dos niveles: la lista tiene que estar activa, el
    /// producto vendible y la modalidad tiene que existir de verdad. La
    /// presentación además tiene que pertenecer al producto, y eso también lo
    /// garantiza el motor con la clave foránea compuesta de V013; acá se valida
    /// para poder devolver un mensaje en vez de un error de base.
    /// </summary>
    private async Task<Resultado> ValidarAsync(
        int idLista,
        int idProducto,
        int? idPresentacion,
        decimal importe,
        Vigencia vigencia,
        CancellationToken cancellationToken)
    {
        if (!vigencia.EsValida)
        {
            return Resultado.Error(
                ErroresPrecios.VigenciaInvalida,
                "El fin de vigencia tiene que ser posterior a su inicio.");
        }

        if (importe < 0)
        {
            return Resultado.Error(ErroresPrecios.ImporteInvalido, "El importe no puede ser negativo.");
        }

        if (!Importes.RespetaPrecision(importe))
        {
            return Resultado.Error(
                ErroresPrecios.PrecisionInvalida,
                $"El importe admite {Importes.Decimales} decimales.");
        }

        var lista = await listas.ObtenerAsync(idLista, cancellationToken);
        if (lista is null)
        {
            return Resultado.Error(ErroresPrecios.NoEncontrado, "La lista de precios no existe.");
        }

        if (!lista.Activo)
        {
            return Resultado.Error(
                ErroresPrecios.ReferenciaInvalida,
                "La lista está inactiva y no admite precios nuevos.");
        }

        var producto = await productos.ObtenerAsync(idProducto, cancellationToken);
        if (producto is null)
        {
            return Resultado.Error(ErroresPrecios.ReferenciaInvalida, "El producto no existe.");
        }

        if (!producto.Vendible)
        {
            return Resultado.Error(
                ErroresPrecios.ModalidadInvalida,
                "El producto no está habilitado para la venta.");
        }

        if (idPresentacion is null)
        {
            return producto.VentaGranel
                ? Resultado.Exito()
                : Resultado.Error(
                    ErroresPrecios.ModalidadInvalida,
                    "El producto no se vende a granel: el precio necesita una presentación.");
        }

        var presentacion = await presentaciones.ObtenerAsync(idPresentacion.Value, cancellationToken);
        if (presentacion is null || presentacion.IdProducto != idProducto)
        {
            return Resultado.Error(
                ErroresPrecios.ReferenciaInvalida,
                "La presentación no existe o pertenece a otro producto.");
        }

        if (!presentacion.HabilitadaVenta)
        {
            return Resultado.Error(
                ErroresPrecios.ModalidadInvalida,
                "La presentación no está habilitada para la venta.");
        }

        return Resultado.Exito();
    }

    private static string Codigo(AltaPrecio estado)
    {
        return estado switch
        {
            AltaPrecio.NoEncontrado => ErroresPrecios.NoEncontrado,
            AltaPrecio.VigenciaSolapada => ErroresPrecios.VigenciaSolapada,
            _ => ErroresPrecios.ReferenciaInvalida
        };
    }

    private static string Mensaje(AltaPrecio estado)
    {
        return estado switch
        {
            AltaPrecio.NoEncontrado => "El precio no existe.",
            AltaPrecio.VigenciaSolapada =>
                "Ya hay un precio con una vigencia que se superpone con la informada.",
            _ => "El precio referencia datos inexistentes."
        };
    }
}
