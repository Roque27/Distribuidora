using Distribuidora.Backend.Catalogo;
using Distribuidora.Backend.Inventario;

namespace Distribuidora.Backend.Produccion;

/// <summary>
/// Órdenes de producción: escalar una receta a la cantidad que se quiere
/// fabricar, reservar sus insumos y liberarlos si la orden se cancela.
///
/// Un solo depósito para todo: de ahí salen los insumos y ahí entra lo
/// producido. Si hace falta mover mercadería entre depósitos se transfiere antes
/// o después con US012, que es una operación con su propio registro.
/// </summary>
public sealed class ProduccionService
{
    private readonly IOrdenProduccionRepository ordenes;
    private readonly IRecetaRepository recetas;
    private readonly IProductoRepository productos;
    private readonly IUnidadRepository unidades;

    public ProduccionService(
        IOrdenProduccionRepository ordenes,
        IRecetaRepository recetas,
        IProductoRepository productos,
        IUnidadRepository unidades)
    {
        this.ordenes = ordenes;
        this.recetas = recetas;
        this.productos = productos;
        this.unidades = unidades;
    }

    public Task<IReadOnlyList<OrdenProduccion>> BuscarAsync(
        int? idDeposito,
        IReadOnlyCollection<string>? estados,
        CancellationToken cancellationToken = default)
    {
        return ordenes.BuscarAsync(idDeposito, estados, cancellationToken);
    }

    /// <summary>
    /// La orden con lo disponible de cada insumo al lado, para decidir si
    /// aprobarla.
    /// </summary>
    public async Task<Resultado<OrdenConDisponibilidad>> ObtenerAsync(
        int idOrden,
        CancellationToken cancellationToken = default)
    {
        var orden = await ordenes.ObtenerAsync(idOrden, cancellationToken);
        if (orden is null)
        {
            return Resultado<OrdenConDisponibilidad>.Error(
                ErroresProduccion.NoEncontrado, "La orden no existe.");
        }

        var disponibles = (await ordenes.DisponibilidadAsync(idOrden, cancellationToken))
            .ToDictionary(par => par.IdProducto, par => par.Disponible);

        return Resultado<OrdenConDisponibilidad>.Exito(new OrdenConDisponibilidad(
            orden,
            orden.Insumos
                .Select(insumo => new DisponibilidadInsumo(
                    insumo.IdProducto,
                    insumo.CodigoProducto,
                    insumo.NombreProducto,
                    insumo.UnidadBase,
                    insumo.CantidadPlanificada,
                    disponibles.TryGetValue(insumo.IdProducto, out var disponible)
                        ? disponible
                        : 0m))
                .ToArray()));
    }

    /// <summary>
    /// Crea la orden en borrador escalando la versión activa de la receta.
    ///
    /// El borrador no toca stock. La receta se escala **ahora** y las cantidades
    /// quedan congeladas: si se recalcularan al aprobar, cambiar la cantidad
    /// planificada movería en silencio lo que se va a reservar.
    /// </summary>
    public async Task<Resultado<int>> CrearAsync(
        int idProducto,
        int idSucursal,
        int idDeposito,
        decimal cantidad,
        int idUsuario,
        CancellationToken cancellationToken = default)
    {
        var receta = await recetas.ObtenerPorProductoAsync(idProducto, cancellationToken);
        if (receta?.Activa is not { } version)
        {
            return Resultado<int>.Error(
                ErroresProduccion.NoEncontrado,
                "El producto no tiene una versión de receta activa.");
        }

        var producto = await productos.ObtenerAsync(idProducto, cancellationToken);
        var unidad = producto is null
            ? null
            : await unidades.ObtenerUnidadAsync(producto.IdUnidadBase, cancellationToken);

        if (unidad is null)
        {
            return Resultado<int>.Error(
                ErroresProduccion.NoEncontrado, "El producto no tiene unidad base.");
        }

        if (!Escalado.EsCantidadFabricable(cantidad, version, unidad))
        {
            return Resultado<int>.Error(
                ErroresProduccion.EscalaInvalida,
                $"La receta fabrica desde {version.CantidadMinima} y de a "
                + $"{version.Incremento} {receta.UnidadBase}.");
        }

        var escalado = Escalado.Escalar(version, cantidad);
        if (!escalado.EsExito)
        {
            return Resultado<int>.Error(escalado.Codigo!, escalado.Mensaje!);
        }

        var (estado, idOrden) = await ordenes.CrearAsync(
            new SolicitudOrden(
                idProducto, version.IdRecetaVersion, idSucursal, idDeposito, cantidad),
            escalado.Valor!.Select(par => (par.Insumo.IdProducto, par.Requerido)).ToArray(),
            idUsuario,
            cancellationToken);

        return estado switch
        {
            AltaOrden.Confirmada => Resultado<int>.Exito(idOrden!.Value),
            AltaOrden.DepositoInvalido => Resultado<int>.Error(
                ErroresProduccion.DatosInvalidos,
                "El depósito no pertenece a la sucursal de la orden o está inactivo."),
            _ => Resultado<int>.Error(
                ErroresProduccion.NoEncontrado, "No se pudo crear la orden.")
        };
    }

