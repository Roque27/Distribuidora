using Distribuidora.Backend.Catalogo;
using Distribuidora.Backend.Clientes;
using Distribuidora.Backend.Identity;
using Distribuidora.Backend.Inventario;
using Distribuidora.Backend.Precios;

namespace Distribuidora.Backend.Pedidos;

/// <summary>
/// Quién toma el pedido. Va explícito y no se deduce del contexto HTTP: las
/// reglas de alcance dependen del rol de quien llama, y un servicio que las
/// aplica sin recibirlas no se puede probar.
/// </summary>
public sealed record TomadorDePedido(int IdUsuario, string CodigoRol)
{
    public bool EsVendedor => string.Equals(CodigoRol, RoleCodes.Vendedor, StringComparison.Ordinal);

    public bool EsPreventista =>
        string.Equals(CodigoRol, RoleCodes.Preventista, StringComparison.Ordinal);

    /// <summary>
    /// La cuenta de un comercio, que opera desde Web B2B. No elige cliente: el
    /// suyo sale del vínculo aprobado de US015, y su alcance por sucursal es el
    /// del comercio y no el interno de un empleado.
    /// </summary>
    public bool EsCuentaDeComercio =>
        string.Equals(CodigoRol, RoleCodes.Cliente, StringComparison.Ordinal);

    /// <summary>
    /// Los roles internos de administración toman pedidos de cualquier cliente
    /// activo. El vendedor y el preventista quedan limitados a su cartera.
    /// </summary>
    public bool TieneCarteraPropia => EsVendedor || EsPreventista;
}

/// <summary>
/// Toma y confirmación de pedidos.
///
/// **Los precios no se calculan acá.** Cada renglón pasa por
/// <see cref="CotizacionService"/>, que resuelve el importe según la lista y la
/// sucursal, valida mínimo e incremento del granel y redondea una sola vez sobre
/// el subtotal. La recotización del borrador y el recálculo de la confirmación
/// usan el mismo camino: si fueran dos, un pedido podría confirmarse con un total
/// que nadie vio.
/// </summary>
public sealed class PedidoService
{
    private readonly IPedidoRepository pedidos;
    private readonly IClienteRepository clientes;
    private readonly IAsignacionComercialRepository asignaciones;
    private readonly AsignacionComercialService comercial;
    private readonly CotizacionService cotizaciones;
    private readonly IAdministracionRepository administracion;
    private readonly IAccesoRepository accesos;

    public PedidoService(
        IPedidoRepository pedidos,
        IClienteRepository clientes,
        IAsignacionComercialRepository asignaciones,
        AsignacionComercialService comercial,
        CotizacionService cotizaciones,
        IAdministracionRepository administracion,
        IAccesoRepository accesos)
    {
        this.pedidos = pedidos;
        this.clientes = clientes;
        this.asignaciones = asignaciones;
        this.comercial = comercial;
        this.cotizaciones = cotizaciones;
        this.administracion = administracion;
        this.accesos = accesos;
    }

    public Task<Pagina<Pedido>> BuscarAsync(
        FiltroPedidos filtro,
        CancellationToken cancellationToken = default)
    {
        return pedidos.BuscarAsync(filtro, cancellationToken);
    }

    /// <summary>
    /// Bandeja acotada a lo que el tomador puede ver: su cartera si tiene una,
    /// todo si es administración.
    ///
    /// El recorte se calcula acá y no en el controlador. Un vendedor que pide la
    /// bandeja sin filtros no está haciendo nada raro — es la pantalla inicial —
    /// y si el recorte dependiera de que la pantalla mande el filtro correcto,
    /// pedir la misma URL a mano devolvería los pedidos de toda la instalación.
    /// </summary>
    public async Task<Pagina<Pedido>> BuscarAsync(
        FiltroPedidos filtro,
        TomadorDePedido tomador,
        CancellationToken cancellationToken = default)
    {
        if (!tomador.TieneCarteraPropia && !tomador.EsCuentaDeComercio)
        {
            return await pedidos.BuscarAsync(filtro, cancellationToken);
        }

        if (tomador.EsCuentaDeComercio)
        {
            var vinculado = await accesos.ResolverClienteAsync(tomador.IdUsuario, cancellationToken);
            return await pedidos.BuscarAsync(
                filtro with
                {
                    ClientesPermitidos = vinculado is { } idCliente
                        ? new[] { idCliente }
                        : Array.Empty<int>()
                },
                cancellationToken);
        }

        var tipo = tomador.EsVendedor ? TipoAsignacion.Vendedor : TipoAsignacion.Preventista;
        var cartera = await comercial.ListarCarteraAsync(
            tomador.IdUsuario, tipo, null, cancellationToken);

        return await pedidos.BuscarAsync(
            filtro with { ClientesPermitidos = cartera.ToArray() },
            cancellationToken);
    }

