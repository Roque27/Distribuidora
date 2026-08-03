using Distribuidora.Backend.Catalogo;
using Distribuidora.Backend.Inventario;

namespace Distribuidora.Backend.Compras;

/// <summary>
/// Resultado de una confirmación: la recepción y, si el remito ya se había
/// cargado antes para el mismo proveedor, las recepciones que lo repiten. La
/// historia pide advertir el duplicado, no impedirlo.
/// </summary>
public sealed record RecepcionConfirmada(
    Recepcion Recepcion,
    IReadOnlyList<int> RemitosPrevios);

public sealed class RecepcionService
{
    private const int DecimalesImporte = 2;

    private readonly IRecepcionRepository recepciones;
    private readonly IOrdenCompraRepository ordenes;
    private readonly IProveedorRepository proveedores;
    private readonly IAdministracionRepository administracion;
    private readonly IProductoRepository productos;
    private readonly IPresentacionRepository presentaciones;
    private readonly IUnidadRepository unidades;

    public RecepcionService(
        IRecepcionRepository recepciones,
        IOrdenCompraRepository ordenes,
        IProveedorRepository proveedores,
        IAdministracionRepository administracion,
        IProductoRepository productos,
        IPresentacionRepository presentaciones,
        IUnidadRepository unidades)
    {
        this.recepciones = recepciones;
        this.ordenes = ordenes;
        this.proveedores = proveedores;
        this.administracion = administracion;
        this.productos = productos;
        this.presentaciones = presentaciones;
        this.unidades = unidades;
    }

    public Task<Recepcion?> ObtenerAsync(int idRecepcion, CancellationToken cancellationToken = default)
    {
        return recepciones.ObtenerAsync(idRecepcion, cancellationToken);
    }

    public Task<IReadOnlyList<Recepcion>> ListarPorOrdenAsync(
        int idOrden,
        CancellationToken cancellationToken = default)
    {
        return recepciones.ListarPorOrdenAsync(idOrden, cancellationToken);
    }

    /// <summary>
    /// Confirma una recepción contra orden o directa. Todo lo que sigue son
    /// validaciones y conversiones; la escritura ocurre en una sola transacción
    /// del repositorio, que vuelve a controlar lo pendiente con la fila bloqueada.
    /// </summary>
    /// <param name="autorizaExcepcion">
    /// Si el usuario tiene la política <c>ComprasExcepcion</c>. La recepción
    /// directa y el costo real divergente la exigen.
    /// </param>
    public async Task<Resultado<RecepcionConfirmada>> ConfirmarAsync(
        SolicitudRecepcion solicitud,
        int idUsuario,
        bool autorizaExcepcion,
        CancellationToken cancellationToken = default)
    {
        if (solicitud.Renglones.Count == 0)
        {
            return Error(ErroresCompras.SinRenglones, "La recepción necesita al menos un renglón.");
        }

        var deposito = await administracion.ObtenerDepositoAsync(solicitud.IdDeposito, cancellationToken);
        if (deposito is null)
        {
            return Error(ErroresCompras.ReferenciaInvalida, "El depósito no existe.");
        }

        if (!deposito.Activo)
        {
            return Error(ErroresCompras.ReferenciaInactiva, "El depósito está inactivo.");
        }

        var alcance = await administracion.ListarSucursalesDeUsuarioAsync(idUsuario, cancellationToken);
        if (!alcance.Contains(deposito.IdSucursal))
        {
            return Error(ErroresCompras.FueraDeAlcance, "El usuario no opera en la sucursal de ese depósito.");
        }

        var contexto = solicitud.EsDirecta
            ? await ResolverDirectaAsync(solicitud, deposito, autorizaExcepcion, cancellationToken)
            : await ResolverContraOrdenAsync(solicitud, deposito, cancellationToken);

        if (!contexto.EsExito)
        {
            return Error(contexto.Codigo!, contexto.Mensaje!);
        }

        var (proveedor, orden) = contexto.Valor!;

        var preparacion = await PrepararRenglonesAsync(
            solicitud, deposito, orden, idUsuario, autorizaExcepcion, cancellationToken);
        if (!preparacion.EsExito)
        {
            return Error(preparacion.Codigo!, preparacion.Mensaje!);
        }

        var (estado, recepcion) = await recepciones.ConfirmarAsync(
            solicitud,
            proveedor,
            deposito.IdSucursal,
            idUsuario,
            preparacion.Valor!,
            cancellationToken);

        if (estado != ResultadoRecepcion.Confirmada)
        {
            return Error(Codigo(estado), Mensaje(estado));
        }

        var previos = string.IsNullOrWhiteSpace(solicitud.NumeroRemito)
            ? Array.Empty<int>()
            : (await recepciones.BuscarPorRemitoAsync(proveedor, solicitud.NumeroRemito, cancellationToken))
                .Where(id => id != recepcion!.IdRecepcion)
                .ToArray();

        return Resultado<RecepcionConfirmada>.Exito(new RecepcionConfirmada(recepcion!, previos));
    }