    /// <summary>
    /// Aprueba reservando todos los insumos o ninguno. La reserva promete
    /// mercadería sin moverla: la existencia física no cambia, y lo que cambia es
    /// cuánto queda disponible para prometerle a otro.
    /// </summary>
    public async Task<(Resultado Resultado, IReadOnlyList<FaltanteStock> Faltantes)> AprobarAsync(
        int idOrden,
        int idUsuario,
        CancellationToken cancellationToken = default)
    {
        var (estado, faltantes) = await ordenes.AprobarAsync(idOrden, idUsuario, cancellationToken);

        return estado switch
        {
            AltaOrden.Confirmada => (Resultado.Exito(), faltantes),
            AltaOrden.StockInsuficiente => (
                Resultado.Error(
                    ErroresProduccion.StockInsuficiente,
                    Faltante(faltantes)),
                faltantes),
            AltaOrden.NoEncontrada => (
                Resultado.Error(ErroresProduccion.NoEncontrado, "La orden no existe."),
                faltantes),
            _ => (
                Resultado.Error(
                    ErroresProduccion.TransicionInvalida,
                    "Solo se aprueba una orden en borrador."),
                faltantes)
        };
    }

    public async Task<Resultado> CancelarAsync(
        int idOrden,
        string motivo,
        int idUsuario,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(motivo))
        {
            return Resultado.Error(
                ErroresProduccion.DatosInvalidos, "Cancelar exige un motivo.");
        }

        var estado = await ordenes.CancelarAsync(
            idOrden, motivo.Trim(), idUsuario, cancellationToken);

        return estado == AltaOrden.Confirmada
            ? Resultado.Exito()
            : Resultado.Error(
                ErroresProduccion.TransicionInvalida,
                "Solo se cancela una orden en borrador o aprobada. Una completada "
                + "ya movió inventario y se corrige con movimientos compensatorios.");
    }

    /// <summary>
    /// El mensaje nombra el insumo y las cantidades. "No alcanza el stock" sin
    /// decir de qué ni por cuánto manda al operador a buscarlo producto por
    /// producto.
    /// </summary>
    private static string Faltante(IReadOnlyList<FaltanteStock> faltantes)
    {
        if (faltantes.Count == 0)
        {
            return "No alcanza el stock de los insumos.";
        }

        var primero = faltantes[0];
        var resto = faltantes.Count - 1;

        var mensaje = $"No alcanza el stock disponible de {primero.NombreProducto}: "
            + $"hacen falta {Cantidad(primero.Requerido)} y hay "
            + $"{Cantidad(primero.Disponible)}.";

        return resto == 0
            ? mensaje
            : $"{mensaje} Y {resto} insumo{(resto == 1 ? "" : "s")} más.";
    }

    /// <summary>
    /// Una cantidad como la leería una persona. La suma en PostgreSQL arrastra la
    /// escala de sus operandos, así que un kilo llega como <c>1,000000000</c>.
    /// </summary>
    private static string Cantidad(decimal valor)
    {
        return valor.ToString("0.###", System.Globalization.CultureInfo.CurrentCulture);
    }
}
