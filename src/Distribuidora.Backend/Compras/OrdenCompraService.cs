using Distribuidora.Backend.Catalogo;
using Distribuidora.Backend.Inventario;

namespace Distribuidora.Backend.Compras;

public sealed record SolicitudOrdenCompra(
    int IdProveedor,
    int IdSucursal,
    string? Observacion,
    DateTimeOffset? FechaDocumento,
    IReadOnlyList<SolicitudRenglonOrden> Renglones);

public sealed class OrdenCompraService
{
    /// <summary>
    /// Decimales de un importe. Las compras usan la moneda única de la
    /// instalación, así que no hay una escala por documento que consultar.
    /// </summary>
    private const int DecimalesImporte = 2;

    private readonly IOrdenCompraRepository ordenes;
    private readonly IProveedorRepository proveedores;
    private readonly IAdministracionRepository administracion;
    private readonly IProductoRepository productos;
    private readonly IPresentacionRepository presentaciones;

    public OrdenCompraService(
        IOrdenCompraRepository ordenes,
        IProveedorRepository proveedores,
        IAdministracionRepository administracion,
        IProductoRepository productos,
        IPresentacionRepository presentaciones)
    {
        this.ordenes = ordenes;
        this.proveedores = proveedores;
        this.administracion = administracion;
        this.productos = productos;
        this.presentaciones = presentaciones;
    }

    public Task<Pagina<OrdenCompra>> BuscarAsync(
        FiltroOrdenes filtro,
        CancellationToken cancellationToken = default)
    {
        return ordenes.BuscarAsync(filtro, cancellationToken);
    }

    public Task<OrdenCompra?> ObtenerAsync(int idOrden, CancellationToken cancellationToken = default)
    {
        return ordenes.ObtenerAsync(idOrden, cancellationToken);
    }

    public async Task<Resultado<OrdenCompra>> CrearAsync(
        SolicitudOrdenCompra solicitud,
        int idUsuario,
        CancellationToken cancellationToken = default)
    {
        var preparacion = await PrepararAsync(solicitud, idUsuario, cancellationToken);
        if (!preparacion.EsExito)
        {
            return Resultado<OrdenCompra>.Error(preparacion.Codigo!, preparacion.Mensaje!);
        }

        var renglones = preparacion.Valor!;
        var idOrden = await ordenes.CrearAsync(
            solicitud.IdProveedor,
            solicitud.IdSucursal,
            string.IsNullOrWhiteSpace(solicitud.Observacion) ? null : Normalizacion.Texto(solicitud.Observacion),
            solicitud.FechaDocumento ?? DateTimeOffset.UtcNow,
            idUsuario,
            renglones,
            renglones.Sum(r => r.Subtotal),
            cancellationToken);

        return Resultado<OrdenCompra>.Exito((await ordenes.ObtenerAsync(idOrden, cancellationToken))!);
    }

    /// <summary>
    /// Reemplaza el contenido de un borrador. Una orden emitida no pasa por acá:
    /// ya no admite cambios que alteren cantidades ni importes.
    /// </summary>
    public async Task<Resultado<OrdenCompra>> ActualizarAsync(
        int idOrden,
        SolicitudOrdenCompra solicitud,
        int idUsuario,
        CancellationToken cancellationToken = default)
    {
        var actual = await ordenes.ObtenerAsync(idOrden, cancellationToken);
        if (actual is null)
        {
            return Resultado<OrdenCompra>.Error(ErroresCompras.NoEncontrado, "La orden no existe.");
        }

        if (actual.Estado != EstadosOrden.Borrador)
        {
            return Resultado<OrdenCompra>.Error(
                ErroresCompras.TransicionInvalida,
                "Solo un borrador admite cambios de cantidades o importes.");
        }

        var preparacion = await PrepararAsync(
            solicitud with { IdProveedor = actual.IdProveedor, IdSucursal = actual.IdSucursal },
            idUsuario,
            cancellationToken);
        if (!preparacion.EsExito)
        {
            return Resultado<OrdenCompra>.Error(preparacion.Codigo!, preparacion.Mensaje!);
        }

        var renglones = preparacion.Valor!;
        var actualizado = await ordenes.ReemplazarRenglonesAsync(
            idOrden,
            string.IsNullOrWhiteSpace(solicitud.Observacion) ? null : Normalizacion.Texto(solicitud.Observacion),
            renglones,
            renglones.Sum(r => r.Subtotal),
            cancellationToken);

        return actualizado
            ? Resultado<OrdenCompra>.Exito((await ordenes.ObtenerAsync(idOrden, cancellationToken))!)
            : Resultado<OrdenCompra>.Error(
                ErroresCompras.TransicionInvalida,
                "La orden dejó de ser un borrador mientras se editaba.");
    }