    private async Task<Resultado<(int Proveedor, OrdenCompra? Orden)>> ResolverContraOrdenAsync(
        SolicitudRecepcion solicitud,
        Deposito deposito,
        CancellationToken cancellationToken)
    {
        if (solicitud.IdOrden is not { } idOrden)
        {
            return ErrorContexto(
                ErroresCompras.RecepcionInvalida,
                "Una recepción que no es directa tiene que indicar la orden.");
        }

        if (solicitud.IdRecepcionOrigen is not null)
        {
            return ErrorContexto(
                ErroresCompras.RecepcionInvalida,
                "Solo una recepción directa complementa a otra: es como se separa una sobreentrega.");
        }

        var orden = await ordenes.ObtenerAsync(idOrden, cancellationToken);
        if (orden is null)
        {
            return ErrorContexto(ErroresCompras.NoEncontrado, "La orden no existe.");
        }

        if (!EstadosOrden.AdmiteRecepcion(orden.Estado))
        {
            return ErrorContexto(
                ErroresCompras.TransicionInvalida,
                $"Una orden en {orden.Estado} no admite recepciones.");
        }

        // El depósito receptor pertenece a la sucursal de la orden: recibir en
        // otra sucursal movería stock a donde nadie lo pidió.
        if (orden.IdSucursal != deposito.IdSucursal)
        {
            return ErrorContexto(
                ErroresCompras.FueraDeAlcance,
                "El depósito receptor pertenece a otra sucursal que la de la orden.");
        }

        return Resultado<(int, OrdenCompra?)>.Exito((orden.IdProveedor, orden));
    }

    private async Task<Resultado<(int Proveedor, OrdenCompra? Orden)>> ResolverDirectaAsync(
        SolicitudRecepcion solicitud,
        Deposito deposito,
        bool autorizaExcepcion,
        CancellationToken cancellationToken)
    {
        if (!autorizaExcepcion)
        {
            return ErrorContexto(
                ErroresCompras.FueraDeAlcance,
                "Una recepción directa exige la autorización de administración.");
        }

        if (solicitud.IdOrden is not null)
        {
            return ErrorContexto(
                ErroresCompras.RecepcionInvalida,
                "Una recepción directa no se asocia a una orden: se vincula a otra recepción.");
        }

        if (string.IsNullOrWhiteSpace(solicitud.Motivo))
        {
            return ErrorContexto(
                ErroresCompras.RecepcionInvalida,
                "Una recepción directa exige un motivo.");
        }

        if (solicitud.IdProveedor is not { } idProveedor)
        {
            return ErrorContexto(
                ErroresCompras.RecepcionInvalida,
                "Una recepción directa tiene que indicar el proveedor.");
        }

        var proveedor = await proveedores.ObtenerAsync(idProveedor, cancellationToken);
        if (proveedor is null)
        {
            return ErrorContexto(ErroresCompras.ReferenciaInvalida, "El proveedor no existe.");
        }

        if (!proveedor.Activo)
        {
            return ErrorContexto(
                ErroresCompras.ReferenciaInactiva,
                "Un proveedor inactivo no recibe mercadería nueva.");
        }

        if (solicitud.IdRecepcionOrigen is { } idOrigen)
        {
            var origen = await recepciones.ObtenerAsync(idOrigen, cancellationToken);
            if (origen is null)
            {
                return ErrorContexto(
                    ErroresCompras.ReferenciaInvalida,
                    "La recepción que se complementa no existe.");
            }

            if (origen.IdProveedor != idProveedor || origen.IdSucursal != deposito.IdSucursal)
            {
                return ErrorContexto(
                    ErroresCompras.RecepcionInvalida,
                    "El excedente pertenece a otro proveedor o a otra sucursal que la recepción que complementa.");
            }
        }

        return Resultado<(int, OrdenCompra?)>.Exito((idProveedor, null));
    }

