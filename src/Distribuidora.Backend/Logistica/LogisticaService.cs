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

    public LogisticaService(
        IReservaRepository reservas,
        IPedidoRepository pedidos,
        IAdministracionRepository administracion)
    {
        this.reservas = reservas;
        this.pedidos = pedidos;
        this.administracion = administracion;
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
                  + $"hacen falta {faltantes[0].Requerido} y hay {faltantes[0].Disponible}."
                : $"No alcanza el stock disponible de {faltantes.Count} productos.",
            _ => "No se pudo aprobar el pedido."
        };
    }
}
