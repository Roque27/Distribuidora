using Distribuidora.Backend.Catalogo;

namespace Distribuidora.Backend.Inventario;

/// <summary>
/// Solicitud tal como llega de la API: la cantidad puede venir expresada en una
/// presentación, y el servicio la normaliza a la unidad base del producto.
/// </summary>
public sealed record SolicitudOperacion(
    int IdProducto,
    int IdDeposito,
    decimal Cantidad,
    int? IdPresentacion,
    int? IdMotivoAjuste,
    string? Observacion,
    DateTimeOffset? FechaDocumento);

public sealed class InventarioService
{
    private readonly IInventarioRepository inventario;
    private readonly IAdministracionRepository administracion;
    private readonly IProductoRepository productos;
    private readonly IPresentacionRepository presentaciones;
    private readonly IUnidadRepository unidades;

    public InventarioService(
        IInventarioRepository inventario,
        IAdministracionRepository administracion,
        IProductoRepository productos,
        IPresentacionRepository presentaciones,
        IUnidadRepository unidades)
    {
        this.inventario = inventario;
        this.administracion = administracion;
        this.productos = productos;
        this.presentaciones = presentaciones;
        this.unidades = unidades;
    }

    public Task<IReadOnlyList<Existencia>> ListarExistenciasAsync(
        int? idDeposito,
        int? idProducto,
        CancellationToken cancellationToken = default)
    {
        return inventario.ListarExistenciasAsync(idDeposito, idProducto, cancellationToken);
    }

    public Task<IReadOnlyList<Movimiento>> ListarMovimientosAsync(
        int idProducto,
        int? idDeposito,
        int limite,
        CancellationToken cancellationToken = default)
    {
        return inventario.ListarMovimientosAsync(idProducto, idDeposito, Math.Clamp(limite, 1, 500), cancellationToken);
    }

    public Task<Resultado<ResultadoMovimiento>> IngresarAsync(
        SolicitudOperacion solicitud,
        int idUsuario,
        CancellationToken cancellationToken = default)
    {
        return OperarAsync(solicitud, idUsuario, TiposMovimiento.Ingreso, cancellationToken);
    }

    public Task<Resultado<ResultadoMovimiento>> EgresarAsync(
        SolicitudOperacion solicitud,
        int idUsuario,
        CancellationToken cancellationToken = default)
    {
        return OperarAsync(solicitud, idUsuario, TiposMovimiento.Egreso, cancellationToken);
    }

    /// <summary>
    /// Registra el stock contado y genera un movimiento por la diferencia contra
    /// el saldo teórico. No reemplaza movimientos anteriores.
    /// </summary>
    public async Task<Resultado<ResultadoMovimiento>> AjustarAsync(
        SolicitudOperacion solicitud,
        int idUsuario,
        CancellationToken cancellationToken = default)
    {
        var contexto = await ResolverAsync(solicitud, idUsuario, cancellationToken);
        if (!contexto.EsExito)
        {
            return Resultado<ResultadoMovimiento>.Error(contexto.Codigo!, contexto.Mensaje!);
        }

        var datos = contexto.Valor!;
        if (solicitud.IdMotivoAjuste is not { } idMotivo)
        {
            return Resultado<ResultadoMovimiento>.Error(
                ErroresInventario.DatosInvalidos,
                "Un ajuste exige un motivo del catálogo.");
        }

        var motivo = await administracion.ObtenerMotivoAsync(idMotivo, cancellationToken);
        if (motivo is null || !motivo.Activo)
        {
            return Resultado<ResultadoMovimiento>.Error(
                ErroresInventario.ReferenciaInvalida,
                "El motivo de ajuste no existe o está inactivo.");
        }

        var saldoTeorico = await inventario.ObtenerExistenciaAsync(
            solicitud.IdProducto,
            solicitud.IdDeposito,
            cancellationToken);

        var diferencia = datos.CantidadBase - saldoTeorico;
        if (diferencia == 0)
        {
            return Resultado<ResultadoMovimiento>.Error(
                ErroresInventario.SinDiferencia,
                "El stock contado coincide con el teórico: no se genera un movimiento vacío.");
        }

        // Un ajuste cambia la cantidad base sin decir qué empaques cambiaron.
        // Para productos con composición eso rompería la conciliación, así que
        // se resuelve con aperturas y ajustes por estado en una historia
        // posterior.
        if (datos.Efecto.TipoFisico != TiposFisicos.Simple)
        {
            return Resultado<ResultadoMovimiento>.Error(
                ErroresInventario.DatosInvalidos,
                "Un producto con composición física no se ajusta por cantidad base en este alcance.");
        }

        var (estado, movimiento) = await inventario.RegistrarAsync(
            new SolicitudMovimiento(
                solicitud.IdProducto,
                solicitud.IdDeposito,
                TiposMovimiento.Ajuste,
                diferencia,
                datos.IdPresentacion,
                datos.CantidadOriginal,
                datos.Factor,
                idMotivo,
                solicitud.Observacion,
                null,
                null,
                solicitud.FechaDocumento ?? DateTimeOffset.UtcNow,
                idUsuario),
            EfectoComposicion.Ninguno,
            cancellationToken);

        // Pasa por la misma traducción que el resto de las operaciones. Antes
        // tenía la suya, que convertía cualquier resultado no confirmado en
        // "dejaría la existencia en negativo": con eso, un ajuste frenado por
        // mercadería reservada mentía sobre el motivo y mandaba al operador a
        // reponer stock que ya estaba en el depósito.
        return Traducir(estado, movimiento, "El ajuste dejaría la existencia en negativo.");
    }

