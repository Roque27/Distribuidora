using Distribuidora.Backend.Catalogo;

namespace Distribuidora.Backend.Produccion;

/// <summary>
/// Recetas de productos elaborables: qué lleva un producto, cuánto rinde y en
/// qué escalas se puede fabricar.
///
/// El servicio no toca inventario. La receta es una definición: recién la orden
/// de producción compromete mercadería.
/// </summary>
public sealed class RecetaService
{
    private readonly IRecetaRepository recetas;
    private readonly IProductoRepository productos;
    private readonly IUnidadRepository unidades;

    public RecetaService(
        IRecetaRepository recetas,
        IProductoRepository productos,
        IUnidadRepository unidades)
    {
        this.recetas = recetas;
        this.productos = productos;
        this.unidades = unidades;
    }

    public Task<IReadOnlyList<Receta>> ListarAsync(CancellationToken cancellationToken = default)
    {
        return recetas.ListarAsync(cancellationToken);
    }

    public async Task<Resultado<Receta>> ObtenerPorProductoAsync(
        int idProducto,
        CancellationToken cancellationToken = default)
    {
        var receta = await recetas.ObtenerPorProductoAsync(idProducto, cancellationToken);

        return receta is null
            ? Resultado<Receta>.Error(
                ErroresProduccion.NoEncontrado, "El producto no tiene receta.")
            : Resultado<Receta>.Exito(receta);
    }

    /// <summary>
    /// Crea una versión en borrador. Si el producto todavía no tenía receta, la
    /// receta se crea con ella.
    ///
    /// Una versión nueva sobre una receta activa **no desactiva la anterior**:
    /// eso pasa al activar la nueva. Mientras tanto conviven la que rige y la que
    /// se está escribiendo, que es lo que permite preparar un cambio sin dejar al
    /// producto sin receta en el medio.
    /// </summary>
    public async Task<Resultado<int>> CrearVersionAsync(
        int idProducto,
        SolicitudVersion solicitud,
        int idUsuario,
        CancellationToken cancellationToken = default)
    {
        var producto = await productos.ObtenerAsync(idProducto, cancellationToken);
        if (producto is null)
        {
            return Resultado<int>.Error(
                ErroresProduccion.NoEncontrado, "El producto no existe.");
        }

        if (!producto.Elaborable)
        {
            return Resultado<int>.Error(
                ErroresProduccion.ProductoNoElaborable,
                $"{producto.Nombre} no está marcado como elaborable. "
                + "Hay que habilitarlo en el catálogo antes de darle una receta.");
        }

        var unidad = await unidades.ObtenerUnidadAsync(producto.IdUnidadBase, cancellationToken);
        if (unidad is null)
        {
            return Resultado<int>.Error(
                ErroresProduccion.NoEncontrado, "El producto no tiene unidad base.");
        }

        var validacion = await ValidarAsync(idProducto, solicitud, unidad, cancellationToken);
        if (!validacion.EsExito)
        {
            return Resultado<int>.Error(validacion.Codigo!, validacion.Mensaje!);
        }

        var (estado, idVersion) = await recetas.CrearVersionAsync(
            idProducto, solicitud, idUsuario, cancellationToken);

        return estado switch
        {
            AltaReceta.Confirmada => Resultado<int>.Exito(idVersion!.Value),
            AltaReceta.Duplicada => Resultado<int>.Error(
                ErroresProduccion.Duplicado,
                "Un insumo aparece dos veces. Cada uno se declara una sola vez con "
                + "su cantidad total."),
            _ => Resultado<int>.Error(
                ErroresProduccion.NoEncontrado, "No se pudo crear la versión.")
        };
    }

    public async Task<Resultado> ActivarAsync(
        int idRecetaVersion,
        CancellationToken cancellationToken = default)
    {
        var version = await recetas.ObtenerVersionAsync(idRecetaVersion, cancellationToken);
        if (version is null)
        {
            return Resultado.Error(ErroresProduccion.NoEncontrado, "La versión no existe.");
        }

        // Una versión sin insumos pasa las restricciones de la base -- son tablas
        // separadas -- y produciría de la nada.
        if (version.Insumos.Count == 0)
        {
            return Resultado.Error(
                ErroresProduccion.SinInsumos,
                "La versión no declara ningún insumo y no se puede activar.");
        }

        var estado = await recetas.ActivarAsync(idRecetaVersion, cancellationToken);

        return estado switch
        {
            AltaReceta.Confirmada => Resultado.Exito(),
            AltaReceta.Ciclo => Resultado.Error(
                ErroresProduccion.CicloDeRecetas,
                "Activar esta versión haría que el producto dependa de sí mismo a "
                + "través de sus insumos."),
            _ => Resultado.Error(
                ErroresProduccion.TransicionInvalida,
                "Solo se activa una versión en borrador.")
        };
    }