    /// <summary>
    /// Devuelve el pedido. Si es borrador, sus renglones vienen recotizados con
    /// los precios de ahora y los que dejaron de poder cotizarse traen el motivo.
    /// Un pedido confirmado se devuelve tal cual quedó: es una instantánea y
    /// recotizarlo sería reescribir lo que ya se acordó.
    /// </summary>
    public async Task<Pedido?> ObtenerAsync(int idPedido, CancellationToken cancellationToken = default)
    {
        var pedido = await pedidos.ObtenerAsync(idPedido, cancellationToken);
        if (pedido is null || pedido.Estado != EstadosPedido.Borrador)
        {
            return pedido;
        }

        var (renglones, total) = await RecotizarAsync(pedido, cancellationToken);
        return pedido with { Renglones = renglones, Total = total };
    }

    /// <summary>
    /// El mismo pedido, pero comprobando antes que el tomador pueda verlo. Es lo
    /// que usan el portal y la PWA: sin esta comprobación, un identificador
    /// adivinado alcanza para leer el pedido de otro comercio.
    /// </summary>
    public async Task<Resultado<Pedido>> ObtenerAsync(
        int idPedido,
        TomadorDePedido tomador,
        CancellationToken cancellationToken = default)
    {
        var pedido = await pedidos.ObtenerAsync(idPedido, cancellationToken);
        if (pedido is null)
        {
            return Resultado<Pedido>.Error(ErroresPedidos.NoEncontrado, "El pedido no existe.");
        }

        if (await ValidarAccesoAsync(pedido, tomador, cancellationToken) is { EsExito: false } sinAcceso)
        {
            return Resultado<Pedido>.Error(sinAcceso.Codigo!, sinAcceso.Mensaje!);
        }

        return Resultado<Pedido>.Exito((await ObtenerAsync(idPedido, cancellationToken))!);
    }

    /// <summary>
    /// Abre el borrador del cliente y la sucursal, o devuelve el que ya estaba
    /// empezado. Volver a pedir "nuevo pedido" no crea un segundo carrito.
    /// </summary>
    public async Task<Resultado<Pedido>> AbrirBorradorAsync(
        SolicitudPedido solicitud,
        TomadorDePedido tomador,
        CancellationToken cancellationToken = default)
    {
        var contexto = await ValidarContextoAsync(
            solicitud.IdCliente, solicitud.IdSucursal, tomador, cancellationToken);
        if (!contexto.EsExito)
        {
            return Resultado<Pedido>.Error(contexto.Codigo!, contexto.Mensaje!);
        }

        var cliente = contexto.Valor!;

        var existente = await pedidos.BuscarBorradorAsync(
            solicitud.IdCliente, solicitud.IdSucursal, tomador.IdUsuario, cancellationToken);
        if (existente is { } idExistente)
        {
            return Resultado<Pedido>.Exito((await ObtenerAsync(idExistente, cancellationToken))!);
        }

        if (solicitud.IdDomicilioEntrega is { } idDomicilio
            && await ValidarDomicilioAsync(cliente.IdCliente, idDomicilio, cancellationToken)
                is { EsExito: false } invalido)
        {
            return Resultado<Pedido>.Error(invalido.Codigo!, invalido.Mensaje!);
        }

        var (estado, idPedido) = await pedidos.CrearBorradorAsync(
            solicitud,
            cliente.IdLista,
            await ResolverMonedaAsync(cancellationToken),
            tomador.IdUsuario,
            tomador.EsVendedor ? tomador.IdUsuario : null,
            tomador.EsPreventista ? tomador.IdUsuario : null,
            cancellationToken);

        return estado == AltaPedido.Confirmada
            ? Resultado<Pedido>.Exito((await ObtenerAsync(idPedido!.Value, cancellationToken))!)
            : Resultado<Pedido>.Error(Codigo(estado), Mensaje(estado));
    }