    public async Task<Resultado<OrdenCompra>> EmitirAsync(
        int idOrden,
        int idUsuario,
        CancellationToken cancellationToken = default)
    {
        var transicion = await ValidarTransicionAsync(
            idOrden, EstadosOrden.Emitida, idUsuario, cancellationToken);
        if (!transicion.EsExito)
        {
            return Resultado<OrdenCompra>.Error(transicion.Codigo!, transicion.Mensaje!);
        }

        if (transicion.Valor!.Renglones.Count == 0)
        {
            return Resultado<OrdenCompra>.Error(
                ErroresCompras.SinRenglones,
                "Una orden sin renglones no se emite.");
        }

        var emitida = await ordenes.EmitirAsync(idOrden, cancellationToken);

        return emitida
            ? Resultado<OrdenCompra>.Exito((await ordenes.ObtenerAsync(idOrden, cancellationToken))!)
            : Resultado<OrdenCompra>.Error(
                ErroresCompras.TransicionInvalida,
                "La orden dejó de ser un borrador mientras se emitía.");
    }

    public async Task<Resultado<OrdenCompra>> CancelarAsync(
        int idOrden,
        int idUsuario,
        CancellationToken cancellationToken = default)
    {
        var transicion = await ValidarTransicionAsync(
            idOrden, EstadosOrden.Cancelada, idUsuario, cancellationToken);
        if (!transicion.EsExito)
        {
            return Resultado<OrdenCompra>.Error(transicion.Codigo!, transicion.Mensaje!);
        }

        var cancelada = await ordenes.CancelarAsync(idOrden, cancellationToken);

        return cancelada
            ? Resultado<OrdenCompra>.Exito((await ordenes.ObtenerAsync(idOrden, cancellationToken))!)
            : Resultado<OrdenCompra>.Error(
                ErroresCompras.TransicionInvalida,
                "La orden cambió de estado mientras se cancelaba.");
    }

    private async Task<Resultado<OrdenCompra>> ValidarTransicionAsync(
        int idOrden,
        string destino,
        int idUsuario,
        CancellationToken cancellationToken)
    {
        var orden = await ordenes.ObtenerAsync(idOrden, cancellationToken);
        if (orden is null)
        {
            return Resultado<OrdenCompra>.Error(ErroresCompras.NoEncontrado, "La orden no existe.");
        }

        var alcance = await administracion.ListarSucursalesDeUsuarioAsync(idUsuario, cancellationToken);
        if (!alcance.Contains(orden.IdSucursal))
        {
            return Resultado<OrdenCompra>.Error(
                ErroresCompras.FueraDeAlcance,
                "El usuario no opera en la sucursal de esa orden.");
        }

        if (!EstadosOrden.PuedeTransicionar(orden.Estado, destino))
        {
            return Resultado<OrdenCompra>.Error(
                ErroresCompras.TransicionInvalida,
                $"Una orden en {orden.Estado} no pasa a {destino}.");
        }

        return Resultado<OrdenCompra>.Exito(orden);
    }

