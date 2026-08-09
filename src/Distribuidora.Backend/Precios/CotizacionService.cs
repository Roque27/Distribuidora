using Distribuidora.Backend.Catalogo;

namespace Distribuidora.Backend.Precios;

/// <summary>
/// La única operación de resolución de precio de la instalación. Web Core, Web
/// B2B y Mobile consultan acá y no replican la regla: dos implementaciones de la
/// precedencia terminan discrepando el día que una sucursal retira un override.
/// </summary>
public sealed class CotizacionService
{
    private readonly IPrecioRepository precios;
    private readonly IListaPreciosRepository listas;
    private readonly IProductoRepository productos;
    private readonly IUnidadRepository unidades;

    public CotizacionService(
        IPrecioRepository precios,
        IListaPreciosRepository listas,
        IProductoRepository productos,
        IUnidadRepository unidades)
    {
        this.precios = precios;
        this.listas = listas;
        this.productos = productos;
        this.unidades = unidades;
    }

    /// <summary>
    /// Dada una lista, una sucursal, un producto, una modalidad y una fecha,
    /// devuelve un único precio o dice por qué no se cotiza. Nunca elige entre
    /// dos vigencias: la restricción de exclusión de V013 garantiza que no haya
    /// dos aplicables al mismo instante.
    /// </summary>
    public async Task<Resultado<PrecioResuelto>> ResolverAsync(
        int? idLista,
        int idSucursal,
        int idProducto,
        int? idPresentacion,
        DateTimeOffset? fecha = null,
        CancellationToken cancellationToken = default)
    {
        var momento = fecha ?? DateTimeOffset.UtcNow;

        var lista = idLista is { } identificador
            ? await listas.ObtenerAsync(identificador, cancellationToken)
            : await listas.ObtenerPredeterminadaAsync(cancellationToken);

        if (lista is null)
        {
            return Resultado<PrecioResuelto>.Error(
                ErroresPrecios.NoEncontrado,
                idLista is null
                    ? "No hay una lista de precios predeterminada activa."
                    : "La lista de precios no existe.");
        }

        if (!lista.Activo)
        {
            return Resultado<PrecioResuelto>.Error(
                ErroresPrecios.ReferenciaInvalida,
                "La lista de precios está inactiva.");
        }

        var candidatos = await precios.ResolverAsync(
            lista.IdLista, idSucursal, idProducto, idPresentacion, momento, cancellationToken);

        if (!candidatos.ProductoExiste)
        {
            return Resultado<PrecioResuelto>.Error(ErroresPrecios.NoEncontrado, "El producto no existe.");
        }

        // La exclusión gana sobre el override. Un producto excluido no se ofrece
        // en la sucursal aunque tenga precio propio, y por eso se pregunta acá y
        // no al final.
        if (candidatos.Excluida)
        {
            return Resultado<PrecioResuelto>.Error(
                ErroresPrecios.ProductoExcluido,
                "La sucursal no comercializa este producto.");
        }

        if (!candidatos.ModalidadVendible)
        {
            return Resultado<PrecioResuelto>.Error(
                ErroresPrecios.ModalidadInvalida,
                "La modalidad no está habilitada para la venta.");
        }

        if (candidatos.Sucursal is { } propio)
        {
            return Resultado<PrecioResuelto>.Exito(new PrecioResuelto(
                lista.IdLista,
                idSucursal,
                idProducto,
                idPresentacion,
                propio.Importe,
                OrigenPrecio.Sucursal,
                propio.Vigencia));
        }

        if (candidatos.Global is { } global)
        {
            return Resultado<PrecioResuelto>.Exito(new PrecioResuelto(
                lista.IdLista,
                idSucursal,
                idProducto,
                idPresentacion,
                global.Importe,
                OrigenPrecio.Global,
                global.Vigencia));
        }

        // Un importe cero es un precio y llega por alguna de las dos ramas de
        // arriba. Llegar hasta acá es ausencia de fila, que es otra cosa.
        return Resultado<PrecioResuelto>.Error(
            ErroresPrecios.SinPrecio,
            "El producto no se cotiza: no hay precio vigente para esa modalidad.");
    }

    /// <summary>
    /// Resuelve el precio y calcula el subtotal de una cantidad. El redondeo
    /// monetario se aplica una sola vez sobre el subtotal, según D001: redondear
    /// el precio unitario primero y multiplicar después acumula el error que la
    /// regla evita.
    /// </summary>
    public async Task<Resultado<Cotizacion>> CotizarAsync(
        int? idLista,
        int idSucursal,
        int idProducto,
        int? idPresentacion,
        decimal cantidad,
        DateTimeOffset? fecha = null,
        CancellationToken cancellationToken = default)
    {
        var resolucion = await ResolverAsync(
            idLista, idSucursal, idProducto, idPresentacion, fecha, cancellationToken);
        if (!resolucion.EsExito)
        {
            return Resultado<Cotizacion>.Error(resolucion.Codigo!, resolucion.Mensaje!);
        }

        var validacion = await ValidarCantidadAsync(
            idProducto, idPresentacion, cantidad, cancellationToken);
        if (!validacion.EsExito)
        {
            return Resultado<Cotizacion>.Error(validacion.Codigo!, validacion.Mensaje!);
        }

        var precio = resolucion.Valor!;
        return Resultado<Cotizacion>.Exito(new Cotizacion(
            precio,
            cantidad,
            Importes.Redondear(cantidad * precio.Importe)));
    }

    private async Task<Resultado> ValidarCantidadAsync(
        int idProducto,
        int? idPresentacion,
        decimal cantidad,
        CancellationToken cancellationToken)
    {
        if (cantidad <= 0)
        {
            return Resultado.Error(ErroresPrecios.CantidadInvalida, "La cantidad tiene que ser positiva.");
        }

        // Una presentación es una unidad de venta indivisible: no se venden dos
        // packs y medio. El fraccionamiento es la otra modalidad, el granel.
        if (idPresentacion is not null)
        {
            return decimal.Truncate(cantidad) == cantidad
                ? Resultado.Exito()
                : Resultado.Error(
                    ErroresPrecios.CantidadInvalida,
                    "Una presentación se vende por unidades enteras.");
        }

        var producto = await productos.ObtenerAsync(idProducto, cancellationToken);
        if (producto is null)
        {
            return Resultado.Error(ErroresPrecios.NoEncontrado, "El producto no existe.");
        }

        if (producto.CantidadMinimaVenta is not { } minimo || producto.IncrementoVenta is not { } incremento)
        {
            return Resultado.Error(
                ErroresPrecios.ModalidadInvalida,
                "El producto no tiene configurado el mínimo y el incremento de venta a granel.");
        }

        var unidadBase = await unidades.ObtenerUnidadAsync(producto.IdUnidadBase, cancellationToken);
        if (unidadBase is null)
        {
            return Resultado.Error(
                ErroresPrecios.ReferenciaInvalida,
                "El producto referencia una unidad base inexistente.");
        }

        // Una cantidad fuera del incremento se rechaza. Nunca se la redondea al
        // múltiplo más cercano: el cliente pidió una cantidad y cobrarle otra en
        // silencio es lo que la historia prohíbe.
        return Cantidades.EsCantidadGranelValida(cantidad, minimo, incremento, unidadBase)
            ? Resultado.Exito()
            : Resultado.Error(
                ErroresPrecios.CantidadInvalida,
                $"La cantidad tiene que arrancar en {minimo} y avanzar de a {incremento}.");
    }
}