    public async Task<Resultado<Pedido>> ActualizarBorradorAsync(
        int idPedido,
        int? idDomicilioEntrega,
        DateOnly? fechaPrometida,
        string? observacion,
        TomadorDePedido tomador,
        CancellationToken cancellationToken = default)
    {
        var pedido = await pedidos.ObtenerAsync(idPedido, cancellationToken);
        if (pedido is null)
        {
            return Resultado<Pedido>.Error(ErroresPedidos.NoEncontrado, "El pedido no existe.");
        }

        if (await ValidarAccesoAsync(pedido, tomador, cancellationToken) is { EsExito: false } sinAcceso)
        {
            return Resultado<Pedido>.Error(sinAcceso.Codigo!, sinAcceso.Mensaje!);
        }

        if (idDomicilioEntrega is { } idDomicilio
            && await ValidarDomicilioAsync(pedido.IdCliente, idDomicilio, cancellationToken)
                is { EsExito: false } invalido)
        {
            return Resultado<Pedido>.Error(invalido.Codigo!, invalido.Mensaje!);
        }

        var estado = await pedidos.ActualizarBorradorAsync(
            idPedido, idDomicilioEntrega, fechaPrometida, observacion, cancellationToken);

        return estado == AltaPedido.Confirmada
            ? Resultado<Pedido>.Exito((await ObtenerAsync(idPedido, cancellationToken))!)
            : Resultado<Pedido>.Error(Codigo(estado), Mensaje(estado));
    }

    /// <summary>
    /// Agrega o corrige la cantidad de una modalidad. El precio lo pone la
    /// cotización: el request solo informa qué y cuánto.
    /// </summary>
    public async Task<Resultado<Pedido>> GuardarRenglonAsync(
        int idPedido,
        SolicitudRenglon solicitud,
        TomadorDePedido tomador,
        CancellationToken cancellationToken = default)
    {
        var pedido = await pedidos.ObtenerAsync(idPedido, cancellationToken);
        if (pedido is null)
        {
            return Resultado<Pedido>.Error(ErroresPedidos.NoEncontrado, "El pedido no existe.");
        }

        if (await ValidarAccesoAsync(pedido, tomador, cancellationToken) is { EsExito: false } sinAcceso)
        {
            return Resultado<Pedido>.Error(sinAcceso.Codigo!, sinAcceso.Mensaje!);
        }

        var cotizacion = await cotizaciones.CotizarAsync(
            pedido.IdLista,
            pedido.IdSucursal,
            solicitud.IdProducto,
            solicitud.IdPresentacion,
            solicitud.Cantidad,
            cancellationToken: cancellationToken);

        if (!cotizacion.EsExito)
        {
            // El motivo viene de la cotización: precio faltante, modalidad
            // excluida del surtido, cantidad fuera del incremento. Se devuelve
            // tal cual porque explica mejor que cualquier reformulación.
            return Resultado<Pedido>.Error(ErroresPedidos.RenglonInvalido, cotizacion.Mensaje!);
        }

        var estado = await pedidos.GuardarRenglonAsync(
            idPedido,
            new RenglonPedido(
                0,
                idPedido,
                solicitud.IdProducto,
                solicitud.IdPresentacion,
                solicitud.Cantidad,
                cotizacion.Valor!.Precio.Importe,
                cotizacion.Valor.Subtotal,
                null, null, null, null, null, null,
                cotizacion.Valor.Precio.Origen,
                null),
            cancellationToken);

        return estado == AltaPedido.Confirmada
            ? Resultado<Pedido>.Exito((await ObtenerAsync(idPedido, cancellationToken))!)
            : Resultado<Pedido>.Error(Codigo(estado), Mensaje(estado));
    }

    public async Task<Resultado<Pedido>> QuitarRenglonAsync(
        int idPedido,
        int idRenglon,
        TomadorDePedido tomador,
        CancellationToken cancellationToken = default)
    {
        var pedido = await pedidos.ObtenerAsync(idPedido, cancellationToken);
        if (pedido is null)
        {
            return Resultado<Pedido>.Error(ErroresPedidos.NoEncontrado, "El pedido no existe.");
        }

        if (await ValidarAccesoAsync(pedido, tomador, cancellationToken) is { EsExito: false } sinAcceso)
        {
            return Resultado<Pedido>.Error(sinAcceso.Codigo!, sinAcceso.Mensaje!);
        }

        var estado = await pedidos.QuitarRenglonAsync(idPedido, idRenglon, cancellationToken);

        return estado == AltaPedido.Confirmada
            ? Resultado<Pedido>.Exito((await ObtenerAsync(idPedido, cancellationToken))!)
            : Resultado<Pedido>.Error(Codigo(estado), Mensaje(estado));
    }

