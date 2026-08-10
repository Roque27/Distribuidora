using System.Globalization;
using Distribuidora.Backend.Catalogo;
using Distribuidora.Backend.Inventario;
using Distribuidora.Backend.Pedidos;

namespace Distribuidora.Backend.Logistica;

/// <summary>
/// El ciclo logístico del pedido: aprobar reservando, preparar y despachar.
///
/// **La disponibilidad no se comprueba acá.** Vive en el repositorio, dentro de
/// la transacción que bloquea las existencias, porque comprobarla en el servicio
/// y escribir después dejaría una ventana entre las dos cosas: es exactamente la
/// ventana por la que dos pedidos venden la misma mercadería.
/// </summary>
public sealed class LogisticaService
{
    private readonly IReservaRepository reservas;
    private readonly IPedidoRepository pedidos;
    private readonly IAdministracionRepository administracion;
    private readonly InventarioService inventario;
    private readonly IPropuestaRepository propuestas;

    public LogisticaService(
        IReservaRepository reservas,
        IPedidoRepository pedidos,
        IAdministracionRepository administracion,
        InventarioService inventario,
        IPropuestaRepository propuestas)
    {
        this.reservas = reservas;
        this.pedidos = pedidos;
        this.administracion = administracion;
        this.inventario = inventario;
        this.propuestas = propuestas;
    }

    /// <summary>
    /// Aprueba un pedido ingresado reservando todos sus renglones en un depósito.
    ///
    /// Cuando no alcanza el stock, el error trae el detalle por producto en lugar
    /// de un mensaje suelto: la propuesta reducida de la segunda entrega se
    /// construye sobre ese mismo detalle, y quien aprueba necesita ver si faltaba
    /// poco o si no había nada.
    /// </summary>
    public async Task<(Resultado<PedidoAprobado> Resultado, IReadOnlyList<FaltanteStock> Faltantes)>
        AprobarAsync(
            int idPedido,
            SolicitudAprobacion solicitud,
            int idUsuario,
            CancellationToken cancellationToken = default)
    {
        var sinFaltantes = Array.Empty<FaltanteStock>();

        var pedido = await pedidos.ObtenerAsync(idPedido, cancellationToken);
        if (pedido is null)
        {
            return (Resultado<PedidoAprobado>.Error(
                ErroresLogistica.NoEncontrado, "El pedido no existe."), sinFaltantes);
        }

        if (pedido.Estado != EstadosPedido.Ingresado)
        {
            return (Resultado<PedidoAprobado>.Error(
                ErroresLogistica.TransicionInvalida,
                $"Solo se aprueba un pedido ingresado, y este está {pedido.Estado.ToLowerInvariant()}."),
                sinFaltantes);
        }

        var alcance = await administracion.ListarSucursalesDeUsuarioAsync(idUsuario, cancellationToken);
        if (!alcance.Contains(pedido.IdSucursal))
        {
            return (Resultado<PedidoAprobado>.Error(
                ErroresLogistica.FueraDeAlcance, "No operás en la sucursal del pedido."), sinFaltantes);
        }

        var (estado, faltantes) = await reservas.AprobarAsync(
            idPedido, solicitud.IdDeposito, idUsuario, cancellationToken);

        if (estado != AltaLogistica.Confirmada)
        {
            return (
                Resultado<PedidoAprobado>.Error(Codigo(estado), Mensaje(estado, faltantes)),
                faltantes);
        }

        return (
            Resultado<PedidoAprobado>.Exito(new PedidoAprobado(
                idPedido,
                EstadosLogisticos.Aprobado,
                solicitud.IdDeposito,
                await reservas.ListarAsync(idPedido, cancellationToken))),
            sinFaltantes);
    }

    /// <summary>
    /// Arranca la preparación de un pedido aprobado. En esta entrega es una
    /// transición de estado: lo que se separa físicamente -- empaque cerrado
    /// exacto, apertura mínima, sustitución por equivalencia -- se registra en la
    /// tercera entrega.
    /// </summary>
    public Task<Resultado<int>> IniciarPreparacionAsync(
        int idPedido,
        int idUsuario,
        CancellationToken cancellationToken = default)
    {
        return TransicionarAsync(
            idPedido,
            EstadosLogisticos.EnPreparacion,
            new[] { EstadosLogisticos.Aprobado },
            idUsuario,
            cancellationToken);
    }