    public async Task<Resultado<ResultadoMovimiento>> TransferirAsync(
        SolicitudOperacion solicitud,
        int idDepositoDestino,
        int idUsuario,
        CancellationToken cancellationToken = default)
    {
        if (solicitud.IdDeposito == idDepositoDestino)
        {
            return Resultado<ResultadoMovimiento>.Error(
                ErroresInventario.TransferenciaInvalida,
                "El depósito de origen y el de destino son el mismo.");
        }

        var contexto = await ResolverAsync(solicitud, idUsuario, cancellationToken);
        if (!contexto.EsExito)
        {
            return Resultado<ResultadoMovimiento>.Error(contexto.Codigo!, contexto.Mensaje!);
        }

        var destino = await administracion.ObtenerDepositoAsync(idDepositoDestino, cancellationToken);
        if (destino is null)
        {
            return Resultado<ResultadoMovimiento>.Error(
                ErroresInventario.ReferenciaInvalida,
                "El depósito de destino no existe.");
        }

        if (!destino.Activo)
        {
            return Resultado<ResultadoMovimiento>.Error(
                ErroresInventario.ReferenciaInactiva,
                "El depósito de destino está inactivo.");
        }

        var datos = contexto.Valor!;
        if (destino.IdSucursal != datos.IdSucursal)
        {
            return Resultado<ResultadoMovimiento>.Error(
                ErroresInventario.TransferenciaInvalida,
                "Las transferencias entre sucursales quedan fuera del alcance actual.");
        }

        var referencia = Guid.NewGuid().ToString("N");
        var fecha = solicitud.FechaDocumento ?? DateTimeOffset.UtcNow;

        var salida = new SolicitudMovimiento(
            solicitud.IdProducto, solicitud.IdDeposito, TiposMovimiento.TransferenciaSalida,
            datos.CantidadBase, datos.IdPresentacion, datos.CantidadOriginal, datos.Factor,
            null, solicitud.Observacion, "TRANSFERENCIA", referencia, fecha, idUsuario);

        var entrada = new SolicitudMovimiento(
            solicitud.IdProducto, idDepositoDestino, TiposMovimiento.TransferenciaEntrada,
            datos.CantidadBase, datos.IdPresentacion, datos.CantidadOriginal, datos.Factor,
            null, solicitud.Observacion, "TRANSFERENCIA", referencia, fecha, idUsuario);

        var (estado, movimientoSalida, _) = await inventario.TransferirAsync(
            salida, entrada, datos.Efecto, cancellationToken);

        return Traducir(estado, movimientoSalida, "El depósito de origen no tiene existencia suficiente.");
    }

