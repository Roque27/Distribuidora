namespace Distribuidora.Backend.Logistica;

public static class ErroresLogistica
{
    public const string NoEncontrado = "no_encontrado";
    public const string TransicionInvalida = "transicion_invalida";
    public const string DepositoInvalido = "deposito_invalido";
    public const string SinRenglones = "sin_renglones";
    public const string FueraDeAlcance = "fuera_de_alcance";
    public const string DatosInvalidos = "datos_invalidos";

    /// <summary>
    /// La composición física del depósito no alcanza para separar el pedido, ni
    /// abriendo. Es distinto de que falte stock: la mercadería puede estar y no
    /// poder separarse en la forma pedida.
    /// </summary>
    public const string ComposicionInsuficiente = "composicion_insuficiente";

    /// <summary>
    /// No alcanza lo disponible para reservar el pedido entero. En esta entrega
    /// la aprobación se rechaza y devuelve el detalle; la propuesta reducida que
    /// la historia pide sobre ese mismo detalle llega con la segunda entrega.
    /// </summary>
    public const string StockInsuficiente = "stock_insuficiente";
}

public static class EstadosReserva
{
    public const string Activa = "ACTIVA";
    public const string Liberada = "LIBERADA";

    /// <summary>
    /// La reserva se convirtió en egreso al despachar. No se borra: el pedido
    /// despachado tiene que poder explicar de qué depósito salió cada renglón.
    /// </summary>
    public const string Consumida = "CONSUMIDA";
}

/// <summary>
/// Estados logísticos que US017 agrega a los tres de US016. Viven acá y no en
/// <c>EstadosPedido</c> porque el ciclo logístico es de esta historia: el módulo
/// de pedidos no decide cuándo algo está preparado.
/// </summary>
public static class EstadosLogisticos
{
    public const string Aprobado = "APROBADO";
    public const string AjustePendiente = "AJUSTE_PENDIENTE";
    public const string PropuestaVencida = "PROPUESTA_VENCIDA";
    public const string EnPreparacion = "EN_PREPARACION";
    public const string Preparado = "PREPARADO";
    public const string Despachado = "DESPACHADO";
    public const string CanceladoPorAjuste = "CANCELADO_POR_AJUSTE";
    public const string CanceladoSinStock = "CANCELADO_SIN_STOCK";
}

public sealed record Reserva(
    int IdReserva,
    int IdPedido,
    int IdRenglon,
    int IdProducto,
    int IdDeposito,
    decimal CantidadBase,
    string Estado,

    /// <summary>
    /// Nulo es una reserva definitiva. Con fecha es la reserva temporal de una
    /// propuesta, que vence a las 24 horas según D010.
    /// </summary>
    DateTimeOffset? VenceEn,

    DateTimeOffset FechaAlta,
    string? MotivoLiberacion);

/// <summary>
/// Un producto que no se pudo reservar entero, con lo que hacía falta y lo que
/// había. Lleva las dos cantidades y no solo la diferencia: quien mira la
/// pantalla necesita saber si faltaba poco o si no había nada, y la propuesta
/// reducida de la segunda entrega se construye sobre <see cref="Disponible"/>.
/// </summary>
public sealed record FaltanteStock(
    int IdProducto,
    string CodigoProducto,
    string NombreProducto,
    decimal Requerido,
    decimal Disponible);

/// <summary>
/// Qué se separó realmente para un renglón. Lo pedido y lo entregado van lado a
/// lado porque no siempre coinciden: un pack solicitado puede cumplirse con
/// unidades sueltas cuando no queda ninguno cerrado y la modalidad no se vende
/// cerrada.
///
/// El precio no está acá: lo conserva el renglón del pedido y no se recalcula. La
/// sustitución entrega otra forma de la misma mercadería, no otra mercadería.
/// </summary>
public sealed record PreparacionRenglon(
    int IdPreparacion,
    int IdPedido,
    int IdRenglon,
    int IdProducto,
    int IdDeposito,
    int? IdPresentacionPedida,
    decimal CantidadPedida,
    int? IdPresentacionEntregada,
    decimal CantidadEntregada,
    decimal CantidadBase,
    bool EsSustitucion);

public sealed record SolicitudAprobacion(int IdDeposito);

/// <summary>
/// Resultado de aprobar. Las reservas viajan porque la pantalla que aprueba
/// muestra enseguida qué quedó comprometido y en qué depósito.
/// </summary>
public sealed record PedidoAprobado(
    int IdPedido,
    string Estado,
    int IdDeposito,
    IReadOnlyList<Reserva> Reservas);

public sealed record PedidoDespachado(
    int IdPedido,
    string Estado,
    IReadOnlyList<long> Movimientos);

/// <summary>
/// Una versión reducida del pedido que su creador tiene que aceptar. No modifica
/// el pedido: lo hace recién la aceptación.
/// </summary>
public sealed record Propuesta(
    int IdPropuesta,
    int IdPedido,
    int Version,
    string Estado,
    DateTimeOffset VenceEn,
    string? Motivo,
    IReadOnlyList<RenglonDePropuesta> Renglones)
{
    /// <summary>
    /// La propuesta caducó. Se pregunta acá además de comprobarlo en la
    /// sentencia: el barrido horario de D010 puede no haber pasado todavía, y la
    /// pantalla no debería ofrecer aceptar algo que el servidor va a rechazar.
    /// </summary>
    public bool EstaVencida => VenceEn <= DateTimeOffset.UtcNow;
}

public sealed record RenglonDePropuesta(
    int IdRenglon,
    decimal CantidadSolicitada,
    decimal CantidadPropuesta,
    decimal PrecioUnitario,
    string? Motivo);