    public async Task<Resultado> DesactivarAsync(
        int idRecetaVersion,
        CancellationToken cancellationToken = default)
    {
        var estado = await recetas.DesactivarAsync(idRecetaVersion, cancellationToken);

        return estado == AltaReceta.Confirmada
            ? Resultado.Exito()
            : Resultado.Error(
                ErroresProduccion.TransicionInvalida, "Solo se desactiva una versión activa.");
    }

    /// <summary>
    /// Qué haría falta para fabricar una cantidad con la versión activa del
    /// producto.
    ///
    /// Es la simulación previa a crear una orden: no compromete nada y no mira
    /// stock. Cuánto hay disponible depende del depósito y llega con la orden.
    /// </summary>
    public async Task<Resultado<Requerimiento>> SimularAsync(
        int idProducto,
        decimal cantidad,
        CancellationToken cancellationToken = default)
    {
        var receta = await recetas.ObtenerPorProductoAsync(idProducto, cancellationToken);
        if (receta?.Activa is not { } version)
        {
            return Resultado<Requerimiento>.Error(
                ErroresProduccion.NoEncontrado,
                "El producto no tiene una versión de receta activa.");
        }

        var producto = await productos.ObtenerAsync(idProducto, cancellationToken);
        var unidad = producto is null
            ? null
            : await unidades.ObtenerUnidadAsync(producto.IdUnidadBase, cancellationToken);

        if (unidad is null)
        {
            return Resultado<Requerimiento>.Error(
                ErroresProduccion.NoEncontrado, "El producto no tiene unidad base.");
        }

        if (!Escalado.EsCantidadFabricable(cantidad, version, unidad))
        {
            return Resultado<Requerimiento>.Error(
                ErroresProduccion.EscalaInvalida,
                $"La receta fabrica desde {version.CantidadMinima} y de a "
                + $"{version.Incremento} {receta.UnidadBase}.");
        }

        var escalado = Escalado.Escalar(version, cantidad);
        if (!escalado.EsExito)
        {
            return Resultado<Requerimiento>.Error(escalado.Codigo!, escalado.Mensaje!);
        }

        return Resultado<Requerimiento>.Exito(new Requerimiento(
            version.IdRecetaVersion,
            version.Version,
            cantidad,
            escalado.Valor!
                .Select(par => new InsumoEscalado(
                    par.Insumo.IdProducto,
                    par.Insumo.CodigoProducto,
                    par.Insumo.NombreProducto,
                    par.Insumo.UnidadBase,
                    par.Requerido))
                .ToArray()));
    }

    /// <summary>
    /// Lo que la base no puede comprobar sola: que haya insumos, que existan, que
    /// ninguno sea el propio producto terminado y que las cantidades entren en la
    /// precisión de cada unidad base.
    /// </summary>
    private async Task<Resultado> ValidarAsync(
        int idProducto,
        SolicitudVersion solicitud,
        UnidadMedida unidadSalida,
        CancellationToken cancellationToken)
    {
        if (solicitud.Insumos.Count == 0)
        {
            return Resultado.Error(
                ErroresProduccion.SinInsumos, "La receta necesita al menos un insumo.");
        }

        if (!Cantidades.EsCantidadBaseValida(solicitud.CantidadSalida, unidadSalida)
            || !Cantidades.EsCantidadBaseValida(solicitud.CantidadMinima, unidadSalida)
            || !Cantidades.EsCantidadBaseValida(solicitud.Incremento, unidadSalida))
        {
            return Resultado.Error(
                ErroresProduccion.PrecisionInvalida,
                $"El rendimiento, el mínimo y el incremento se expresan en "
                + $"{unidadSalida.Nombre.ToLowerInvariant()}, con hasta "
                + $"{unidadSalida.Decimales} decimales.");
        }

        var vistos = new HashSet<int>();

        foreach (var insumo in solicitud.Insumos)
        {
            if (insumo.IdProducto == idProducto)
            {
                return Resultado.Error(
                    ErroresProduccion.CicloDeRecetas,
                    "El producto terminado no puede ser insumo de su propia receta.");
            }

            if (!vistos.Add(insumo.IdProducto))
            {
                return Resultado.Error(
                    ErroresProduccion.Duplicado,
                    "Un insumo aparece dos veces. Cada uno se declara una sola vez "
                    + "con su cantidad total.");
            }

            var producto = await productos.ObtenerAsync(insumo.IdProducto, cancellationToken);
            if (producto is null)
            {
                return Resultado.Error(
                    ErroresProduccion.NoEncontrado,
                    $"El insumo {insumo.IdProducto} no existe.");
            }

            var unidad = await unidades.ObtenerUnidadAsync(
                producto.IdUnidadBase, cancellationToken);

            if (unidad is null || !Cantidades.EsCantidadBaseValida(insumo.CantidadBase, unidad))
            {
                return Resultado.Error(
                    ErroresProduccion.PrecisionInvalida,
                    $"La cantidad de {producto.Nombre} no es válida en su unidad base.");
            }
        }

        return Resultado.Exito();
    }
}