    /// <summary>
    /// Abre empaques cerrados y entrega su contenido. La cantidad base no
    /// cambia; una diferencia real al abrir se registra aparte como ajuste.
    /// </summary>
    public async Task<Resultado<ResultadoMovimiento>> AbrirEmpaqueAsync(
        SolicitudApertura solicitud,
        int idUsuario,
        CancellationToken cancellationToken = default)
    {
        var contexto = await ResolverAsync(
            new SolicitudOperacion(
                solicitud.IdProducto, solicitud.IdDeposito, solicitud.Cantidad,
                solicitud.IdPresentacion, null, solicitud.Observacion, null),
            idUsuario,
            cancellationToken);

        if (!contexto.EsExito)
        {
            return Resultado<ResultadoMovimiento>.Error(contexto.Codigo!, contexto.Mensaje!);
        }

        var padre = await presentaciones.ObtenerAsync(solicitud.IdPresentacion, cancellationToken);
        if (padre is null || !padre.PermiteApertura)
        {
            return Resultado<ResultadoMovimiento>.Error(
                ErroresInventario.DatosInvalidos,
                "La presentación no existe o no está configurada para abrirse.");
        }

        var (idHija, cantidadHija) = await presentaciones.ObtenerComposicionAsync(
            solicitud.IdPresentacion, cancellationToken);
        if (idHija is null)
        {
            return Resultado<ResultadoMovimiento>.Error(
                ErroresInventario.DatosInvalidos,
                "La presentación no declara qué contiene: no se puede saber qué entrega al abrirse.");
        }

        var hija = await presentaciones.ObtenerAsync(idHija.Value, cancellationToken);
        var datos = contexto.Valor!;

        var (estado, movimiento) = await inventario.AbrirEmpaqueAsync(
            new SolicitudMovimiento(
                solicitud.IdProducto, solicitud.IdDeposito, TiposMovimiento.Apertura,
                solicitud.Cantidad * padre.FactorBase, solicitud.IdPresentacion,
                solicitud.Cantidad, padre.FactorBase, null, solicitud.Observacion,
                null, null, DateTimeOffset.UtcNow, idUsuario),
            solicitud.IdPresentacion,
            solicitud.Cantidad,
            idHija.Value,
            cantidadHija,
            hija!.EsBase,
            cancellationToken);

        return Traducir(estado, movimiento, "No hay tantos empaques cerrados de esa presentación.");
    }

    public async Task<Resultado<ResultadoMovimiento>> AbrirContenedorAsync(
        SolicitudApertura solicitud,
        int idUsuario,
        CancellationToken cancellationToken = default)
    {
        if (solicitud.IdContenedor is not { } idContenedor)
        {
            return Resultado<ResultadoMovimiento>.Error(
                ErroresInventario.DatosInvalidos,
                "Hay que indicar qué contenedor se abre: cada uno conserva su propio remanente.");
        }

        // La cantidad no la informa el operador: la pone el contenedor. Solo se
        // validan las referencias y el alcance de sucursal.
        var acceso = await ValidarAccesoAsync(
            solicitud.IdProducto, solicitud.IdDeposito, idUsuario, cancellationToken);
        if (!acceso.EsExito)
        {
            return Resultado<ResultadoMovimiento>.Error(acceso.Codigo!, acceso.Mensaje!);
        }

        var (estado, movimiento) = await inventario.AbrirContenedorAsync(
            new SolicitudMovimiento(
                solicitud.IdProducto, solicitud.IdDeposito, TiposMovimiento.Apertura,
                0m, null, null, null, null, solicitud.Observacion,
                null, null, DateTimeOffset.UtcNow, idUsuario),
            idContenedor,
            cancellationToken);

        return Traducir(estado, movimiento, "El contenedor no existe en ese depósito o ya está abierto.");
    }

    public Task<ComposicionFisica?> ObtenerComposicionAsync(
        int idProducto,
        int idDeposito,
        CancellationToken cancellationToken = default)
    {
        return inventario.ObtenerComposicionAsync(idProducto, idDeposito, cancellationToken);
    }

    private static Resultado<ResultadoMovimiento> Traducir(
        ResultadoRegistro estado,
        ResultadoMovimiento? movimiento,
        string mensajeStock)
    {
        return estado switch
        {
            ResultadoRegistro.Confirmado => Resultado<ResultadoMovimiento>.Exito(movimiento!),
            ResultadoRegistro.ComposicionInsuficiente => Resultado<ResultadoMovimiento>.Error(
                ErroresInventario.ComposicionInsuficiente,
                "La composición física no tiene esa mercadería en un estado consumible."),
            ResultadoRegistro.StockReservado => Resultado<ResultadoMovimiento>.Error(
                ErroresInventario.StockReservado,
                "La mercadería está en el depósito pero reservada para pedidos. "
                + "Liberá o despachá el pedido que la retiene."),
            _ => Resultado<ResultadoMovimiento>.Error(ErroresInventario.StockInsuficiente, mensajeStock)
        };
    }