    /// <summary>
    /// Confirma el borrador. Revalida todo, compara el total contra el que el
    /// usuario vio y, si coinciden, numera y congela la instantánea.
    ///
    /// <paramref name="totalAceptado"/> no se guarda ni se usa para cobrar: solo
    /// sirve para detectar que cambió lo que la persona estaba mirando.
    /// </summary>
    public async Task<Resultado<Pedido>> ConfirmarAsync(
        int idPedido,
        decimal totalAceptado,
        TomadorDePedido tomador,
        CancellationToken cancellationToken = default)
    {
        var pedido = await pedidos.ObtenerAsync(idPedido, cancellationToken);
        if (pedido is null)
        {
            return Resultado<Pedido>.Error(ErroresPedidos.NoEncontrado, "El pedido no existe.");
        }

        if (await ValidarAccesoAsync(pedido, tomador, cancellationToken) is { EsExito: false } sinAcceso)
        {
            return Resultado<Pedido>.Error(sinAcceso.Codigo!, sinAcceso.Mensaje!);
        }

        if (pedido.Estado != EstadosPedido.Borrador)
        {
            return Resultado<Pedido>.Error(
                ErroresPedidos.TransicionInvalida, "El pedido ya no es un borrador.");
        }

        if (pedido.Renglones.Count == 0)
        {
            return Resultado<Pedido>.Error(
                ErroresPedidos.SinRenglones, "El pedido no tiene renglones.");
        }

        if (pedido.IdDomicilioEntrega is not { } idDomicilio)
        {
            return Resultado<Pedido>.Error(
                ErroresPedidos.DomicilioInvalido, "Hay que elegir un domicilio de entrega.");
        }

        if (await ValidarDomicilioAsync(pedido.IdCliente, idDomicilio, cancellationToken)
            is { EsExito: false } domicilioInvalido)
        {
            return Resultado<Pedido>.Error(domicilioInvalido.Codigo!, domicilioInvalido.Mensaje!);
        }

        // Revalidación completa: el cliente pudo inactivarse, la sucursal pudo
        // dejar de estar habilitada y un producto pudo salir del surtido desde
        // que se abrió el borrador.
        var contexto = await ValidarContextoAsync(
            pedido.IdCliente, pedido.IdSucursal, tomador, cancellationToken);
        if (!contexto.EsExito)
        {
            return Resultado<Pedido>.Error(contexto.Codigo!, contexto.Mensaje!);
        }

        var (renglones, total) = await RecotizarAsync(pedido, cancellationToken);
        if (renglones.FirstOrDefault(renglon => renglon.Problema is not null) is { } fallido)
        {
            return Resultado<Pedido>.Error(ErroresPedidos.RenglonInvalido, fallido.Problema!);
        }

        if (total != totalAceptado)
        {
            return Resultado<Pedido>.Error(
                ErroresPedidos.TotalCambiado,
                $"El total cambió mientras editabas: ahora es {total:N2}. "
                + "Revisá el pedido y confirmá de nuevo.");
        }

        var (estado, _) = await pedidos.ConfirmarAsync(idPedido, total, renglones, cancellationToken);

        return estado == AltaPedido.Confirmada
            ? Resultado<Pedido>.Exito((await pedidos.ObtenerAsync(idPedido, cancellationToken))!)
            : Resultado<Pedido>.Error(Codigo(estado), Mensaje(estado));
    }

    /// <summary>
    /// Cancela un borrador o un ingresado. Su creador puede hacerlo —incluida
    /// una cuenta de portal— y también un usuario interno autorizado. No mueve
    /// inventario porque el pedido nunca lo tocó.
    /// </summary>
    public async Task<Resultado> CancelarAsync(
        int idPedido,
        string motivo,
        TomadorDePedido tomador,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(motivo))
        {
            return Resultado.Error(ErroresPedidos.DatosInvalidos, "La cancelación necesita un motivo.");
        }

        var pedido = await pedidos.ObtenerAsync(idPedido, cancellationToken);
        if (pedido is null)
        {
            return Resultado.Error(ErroresPedidos.NoEncontrado, "El pedido no existe.");
        }