    /// <summary>
    /// Convierte cada renglón a unidad base y arma su efecto sobre la composición
    /// física. Contra una orden manda la instantánea del renglón: el factor que
    /// se pactó al emitir, no el que tenga hoy el catálogo.
    /// </summary>
    private async Task<Resultado<IReadOnlyList<MovimientoRecepcion>>> PrepararRenglonesAsync(
        SolicitudRecepcion solicitud,
        Deposito deposito,
        OrdenCompra? orden,
        int idUsuario,
        bool autorizaExcepcion,
        CancellationToken cancellationToken)
    {
        var fecha = DateTimeOffset.UtcNow;
        var observacion = ComponerObservacion(solicitud, orden);
        var preparados = new List<MovimientoRecepcion>(solicitud.Renglones.Count);

        foreach (var renglon in solicitud.Renglones)
        {
            if (renglon.CantidadRecibida <= 0 || decimal.Truncate(renglon.CantidadRecibida) != renglon.CantidadRecibida)
            {
                return ErrorRenglones(
                    ErroresCompras.DatosInvalidos,
                    "La cantidad recibida debe ser un entero positivo de presentaciones.");
            }

            if (renglon.CantidadRechazada < 0)
            {
                return ErrorRenglones(
                    ErroresCompras.DatosInvalidos,
                    "La cantidad rechazada no puede ser negativa.");
            }

            var idProducto = renglon.IdProducto;
            var idPresentacion = renglon.IdPresentacion;
            decimal factor;

            if (orden is not null)
            {
                var origen = orden.Renglones.FirstOrDefault(r => r.IdRenglon == renglon.IdOrdenRenglon);
                if (origen is null)
                {
                    return ErrorRenglones(
                        ErroresCompras.RecepcionInvalida,
                        "El renglón informado no pertenece a la orden.");
                }

                if (origen.FactorAplicado is not { } factorPactado)
                {
                    return ErrorRenglones(
                        ErroresCompras.RecepcionInvalida,
                        "El renglón de la orden no conserva el factor de conversión de la emisión.");
                }

                // Una sobreentrega no se acepta contra la orden. El repositorio
                // repite el control con la fila bloqueada; esto solo evita llegar
                // hasta ahí con un error que ya se puede explicar mejor.
                if (renglon.CantidadRecibida > origen.Pendiente)
                {
                    return ErrorRenglones(
                        ErroresCompras.SobreEntrega,
                        "La cantidad supera lo pendiente del renglón: el excedente va por una recepción directa vinculada.");
                }

                idProducto = origen.IdProducto;
                idPresentacion = origen.IdPresentacion;
                factor = factorPactado;
            }
            else
            {
                var presentacion = await presentaciones.ObtenerAsync(idPresentacion, cancellationToken);
                if (presentacion is null || presentacion.IdProducto != idProducto)
                {
                    return ErrorRenglones(
                        ErroresCompras.ReferenciaInvalida,
                        "La presentación no existe o pertenece a otro producto.");
                }

                if (!presentacion.Activo || !presentacion.HabilitadaCompra)
                {
                    return ErrorRenglones(
                        ErroresCompras.ReferenciaInactiva,
                        "La presentación no está habilitada para comprar.");
                }

                if (renglon.CostoUnitarioReal is null)
                {
                    return ErrorRenglones(
                        ErroresCompras.RecepcionInvalida,
                        "Una recepción directa informa el costo de cada renglón: no hay una orden que lo aporte.");
                }

                factor = presentacion.FactorBase;
            }

            if (renglon.CostoUnitarioReal is { } costoReal)
            {
                if (!autorizaExcepcion)
                {
                    return ErrorRenglones(
                        ErroresCompras.FueraDeAlcance,
                        "Registrar un costo real exige la autorización de administración.");
                }

                if (costoReal < 0 || !Cantidades.RespetaPrecision(costoReal, DecimalesImporte))
                {
                    return ErrorRenglones(
                        ErroresCompras.DatosInvalidos,
                        $"El costo real no puede ser negativo ni tener más de {DecimalesImporte} decimales.");
                }
            }

            var producto = await productos.ObtenerAsync(idProducto, cancellationToken);
            if (producto is null)
            {
                return ErrorRenglones(ErroresCompras.ReferenciaInvalida, "El producto no existe.");
            }

            // Contra una orden, un producto o una presentación que se desactivó
            // después de emitir igual se recibe: la orden conserva su instantánea
            // y la mercadería ya llegó.
            if (orden is null && producto.Estado != EstadosProducto.Activo)
            {
                return ErrorRenglones(
                    ErroresCompras.ReferenciaInactiva,
                    "Una recepción directa solo ingresa productos activos.");
            }

            var unidadBase = await unidades.ObtenerUnidadAsync(producto.IdUnidadBase, cancellationToken);
            if (unidadBase is null)
            {
                return ErrorRenglones(
                    ErroresCompras.ReferenciaInvalida,
                    "La unidad base del producto no existe.");
            }

            var cantidadBase = renglon.CantidadRecibida * factor;
            if (!Cantidades.EsCantidadBaseValida(cantidadBase, unidadBase))
            {
                return ErrorRenglones(
                    ErroresCompras.DatosInvalidos,
                    $"La conversión produce {cantidadBase}, que excede la precisión de {unidadBase.Nombre}.");
            }

            var actual = await presentaciones.ObtenerAsync(idPresentacion, cancellationToken);
            if (actual is null)
            {
                return ErrorRenglones(ErroresCompras.ReferenciaInvalida, "La presentación no existe.");
            }

            if (producto.TipoFisico == TiposFisicos.Granel && !actual.ContenedorReposicion)
            {
                return ErrorRenglones(
                    ErroresCompras.DatosInvalidos,
                    "Un producto a granel ingresa mediante una presentación marcada como contenedor de reposición.");
            }

            preparados.Add(new MovimientoRecepcion(
                Normalizar(renglon, idProducto, idPresentacion, solicitud),
                new SolicitudMovimiento(
                    idProducto,
                    deposito.IdDeposito,
                    TiposMovimiento.Ingreso,
                    cantidadBase,
                    idPresentacion,
                    renglon.CantidadRecibida,
                    factor,
                    null,
                    observacion,
                    null,
                    null,
                    fecha,
                    idUsuario),
                new EfectoComposicion(
                    producto.TipoFisico,
                    idPresentacion,
                    actual.FactorBase,
                    renglon.CantidadRecibida,
                    actual.ContenedorReposicion,
                    actual.EsBase)));
        }

        return Resultado<IReadOnlyList<MovimientoRecepcion>>.Exito(preparados);
    }