    private async Task<Resultado<ResultadoMovimiento>> OperarAsync(
        SolicitudOperacion solicitud,
        int idUsuario,
        string tipo,
        CancellationToken cancellationToken)
    {
        var contexto = await ResolverAsync(solicitud, idUsuario, cancellationToken);
        if (!contexto.EsExito)
        {
            return Resultado<ResultadoMovimiento>.Error(contexto.Codigo!, contexto.Mensaje!);
        }

        var datos = contexto.Valor!;

        // Un granel solo ingresa mediante un contenedor de reposición: sin él no
        // habría dónde alojar la mercadería y la composición no cerraría.
        if (datos.Efecto.TipoFisico == TiposFisicos.Granel
            && tipo == TiposMovimiento.Ingreso
            && !datos.Efecto.RequiereContenedores)
        {
            return Resultado<ResultadoMovimiento>.Error(
                ErroresInventario.DatosInvalidos,
                "Un producto a granel ingresa mediante una presentación marcada como contenedor de reposición.");
        }

        var (estado, movimiento) = await inventario.RegistrarAsync(
            new SolicitudMovimiento(
                solicitud.IdProducto,
                solicitud.IdDeposito,
                tipo,
                datos.CantidadBase,
                datos.IdPresentacion,
                datos.CantidadOriginal,
                datos.Factor,
                null,
                solicitud.Observacion,
                null,
                null,
                solicitud.FechaDocumento ?? DateTimeOffset.UtcNow,
                idUsuario),
            datos.Efecto,
            cancellationToken);

        return Traducir(estado, movimiento, "La existencia del depósito no alcanza para ese egreso.");
    }

    /// <summary>
    /// Una operación ya validada y convertida a unidad base, con el efecto que
    /// tiene sobre la composición física.
    ///
    /// Es público porque el despacho de US017 necesita exactamente esto y tiene
    /// que aplicarlo dentro de su propia transacción, junto con el consumo de las
    /// reservas. Si armara la conversión por su cuenta, el día que cambie una
    /// regla de precisión o de empaque habría dos lugares donde cambiarla.
    /// </summary>
    public sealed record ContextoMovimiento(
        decimal CantidadBase,
        int? IdPresentacion,
        decimal? CantidadOriginal,
        decimal? Factor,
        int IdSucursal,
        EfectoComposicion Efecto);

    /// <summary>
    /// Valida referencias, alcance de sucursal y precisión, y convierte la
    /// cantidad a la unidad base conservando lo que se informó originalmente.
    /// </summary>
    /// <summary>
    /// Valida producto, depósito y alcance de sucursal sin mirar cantidades.
    /// Lo usan las operaciones cuya cantidad no la informa el operador.
    /// </summary>
    private async Task<Resultado> ValidarAccesoAsync(
        int idProducto,
        int idDeposito,
        int idUsuario,
        CancellationToken cancellationToken)
    {
        var producto = await productos.ObtenerAsync(idProducto, cancellationToken);
        if (producto is null)
        {
            return Resultado.Error(ErroresInventario.ReferenciaInvalida, "El producto no existe.");
        }

        if (producto.Estado != EstadosProducto.Activo)
        {
            return Resultado.Error(
                ErroresInventario.ReferenciaInactiva,
                "Solo un producto activo admite movimientos nuevos.");
        }

        var deposito = await administracion.ObtenerDepositoAsync(idDeposito, cancellationToken);
        if (deposito is null)
        {
            return Resultado.Error(ErroresInventario.ReferenciaInvalida, "El depósito no existe.");
        }

        if (!deposito.Activo)
        {
            return Resultado.Error(ErroresInventario.ReferenciaInactiva, "El depósito está inactivo.");
        }

        var alcance = await administracion.ListarSucursalesDeUsuarioAsync(idUsuario, cancellationToken);
        return alcance.Contains(deposito.IdSucursal)
            ? Resultado.Exito()
            : Resultado.Error(
                ErroresInventario.FueraDeAlcance,
                "El usuario no opera en la sucursal de ese depósito.");
    }

