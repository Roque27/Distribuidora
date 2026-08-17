using System.Text.Json.Serialization;
using Distribuidora.Backend.Precios;

namespace Distribuidora.Backend.Pedidos;

public static class ErroresPedidos
{
    public const string NoEncontrado = "no_encontrado";
    public const string ClienteInactivo = "cliente_inactivo";
    public const string SucursalNoHabilitada = "sucursal_no_habilitada";
    public const string FueraDeCartera = "fuera_de_cartera";
    public const string FueraDeAlcance = "fuera_de_alcance";
    public const string DomicilioInvalido = "domicilio_invalido";
    public const string RenglonInvalido = "renglon_invalido";
    public const string SinRenglones = "sin_renglones";
    public const string TransicionInvalida = "transicion_invalida";

    /// <summary>
    /// El total cambió entre lo que el usuario vio y lo que el servidor
    /// recalculó. No es un error de la operación: es lo que la historia pide
    /// informar para exigir aceptación.
    /// </summary>
    public const string TotalCambiado = "total_cambiado";

    public const string DatosInvalidos = "datos_invalidos";
}

public static class EstadosPedido
{
    public const string Borrador = "BORRADOR";
    public const string Ingresado = "INGRESADO";
    public const string Cancelado = "CANCELADO";
}

[JsonConverter(typeof(JsonStringEnumConverter<CanalPedido>))]
public enum CanalPedido
{
    WebCore,
    WebB2B,
    Mobile
}

public sealed record RenglonPedido(
    int IdRenglon,
    int IdPedido,
    int IdProducto,
    int? IdPresentacion,
    decimal Cantidad,
    decimal PrecioUnitario,
    decimal Subtotal,
    string? CodigoProducto,
    string? NombreProducto,
    string? SkuPresentacion,
    string? NombrePresentacion,
    string? Unidad,
    decimal? FactorAplicado,
    OrigenPrecio? OrigenPrecio,

    /// <summary>
    /// Motivo por el que el renglón dejó de poder cotizarse: presentación
    /// inactivada, modalidad excluida del surtido, precio vencido. Nulo mientras
    /// el renglón está bien.
    ///
    /// Solo se llena al recotizar un borrador: un pedido confirmado es una
    /// instantánea y ya no se recotiza.
    /// </summary>
    string? Problema);

public sealed record Pedido(
    int IdPedido,
    string? Numero,
    int IdCliente,
    string RazonSocial,
    int IdSucursal,
    string NombreSucursal,
    int IdLista,
    CanalPedido Canal,
    string Estado,
    int IdUsuarioCreador,
    string NombreCreador,
    int? IdVendedor,
    int? IdPreventista,
    int? IdDomicilioEntrega,
    string Moneda,
    decimal Total,
    string? Observacion,
    DateTimeOffset FechaDocumento,
    DateOnly? FechaPrometida,
    DateTimeOffset? FechaConfirmacion,
    DateTimeOffset? FechaCancelacion,
    string? MotivoCancelacion,
    string? RazonSocialCliente,
    string? IdentificacionCliente,
    string? DomicilioEntrega,

    /// <summary>
    /// Depósito desde el que se prepara, elegido al aprobar en US017. Nulo
    /// mientras el pedido no pasó por la aprobación: la reserva pertenece a un
    /// depósito concreto y antes de aprobar todavía no hay ninguno.
    /// </summary>
    int? IdDepositoPreparacion,

    IReadOnlyList<RenglonPedido> Renglones)
{
    /// <summary>
    /// Un borrador con renglones que dejaron de cotizarse no se puede confirmar.
    /// </summary>
    public bool TieneProblemas => Renglones.Any(renglon => renglon.Problema is not null);
}

public sealed record SolicitudPedido(
    int IdCliente,
    int IdSucursal,
    CanalPedido Canal,
    int? IdDomicilioEntrega,
    DateOnly? FechaPrometida,
    string? Observacion);

public sealed record SolicitudRenglon(
    int IdProducto,
    int? IdPresentacion,
    decimal Cantidad);

/// <summary>
/// Confirmación. <see cref="TotalAceptado"/> es el total que el usuario vio: se
/// compara contra el recálculo y **no se guarda ni se usa para cobrar**. Si
/// difieren, la respuesta trae el total nuevo y hace falta confirmar otra vez.
/// </summary>
public sealed record SolicitudConfirmacion(decimal TotalAceptado);

public sealed record FiltroPedidos(
    string? Numero,
    int? IdCliente,
    int? IdVendedor,
    int? IdSucursal,
    CanalPedido? Canal,

    /// <summary>
    /// Estados que la búsqueda admite, o <c>null</c> para todos.
    ///
    /// Es una colección y no un estado suelto porque una etapa del ciclo
    /// logístico junta varios: la bandeja de preparación quiere el aprobado que
    /// nadie tocó y el que ya está en curso, y pedirlos por separado partiría la
    /// paginación en dos listas que no se pueden recorrer juntas.
    /// </summary>
    IReadOnlyCollection<string>? Estados,
    DateTimeOffset? Desde,
    DateTimeOffset? Hasta,
    int Pagina,
    int Tamano)
{
    /// <summary>
    /// Clientes a los que la búsqueda queda limitada, o <c>null</c> si no hay
    /// límite. **No lo elige quien llama**: lo pone el servicio a partir del rol,
    /// para que un vendedor no liste la bandeja entera pidiéndola sin filtros.
    ///
    /// Vacío no es lo mismo que nulo: una cartera sin clientes no devuelve nada,
    /// mientras que la ausencia de límite devuelve todo.
    /// </summary>
    public IReadOnlyCollection<int>? ClientesPermitidos { get; init; }
}