    /// <summary>
    /// Confirma la preparación separando de verdad: abre los empaques mínimos
    /// necesarios para que el depósito quede con la mercadería en la forma que el
    /// despacho necesita.
    ///
    /// Hasta que esto existió, un pedido de unidades sueltas sobre un depósito con
    /// solo cajas cerradas llegaba a `PREPARADO` y recién fallaba al despachar.
    /// </summary>
    public async Task<Resultado<int>> ConfirmarPreparacionAsync(
        int idPedido,
        int idUsuario,
        CancellationToken cancellationToken = default)
    {
        var pedido = await pedidos.ObtenerAsync(idPedido, cancellationToken);
        if (pedido is null)
        {
            return Resultado<int>.Error(ErroresLogistica.NoEncontrado, "El pedido no existe.");
        }

        if (await FueraDeAlcanceAsync(pedido.IdSucursal, idUsuario, cancellationToken))
        {
            return Resultado<int>.Error(
                ErroresLogistica.FueraDeAlcance, "No operás en la sucursal del pedido.");
        }

        var (estado, _) = await reservas.PrepararAsync(idPedido, idUsuario, cancellationToken);

        return estado switch
        {
            AltaLogistica.Confirmada => Resultado<int>.Exito(idPedido),
            AltaLogistica.ComposicionInsuficiente => Resultado<int>.Error(
                ErroresLogistica.ComposicionInsuficiente,
                "No hay empaques suficientes para separar el pedido, ni siquiera abriendo."),
            _ => Resultado<int>.Error(
                ErroresLogistica.TransicionInvalida,
                $"El pedido está {pedido.Estado.ToLowerInvariant()} y no se puede confirmar su "
                + "preparación.")
        };
    }

    /// <summary>
    /// Cancela un pedido del ciclo logístico liberando sus reservas. La
    /// cancelación de un borrador o de un pedido recién ingresado sigue siendo de
    /// US016: la diferencia es que acá hay mercadería comprometida que devolver a
    /// lo disponible.
    /// </summary>
    public async Task<Resultado> CancelarAsync(
        int idPedido,
        string motivo,
        int idUsuario,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(motivo))
        {
            return Resultado.Error(
                ErroresLogistica.DatosInvalidos, "Cancelar exige un motivo.");
        }

        var pedido = await pedidos.ObtenerAsync(idPedido, cancellationToken);
        if (pedido is null)
        {
            return Resultado.Error(ErroresLogistica.NoEncontrado, "El pedido no existe.");
        }

        if (await FueraDeAlcanceAsync(pedido.IdSucursal, idUsuario, cancellationToken))
        {
            return Resultado.Error(
                ErroresLogistica.FueraDeAlcance, "No operás en la sucursal del pedido.");
        }

        var estado = await reservas.CancelarAsync(
            idPedido, idUsuario, motivo.Trim(), cancellationToken);