    public async Task<Resultado<ContextoMovimiento>> ResolverAsync(
        SolicitudOperacion solicitud,
        int idUsuario,
        CancellationToken cancellationToken = default)
    {
        if (solicitud.Cantidad <= 0)
        {
            return Resultado<ContextoMovimiento>.Error(
                ErroresInventario.DatosInvalidos,
                "La cantidad debe ser positiva.");
        }

        var producto = await productos.ObtenerAsync(solicitud.IdProducto, cancellationToken);
        if (producto is null)
        {
            return Resultado<ContextoMovimiento>.Error(
                ErroresInventario.ReferenciaInvalida, "El producto no existe.");
        }

        if (producto.Estado != EstadosProducto.Activo)
        {
            return Resultado<ContextoMovimiento>.Error(
                ErroresInventario.ReferenciaInactiva,
                "Solo un producto activo admite movimientos nuevos.");
        }

        var deposito = await administracion.ObtenerDepositoAsync(solicitud.IdDeposito, cancellationToken);
        if (deposito is null)
        {
            return Resultado<ContextoMovimiento>.Error(
                ErroresInventario.ReferenciaInvalida, "El depósito no existe.");
        }

        if (!deposito.Activo)
        {
            return Resultado<ContextoMovimiento>.Error(
                ErroresInventario.ReferenciaInactiva, "El depósito está inactivo.");
        }

        var alcance = await administracion.ListarSucursalesDeUsuarioAsync(idUsuario, cancellationToken);
        if (!alcance.Contains(deposito.IdSucursal))
        {
            return Resultado<ContextoMovimiento>.Error(
                ErroresInventario.FueraDeAlcance,
                "El usuario no opera en la sucursal de ese depósito.");
        }

        var unidadBase = await unidades.ObtenerUnidadAsync(producto.IdUnidadBase, cancellationToken);
        if (unidadBase is null)
        {
            return Resultado<ContextoMovimiento>.Error(
                ErroresInventario.ReferenciaInvalida, "La unidad base del producto no existe.");
        }

        if (solicitud.IdPresentacion is not { } idPresentacion)
        {
            if (!Cantidades.EsCantidadBaseValida(solicitud.Cantidad, unidadBase))
            {
                return Resultado<ContextoMovimiento>.Error(
                    ErroresInventario.PrecisionInvalida,
                    $"La cantidad admite hasta {unidadBase.Decimales} decimales en {unidadBase.Nombre}.");
            }

            // Un producto empaquetado siempre mueve alguna presentación: sin
            // ella no habría forma de saber qué empaques cambiaron.
            if (producto.TipoFisico == TiposFisicos.UnitarioEmpaquetado)
            {
                var lista = await presentaciones.ListarPorProductoAsync(producto.IdProducto, cancellationToken);
                var baseComercial = lista.FirstOrDefault(p => p.EsBase && p.Activo);
                if (baseComercial is null)
                {
                    return Resultado<ContextoMovimiento>.Error(
                        ErroresInventario.DatosInvalidos,
                        "El producto empaquetado no tiene una presentación base activa para registrar unidades sueltas.");
                }

                return Resultado<ContextoMovimiento>.Exito(new ContextoMovimiento(
                    solicitud.Cantidad, null, null, null, deposito.IdSucursal,
                    new EfectoComposicion(
                        producto.TipoFisico, baseComercial.IdPresentacion, 1m,
                        solicitud.Cantidad, false, true)));
            }

            var efectoSimple = producto.TipoFisico == TiposFisicos.Granel
                ? new EfectoComposicion(producto.TipoFisico, null, 0m, 0m, false, false)
                : EfectoComposicion.Ninguno;

            return Resultado<ContextoMovimiento>.Exito(new ContextoMovimiento(
                solicitud.Cantidad, null, null, null, deposito.IdSucursal, efectoSimple));
        }

        var presentacion = await presentaciones.ObtenerAsync(idPresentacion, cancellationToken);
        if (presentacion is null || presentacion.IdProducto != producto.IdProducto)
        {
            return Resultado<ContextoMovimiento>.Error(
                ErroresInventario.ReferenciaInvalida,
                "La presentación no existe o pertenece a otro producto.");
        }

        if (!presentacion.Activo)
        {
            return Resultado<ContextoMovimiento>.Error(
                ErroresInventario.ReferenciaInactiva,
                "Una presentación inactiva no se usa en movimientos nuevos.");
        }

        if (decimal.Truncate(solicitud.Cantidad) != solicitud.Cantidad)
        {
            return Resultado<ContextoMovimiento>.Error(
                ErroresInventario.DatosInvalidos,
                "La cantidad de presentaciones debe ser entera.");
        }

        // El factor se toma de la presentación y viaja con el movimiento: un
        // cambio posterior en el catálogo no puede reescribir este registro.
        var cantidadBase = solicitud.Cantidad * presentacion.FactorBase;
        if (!Cantidades.EsCantidadBaseValida(cantidadBase, unidadBase))
        {
            return Resultado<ContextoMovimiento>.Error(
                ErroresInventario.PrecisionInvalida,
                $"La conversión produce {cantidadBase}, que excede la precisión de {unidadBase.Nombre}.");
        }

        return Resultado<ContextoMovimiento>.Exito(new ContextoMovimiento(
            cantidadBase,
            idPresentacion,
            solicitud.Cantidad,
            presentacion.FactorBase,
            deposito.IdSucursal,
            new EfectoComposicion(
                producto.TipoFisico,
                idPresentacion,
                presentacion.FactorBase,
                solicitud.Cantidad,
                presentacion.ContenedorReposicion,
                presentacion.EsBase)));
    }
}