    /// <summary>
    /// Una recepción directa no tiene costo ordenado del que diferir, pero la
    /// base exige un motivo junto al costo real. Se usa el motivo de la
    /// recepción, que es el que autoriza la operación entera.
    /// </summary>
    private static SolicitudRenglonRecepcion Normalizar(
        SolicitudRenglonRecepcion renglon,
        int idProducto,
        int idPresentacion,
        SolicitudRecepcion solicitud)
    {
        var motivo = string.IsNullOrWhiteSpace(renglon.MotivoDiferencia)
            ? solicitud.Motivo
            : Normalizacion.Texto(renglon.MotivoDiferencia);

        return renglon with
        {
            IdProducto = idProducto,
            IdPresentacion = idPresentacion,
            MotivoDiferencia = renglon.CostoUnitarioReal is null ? null : motivo
        };
    }

    private static string? ComponerObservacion(SolicitudRecepcion solicitud, OrdenCompra? orden)
    {
        // El movimiento nombra los dos documentos: su referencia apunta a la
        // recepción y la observación deja el número de orden a la vista.
        var propia = string.IsNullOrWhiteSpace(solicitud.Observacion)
            ? null
            : Normalizacion.Texto(solicitud.Observacion);

        if (orden is null)
        {
            return propia;
        }

        return propia is null ? $"Orden {orden.Numero}" : $"Orden {orden.Numero}. {propia}";
    }

    private static Resultado<RecepcionConfirmada> Error(string codigo, string mensaje)
    {
        return Resultado<RecepcionConfirmada>.Error(codigo, mensaje);
    }

    private static Resultado<(int Proveedor, OrdenCompra? Orden)> ErrorContexto(string codigo, string mensaje)
    {
        return Resultado<(int, OrdenCompra?)>.Error(codigo, mensaje);
    }

    private static Resultado<IReadOnlyList<MovimientoRecepcion>> ErrorRenglones(string codigo, string mensaje)
    {
        return Resultado<IReadOnlyList<MovimientoRecepcion>>.Error(codigo, mensaje);
    }

    private static string Codigo(ResultadoRecepcion estado)
    {
        return estado switch
        {
            ResultadoRecepcion.OrdenNoDisponible => ErroresCompras.TransicionInvalida,
            ResultadoRecepcion.SobreEntrega => ErroresCompras.SobreEntrega,
            ResultadoRecepcion.RenglonAjeno => ErroresCompras.RecepcionInvalida,
            ResultadoRecepcion.ComposicionInsuficiente => ErroresCompras.RecepcionInvalida,
            _ => ErroresCompras.RecepcionInvalida
        };
    }

    private static string Mensaje(ResultadoRecepcion estado)
    {
        return estado switch
        {
            ResultadoRecepcion.OrdenNoDisponible =>
                "La orden dejó de admitir recepciones mientras se confirmaba.",
            ResultadoRecepcion.SobreEntrega =>
                "Otra recepción tomó lo pendiente: el excedente va por una recepción directa vinculada.",
            ResultadoRecepcion.RenglonAjeno =>
                "Algún renglón informado no pertenece a la orden.",
            ResultadoRecepcion.ComposicionInsuficiente =>
                "La composición física del depósito no admite ese ingreso.",
            _ => "El ingreso no pudo confirmarse."
        };
    }
}