        return estado == AltaLogistica.Confirmada
            ? Resultado.Exito()
            : Resultado.Error(
                ErroresLogistica.TransicionInvalida,
                "Solo se cancela por acá un pedido aprobado, en preparación o preparado. "
                + "Un despachado ya generó su egreso y revertirlo es una devolución.");
    }

    /// <summary>
    /// Despacha el pedido preparado: consume las reservas y genera los egresos en
    /// una sola transacción.
    ///
    /// Cada renglón se resuelve con <see cref="InventarioService.ResolverAsync"/>,
    /// el mismo camino que un egreso común. Así el despacho hereda la conversión a
    /// unidad base, las reglas de precisión y el efecto sobre la composición
    /// física en lugar de tener su propia copia.
    /// </summary>
    public async Task<Resultado<PedidoDespachado>> DespacharAsync(
        int idPedido,
        int idUsuario,
        CancellationToken cancellationToken = default)
    {
        var pedido = await pedidos.ObtenerAsync(idPedido, cancellationToken);
        if (pedido is null)
        {
            return Resultado<PedidoDespachado>.Error(
                ErroresLogistica.NoEncontrado, "El pedido no existe.");
        }

        if (pedido.Estado != EstadosLogisticos.Preparado)
        {
            return Resultado<PedidoDespachado>.Error(
                ErroresLogistica.TransicionInvalida,
                $"Solo se despacha un pedido preparado, y este está {pedido.Estado.ToLowerInvariant()}.");
        }

        if (await FueraDeAlcanceAsync(pedido.IdSucursal, idUsuario, cancellationToken))
        {
            return Resultado<PedidoDespachado>.Error(
                ErroresLogistica.FueraDeAlcance, "No operás en la sucursal del pedido.");
        }

        if (pedido.IdDepositoPreparacion is not { } idDeposito)
        {
            return Resultado<PedidoDespachado>.Error(
                ErroresLogistica.DatosInvalidos,
                "El pedido no tiene depósito de preparación.");
        }

        // Se egresa contra lo que la preparación separó, no contra lo que el
        // pedido pidió. Cuando hubo sustitución por equivalencia no son lo mismo:
        // un pack cumplido con unidades sueltas tiene que descontar unidades
        // sueltas, o la composición del depósito quedaría diciendo que salió un
        // pack que sigue ahí.
        var separado = await reservas.ListarPreparacionAsync(idPedido, cancellationToken);
        if (separado.Count == 0)
        {
            return Resultado<PedidoDespachado>.Error(
                ErroresLogistica.TransicionInvalida,
                "El pedido no tiene una preparación registrada.");
        }

        var egresos = new List<(SolicitudMovimiento, EfectoComposicion)>();
        foreach (var renglon in separado)
        {
            var contexto = await inventario.ResolverAsync(
                new SolicitudOperacion(
                    renglon.IdProducto,
                    idDeposito,
                    renglon.CantidadEntregada,
                    renglon.IdPresentacionEntregada,
                    null,
                    $"Despacho del pedido {pedido.Numero}",
                    null),
                idUsuario,
                cancellationToken);

            if (!contexto.EsExito)
            {
                return Resultado<PedidoDespachado>.Error(contexto.Codigo!, contexto.Mensaje!);
            }

            var datos = contexto.Valor!;
            egresos.Add((
                new SolicitudMovimiento(
                    renglon.IdProducto,
                    idDeposito,
                    TiposMovimiento.Egreso,
                    datos.CantidadBase,
                    datos.IdPresentacion,
                    datos.CantidadOriginal,
                    datos.Factor,
                    null,
                    $"Despacho del pedido {pedido.Numero}",
                    // El movimiento queda enlazado al renglón y no solo al
                    // pedido: sin eso, un pedido con dos modalidades del mismo
                    // producto no puede explicar cuál egreso corresponde a cuál.
                    "PEDIDO_RENGLON",
                    renglon.IdRenglon.ToString(),
                    DateTimeOffset.UtcNow,
                    idUsuario),
                datos.Efecto));
        }

        var (estado, movimientos) = await reservas.DespacharAsync(
            idPedido, idUsuario, egresos, cancellationToken);

        return estado == AltaLogistica.Confirmada
            ? Resultado<PedidoDespachado>.Exito(
                new PedidoDespachado(idPedido, EstadosLogisticos.Despachado, movimientos))
            : Resultado<PedidoDespachado>.Error(
                Codigo(estado),
                estado == AltaLogistica.ComposicionInsuficiente
                    ? "La composición física del depósito no tiene esa mercadería en un estado "
                      + "consumible. Hay que abrir empaques antes de despachar."
                    : Mensaje(estado, Array.Empty<FaltanteStock>()));
    }

    /// <summary>
    /// Vigencia de una propuesta. La fija D010 en veinticuatro horas, y el
    /// barrido horario existe para que el desvío real no pase de una hora.
    /// </summary>
    public static readonly TimeSpan VigenciaPropuesta = TimeSpan.FromHours(24);

    /// <summary>
    /// Emite una propuesta reducida cuando no alcanza el stock. Ofrece la
    /// cantidad más grande que sea válida por renglón, y reserva lo ofrecido de
    /// forma temporal: sin esa reserva, el stock que se le mostró al cliente
    /// podría vendérsele a otro mientras decide.
    /// </summary>
    public async Task<Resultado<Propuesta>> ProponerAsync(
        int idPedido,
        SolicitudAprobacion solicitud,
        int idUsuario,
        IReadOnlyDictionary<int, decimal>? reducciones = null,
        CancellationToken cancellationToken = default)
    {
        var pedido = await pedidos.ObtenerAsync(idPedido, cancellationToken);
        if (pedido is null)
        {
            return Resultado<Propuesta>.Error(ErroresLogistica.NoEncontrado, "El pedido no existe.");
        }

        if (await FueraDeAlcanceAsync(pedido.IdSucursal, idUsuario, cancellationToken))
        {
            return Resultado<Propuesta>.Error(
                ErroresLogistica.FueraDeAlcance, "No operás en la sucursal del pedido.");
        }

        var (estado, propuesta) = await propuestas.EmitirAsync(
            idPedido,
            solicitud.IdDeposito,
            idUsuario,
            VigenciaPropuesta,
            reducciones ?? new Dictionary<int, decimal>(),
            cancellationToken);

        return estado switch
        {
            AltaLogistica.Confirmada => Resultado<Propuesta>.Exito(propuesta!),
            AltaLogistica.SinStock => Resultado<Propuesta>.Error(
                ErroresLogistica.StockInsuficiente,
                "Ningún renglón se puede cumplir, ni siquiera reducido."),
            AltaLogistica.SinRenglones => Resultado<Propuesta>.Error(
                ErroresLogistica.SinRenglones, "El pedido no tiene renglones."),
            _ => Resultado<Propuesta>.Error(
                ErroresLogistica.TransicionInvalida,
                "Solo se propone sobre un pedido ingresado o con una propuesta vencida.")
        };
    }

    public Task<Propuesta?> ObtenerPropuestaAsync(
        int idPedido,
        CancellationToken cancellationToken = default)
    {
        return propuestas.ObtenerVigenteAsync(idPedido, cancellationToken);
    }

    /// <summary>
    /// Acepta la propuesta. La responde el creador del pedido, que en un pedido
    /// del portal es la cuenta del comercio.
    /// </summary>
    public async Task<Resultado> AceptarPropuestaAsync(
        int idPedido,
        int idUsuario,
        CancellationToken cancellationToken = default)
    {
        var puede = await PuedeResponderAsync(idPedido, idUsuario, cancellationToken);
        if (!puede.EsExito)
        {
            return puede;
        }

        var propuesta = await propuestas.ObtenerVigenteAsync(idPedido, cancellationToken);
        if (propuesta is null)
        {
            return Resultado.Error(
                ErroresLogistica.NoEncontrado, "El pedido no tiene una propuesta vigente.");
        }

        var estado = await propuestas.AceptarAsync(
            propuesta.IdPropuesta, idUsuario, cancellationToken);

        return estado == AltaLogistica.Confirmada
            ? Resultado.Exito()
            : Resultado.Error(
                ErroresLogistica.TransicionInvalida,
                propuesta.EstaVencida
                    ? "La propuesta venció y ya no se puede aceptar. Pedí una nueva."
                    : "La propuesta dejó de estar vigente.");
    }

    public async Task<Resultado> RechazarPropuestaAsync(
        int idPedido,
        string motivo,
        int idUsuario,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(motivo))
        {
            return Resultado.Error(ErroresLogistica.DatosInvalidos, "Rechazar exige un motivo.");
        }

        var puede = await PuedeResponderAsync(idPedido, idUsuario, cancellationToken);
        if (!puede.EsExito)
        {
            return puede;
        }

        var propuesta = await propuestas.ObtenerVigenteAsync(idPedido, cancellationToken);
        if (propuesta is null)
        {
            return Resultado.Error(
                ErroresLogistica.NoEncontrado, "El pedido no tiene una propuesta vigente.");
        }

        var estado = await propuestas.RechazarAsync(
            propuesta.IdPropuesta, idUsuario, motivo.Trim(), cancellationToken);

        return estado == AltaLogistica.Confirmada
            ? Resultado.Exito()
            : Resultado.Error(
                ErroresLogistica.TransicionInvalida, "La propuesta dejó de estar vigente.");
    }

    private async Task<Resultado<int>> TransicionarAsync(
        int idPedido,
        string destino,
        IReadOnlyCollection<string> origenes,
        int idUsuario,
        CancellationToken cancellationToken)
    {
        var pedido = await pedidos.ObtenerAsync(idPedido, cancellationToken);
        if (pedido is null)
        {
            return Resultado<int>.Error(ErroresLogistica.NoEncontrado, "El pedido no existe.");
        }

        if (await FueraDeAlcanceAsync(pedido.IdSucursal, idUsuario, cancellationToken))
        {
            return Resultado<int>.Error(
                ErroresLogistica.FueraDeAlcance, "No operás en la sucursal del pedido.");
        }

        var estado = await reservas.TransicionarAsync(
            idPedido, destino, origenes, idUsuario, cancellationToken);

        return estado == AltaLogistica.Confirmada
            ? Resultado<int>.Exito(idPedido)
            : Resultado<int>.Error(
                ErroresLogistica.TransicionInvalida,
                $"El pedido está {pedido.Estado.ToLowerInvariant()} y no puede pasar a "
                + $"{destino.ToLowerInvariant()}.");
    }

    /// <summary>
    /// Quién puede responder una propuesta: su creador, o alguien de
    /// administración que opere en la sucursal del pedido.
    ///
    /// La historia pide la aceptación **del creador**. Administración entra
    /// también porque un comercio puede contestar por teléfono y alguien tiene que
    /// registrar esa respuesta; lo que no puede pasar es que un tercero sin
    /// relación con el pedido la acepte.
    /// </summary>
    private async Task<Resultado> PuedeResponderAsync(
        int idPedido,
        int idUsuario,
        CancellationToken cancellationToken)
    {
        var pedido = await pedidos.ObtenerAsync(idPedido, cancellationToken);
        if (pedido is null)
        {
            return Resultado.Error(ErroresLogistica.NoEncontrado, "El pedido no existe.");
        }

        if (pedido.IdUsuarioCreador == idUsuario)
        {
            return Resultado.Exito();
        }

        return await FueraDeAlcanceAsync(pedido.IdSucursal, idUsuario, cancellationToken)
            ? Resultado.Error(
                ErroresLogistica.FueraDeAlcance,
                "La propuesta la responde quien creó el pedido.")
            : Resultado.Exito();
    }

    private async Task<bool> FueraDeAlcanceAsync(
        int idSucursal,
        int idUsuario,
        CancellationToken cancellationToken)
    {
        var alcance = await administracion.ListarSucursalesDeUsuarioAsync(idUsuario, cancellationToken);
        return !alcance.Contains(idSucursal);
    }

    /// <summary>
    /// Una cantidad como la leería una persona.
    ///
    /// La suma de `cantidad * factor` en PostgreSQL arrastra la escala de los dos
    /// operandos, así que cincuenta kilos llegan acá como <c>50,000000000</c>. Las
    /// cantidades se guardan con tres decimales; mostrar más es ruido en un
    /// mensaje que alguien tiene que leer para decidir si repone.
    /// </summary>
    private static string Cantidad(decimal valor)
    {
        return valor.ToString("0.###", CultureInfo.CurrentCulture);
    }

    private static string Codigo(AltaLogistica estado)
    {
        return estado switch
        {
            AltaLogistica.NoEncontrado => ErroresLogistica.NoEncontrado,
            AltaLogistica.EstadoInvalido => ErroresLogistica.TransicionInvalida,
            AltaLogistica.DepositoInvalido => ErroresLogistica.DepositoInvalido,
            AltaLogistica.SinRenglones => ErroresLogistica.SinRenglones,
            AltaLogistica.StockInsuficiente => ErroresLogistica.StockInsuficiente,
            _ => ErroresLogistica.DatosInvalidos
        };
    }

    private static string Mensaje(AltaLogistica estado, IReadOnlyList<FaltanteStock> faltantes)
    {
        return estado switch
        {
            AltaLogistica.NoEncontrado => "El pedido no existe.",
            AltaLogistica.EstadoInvalido =>
                "El pedido dejó de estar ingresado mientras se lo aprobaba.",
            AltaLogistica.DepositoInvalido =>
                "El depósito no existe, está inactivo o no es de la sucursal del pedido.",
            AltaLogistica.SinRenglones => "El pedido no tiene renglones que reservar.",
            AltaLogistica.StockInsuficiente => faltantes.Count == 1
                ? $"No alcanza el stock disponible de {faltantes[0].NombreProducto}: "
                  + $"hacen falta {Cantidad(faltantes[0].Requerido)} y hay "
                  + $"{Cantidad(faltantes[0].Disponible)}."
                : $"No alcanza el stock disponible de {faltantes.Count} productos.",
            _ => "No se pudo aprobar el pedido."
        };
    }
}