        if (await ValidarAccesoAsync(pedido, tomador, cancellationToken) is { EsExito: false } sinAcceso)
        {
            return sinAcceso;
        }

        var estado = await pedidos.CancelarAsync(
            idPedido, tomador.IdUsuario, motivo.Trim(), cancellationToken);

        return estado == AltaPedido.Confirmada
            ? Resultado.Exito()
            : Resultado.Error(
                ErroresPedidos.TransicionInvalida,
                "El pedido ya está cancelado o pasó a un estado que no admite cancelación.");
    }

    /// <summary>
    /// Recotiza cada renglón contra la lista y la sucursal del pedido. Un renglón
    /// que dejó de poder cotizarse no se descarta: vuelve con su motivo, para que
    /// la pantalla pueda decir cuál falló y por qué.
    /// </summary>
    private async Task<(IReadOnlyList<RenglonPedido> Renglones, decimal Total)> RecotizarAsync(
        Pedido pedido,
        CancellationToken cancellationToken)
    {
        var renglones = new List<RenglonPedido>(pedido.Renglones.Count);
        var total = 0m;

        foreach (var renglon in pedido.Renglones)
        {
            var cotizacion = await cotizaciones.CotizarAsync(
                pedido.IdLista,
                pedido.IdSucursal,
                renglon.IdProducto,
                renglon.IdPresentacion,
                renglon.Cantidad,
                cancellationToken: cancellationToken);

            if (!cotizacion.EsExito)
            {
                renglones.Add(renglon with { Problema = cotizacion.Mensaje });
                continue;
            }

            renglones.Add(renglon with
            {
                PrecioUnitario = cotizacion.Valor!.Precio.Importe,
                Subtotal = cotizacion.Valor.Subtotal,
                OrigenPrecio = cotizacion.Valor.Precio.Origen,
                Problema = null
            });

            total += cotizacion.Valor.Subtotal;
        }

        return (renglones, total);
    }

    /// <summary>
    /// Reglas de alcance, en un solo lugar: cliente activo, sucursal habilitada
    /// para el cliente, sucursal dentro del alcance del usuario y —para vendedor
    /// y preventista— cliente dentro de su cartera.
    /// </summary>
    /// <summary>
    /// Comprueba que el tomador pueda operar ese cliente en esa sucursal y
    /// devuelve el cliente, que es de donde sale la lista de precios.
    ///
    /// Es público porque el catálogo cotizable necesita exactamente la misma
    /// respuesta: qué se le puede ofrecer a este comercio en esta sucursal. Si el
    /// catálogo repitiera la regla, el día que cambie una de las dos copias un
    /// vendedor vería productos de un cliente que no puede pedir.
    /// </summary>
    public async Task<Resultado<Cliente>> ValidarContextoAsync(
        int idCliente,
        int idSucursal,
        TomadorDePedido tomador,
        CancellationToken cancellationToken = default)
    {
        var cliente = await clientes.ObtenerAsync(idCliente, cancellationToken);
        if (cliente is null)
        {
            return Resultado<Cliente>.Error(ErroresPedidos.NoEncontrado, "El cliente no existe.");
        }

        if (!cliente.Activo)
        {
            return Resultado<Cliente>.Error(
                ErroresPedidos.ClienteInactivo, "El cliente está inactivo y no origina pedidos nuevos.");
        }

        var habilitadas = await asignaciones.ListarSucursalesAsync(idCliente, cancellationToken);
        if (!habilitadas.Any(sucursal => sucursal.IdSucursal == idSucursal && sucursal.Activo))
        {
            return Resultado<Cliente>.Error(
                ErroresPedidos.SucursalNoHabilitada,
                "El cliente no compra en esa sucursal.");
        }

        if (tomador.EsCuentaDeComercio)
        {
            // El controlador del portal ni siquiera acepta el cliente como
            // parámetro, pero la comprobación vive acá igual: si mañana otra ruta
            // arma el contexto, la regla no depende de que esa ruta se acuerde.
            //
            // No se le mira el alcance interno por sucursal: una cuenta de
            // comercio no es un empleado y no tiene ninguno. Las sucursales donde
            // puede pedir son las habilitadas del comercio, que ya se validaron
            // arriba.
            var vinculado = await accesos.ResolverClienteAsync(tomador.IdUsuario, cancellationToken);
            return vinculado == idCliente
                ? Resultado<Cliente>.Exito(cliente)
                : Resultado<Cliente>.Error(
                    ErroresPedidos.FueraDeAlcance,
                    "La cuenta no opera para ese comercio.");
        }

        var alcance = await administracion.ListarSucursalesDeUsuarioAsync(
            tomador.IdUsuario, cancellationToken);
        if (!alcance.Contains(idSucursal))
        {
            return Resultado<Cliente>.Error(
                ErroresPedidos.FueraDeAlcance,
                "No operás en esa sucursal.");
        }

        if (tomador.TieneCarteraPropia)
        {
            var tipo = tomador.EsVendedor ? TipoAsignacion.Vendedor : TipoAsignacion.Preventista;
            var cartera = await comercial.ListarCarteraAsync(
                tomador.IdUsuario, tipo, null, cancellationToken);

            if (!cartera.Contains(idCliente))
            {
                return Resultado<Cliente>.Error(
                    ErroresPedidos.FueraDeCartera, "El cliente no está en tu cartera.");
            }
        }

        return Resultado<Cliente>.Exito(cliente);
    }

    /// <summary>
    /// Quien creó el pedido puede seguir tocándolo; un usuario interno con la
    /// política también. Un vendedor no llega al pedido de otro vendedor.
    /// </summary>
    private async Task<Resultado> ValidarAccesoAsync(
        Pedido pedido,
        TomadorDePedido tomador,
        CancellationToken cancellationToken)
    {
        // La cuenta de comercio se comprueba antes que nada y sin atajo por
        // creador: es la única regla que impide que un comercio toque el pedido
        // de otro, y un atajo delante suyo la volvería opcional.
        if (tomador.EsCuentaDeComercio)
        {
            var vinculado = await accesos.ResolverClienteAsync(tomador.IdUsuario, cancellationToken);
            return vinculado == pedido.IdCliente
                ? Resultado.Exito()
                : Resultado.Error(
                    ErroresPedidos.FueraDeAlcance, "El pedido no es de tu comercio.");
        }

        if (pedido.IdUsuarioCreador == tomador.IdUsuario)
        {
            return Resultado.Exito();
        }

        if (!tomador.TieneCarteraPropia)
        {
            return Resultado.Exito();
        }

        var tipo = tomador.EsVendedor ? TipoAsignacion.Vendedor : TipoAsignacion.Preventista;
        var cartera = await comercial.ListarCarteraAsync(
            tomador.IdUsuario, tipo, null, cancellationToken);

        return cartera.Contains(pedido.IdCliente)
            ? Resultado.Exito()
            : Resultado.Error(ErroresPedidos.FueraDeCartera, "El pedido no es de tu cartera.");
    }

    private async Task<Resultado> ValidarDomicilioAsync(
        int idCliente,
        int idDomicilio,
        CancellationToken cancellationToken)
    {
        var domicilios = await clientes.ListarDomiciliosAsync(idCliente, cancellationToken);
        var domicilio = domicilios.FirstOrDefault(d => d.IdDomicilio == idDomicilio);

        if (domicilio is null)
        {
            return Resultado.Error(
                ErroresPedidos.DomicilioInvalido, "El domicilio no pertenece a este cliente.");
        }

        if (!domicilio.Activo || !domicilio.EsEntrega)
        {
            return Resultado.Error(
                ErroresPedidos.DomicilioInvalido,
                "El domicilio está inactivo o no es de entrega.");
        }

        return Resultado.Exito();
    }

    /// <summary>
    /// La instalación usa una sola moneda (D001), configurada en la empresa. El
    /// pedido la copia para que un cambio futuro no reinterprete importes viejos.
    /// </summary>
    private async Task<string> ResolverMonedaAsync(CancellationToken cancellationToken)
    {
        var empresa = await administracion.ObtenerEmpresaAsync(cancellationToken);
        return empresa?.Moneda ?? "ARS";
    }

    private static string Codigo(AltaPedido estado)
    {
        return estado switch
        {
            AltaPedido.NoEncontrado => ErroresPedidos.NoEncontrado,
            AltaPedido.EstadoInvalido => ErroresPedidos.TransicionInvalida,
            _ => ErroresPedidos.DatosInvalidos
        };
    }

    private static string Mensaje(AltaPedido estado)
    {
        return estado switch
        {
            AltaPedido.NoEncontrado => "El renglón no existe.",
            AltaPedido.EstadoInvalido => "El pedido dejó de ser un borrador.",
            _ => "La operación referencia datos inexistentes."
        };
    }
}