    /// <summary>
    /// Valida proveedor, sucursal y renglones, y calcula los importes. Los
    /// subtotales se redondean a la escala monetaria y el total se arma sumando
    /// subtotales ya redondeados: es lo que después cuadra con el documento.
    /// </summary>
    private async Task<Resultado<IReadOnlyList<RenglonParaGuardar>>> PrepararAsync(
        SolicitudOrdenCompra solicitud,
        int idUsuario,
        CancellationToken cancellationToken)
    {
        var proveedor = await proveedores.ObtenerAsync(solicitud.IdProveedor, cancellationToken);
        if (proveedor is null)
        {
            return Error("El proveedor no existe.", ErroresCompras.ReferenciaInvalida);
        }

        if (!proveedor.Activo)
        {
            return Error(
                "Un proveedor inactivo no se usa en órdenes nuevas.",
                ErroresCompras.ReferenciaInactiva);
        }

        var sucursal = await administracion.ObtenerSucursalAsync(solicitud.IdSucursal, cancellationToken);
        if (sucursal is null)
        {
            return Error("La sucursal no existe.", ErroresCompras.ReferenciaInvalida);
        }

        if (!sucursal.Activo)
        {
            return Error("La sucursal está inactiva.", ErroresCompras.ReferenciaInactiva);
        }

        var alcance = await administracion.ListarSucursalesDeUsuarioAsync(idUsuario, cancellationToken);
        if (!alcance.Contains(solicitud.IdSucursal))
        {
            return Error("El usuario no opera en esa sucursal.", ErroresCompras.FueraDeAlcance);
        }

        if (solicitud.Renglones.Count == 0)
        {
            return Error("La orden necesita al menos un renglón.", ErroresCompras.SinRenglones);
        }

        var renglones = new List<RenglonParaGuardar>(solicitud.Renglones.Count);
        foreach (var renglon in solicitud.Renglones)
        {
            if (renglon.Cantidad <= 0 || decimal.Truncate(renglon.Cantidad) != renglon.Cantidad)
            {
                return Error(
                    "La cantidad de presentaciones debe ser un entero positivo.",
                    ErroresCompras.DatosInvalidos);
            }

            if (renglon.CostoUnitario < 0
                || !Cantidades.RespetaPrecision(renglon.CostoUnitario, DecimalesImporte))
            {
                return Error(
                    $"El costo unitario no puede ser negativo ni tener más de {DecimalesImporte} decimales.",
                    ErroresCompras.DatosInvalidos);
            }

            var producto = await productos.ObtenerAsync(renglon.IdProducto, cancellationToken);
            if (producto is null)
            {
                return Error("El producto no existe.", ErroresCompras.ReferenciaInvalida);
            }

            if (producto.Estado != EstadosProducto.Activo || !producto.Comprable)
            {
                return Error(
                    "Solo un producto activo y comprable entra en una orden de compra.",
                    ErroresCompras.ReferenciaInactiva);
            }

            var presentacion = await presentaciones.ObtenerAsync(renglon.IdPresentacion, cancellationToken);
            if (presentacion is null || presentacion.IdProducto != renglon.IdProducto)
            {
                return Error(
                    "La presentación no existe o pertenece a otro producto.",
                    ErroresCompras.ReferenciaInvalida);
            }

            if (!presentacion.Activo || !presentacion.HabilitadaCompra)
            {
                return Error(
                    "La presentación no está habilitada para comprar.",
                    ErroresCompras.ReferenciaInactiva);
            }

            renglones.Add(new RenglonParaGuardar(
                renglon.IdProducto,
                renglon.IdPresentacion,
                renglon.Cantidad,
                renglon.CostoUnitario,
                decimal.Round(renglon.Cantidad * renglon.CostoUnitario, DecimalesImporte, MidpointRounding.AwayFromZero)));
        }

        return Resultado<IReadOnlyList<RenglonParaGuardar>>.Exito(renglones);
    }

    private static Resultado<IReadOnlyList<RenglonParaGuardar>> Error(string mensaje, string codigo)
    {
        return Resultado<IReadOnlyList<RenglonParaGuardar>>.Error(codigo, mensaje);
    }
}
