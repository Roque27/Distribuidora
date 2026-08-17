namespace Distribuidora.Backend.Inventario;

public static class TiposMovimiento
{
    public const string Ingreso = "INGRESO";
    public const string Egreso = "EGRESO";
    public const string Ajuste = "AJUSTE";
    public const string TransferenciaSalida = "TRANSFERENCIA_SALIDA";
    public const string TransferenciaEntrada = "TRANSFERENCIA_ENTRADA";
    public const string Apertura = "APERTURA";

    /// <summary>
    /// Signo con el que el tipo afecta el saldo.
    ///
    /// El ajuste conserva el signo de la cantidad porque puede sumar o restar.
    /// La apertura es neutral: reorganiza la composición física sin cambiar la
    /// cantidad base, y una diferencia real al abrir se registra aparte como
    /// ajuste con su motivo.
    /// </summary>
    public static int Signo(string tipo)
    {
        return tipo switch
        {
            Ingreso or TransferenciaEntrada => 1,
            Egreso or TransferenciaSalida => -1,
            Apertura => 0,
            _ => 1
        };
    }
}

public static class ErroresInventario
{
    public const string NoEncontrado = "no_encontrado";
    public const string ReferenciaInvalida = "referencia_invalida";
    public const string ReferenciaInactiva = "referencia_inactiva";
    public const string CodigoDuplicado = "codigo_duplicado";
    public const string FueraDeAlcance = "fuera_de_alcance";
    public const string StockInsuficiente = "stock_insuficiente";

    /// <summary>
    /// La existencia alcanza pero está comprometida a pedidos. Es un código
    /// aparte del anterior porque la acción del operador es distinta: reponer no
    /// resuelve nada, hay que liberar o despachar el pedido que la retiene.
    /// </summary>
    public const string StockReservado = "stock_reservado";
    public const string PrecisionInvalida = "precision_invalida";
    public const string DatosInvalidos = "datos_invalidos";
    public const string TransferenciaInvalida = "transferencia_invalida";
    public const string SinDiferencia = "sin_diferencia";
    public const string ComposicionInsuficiente = "composicion_insuficiente";
}

public sealed record Empresa(
    string RazonSocial,
    string? IdentificacionFiscal,
    string? Domicilio,
    string Moneda,
    string ZonaHoraria);

public sealed record Sucursal(
    int IdSucursal,
    string Codigo,
    string Nombre,
    bool Activo);

public sealed record Deposito(
    int IdDeposito,
    int IdSucursal,
    string Codigo,
    string Nombre,
    bool EsPredeterminado,
    bool Activo);

public sealed record MotivoAjuste(
    int IdMotivo,
    string Codigo,
    string Nombre,
    bool Activo);

public sealed record Existencia(
    int IdProducto,
    string CodigoProducto,
    string NombreProducto,
    int IdDeposito,
    string CodigoDeposito,
    decimal Cantidad,
    string UnidadBase,
    string SimboloUnidadBase);

public sealed record Movimiento(
    long IdMovimiento,
    int IdProducto,
    int IdDeposito,
    int IdSucursal,
    string Tipo,
    decimal CantidadBase,
    decimal SaldoResultante,
    int? IdPresentacion,
    decimal? CantidadOriginal,
    decimal? FactorAplicado,
    int? IdMotivoAjuste,
    string? Observacion,
    string? TipoReferencia,
    string? IdReferencia,
    DateTimeOffset FechaDocumento,
    DateTimeOffset FechaConfirmacion,
    int IdUsuario);

/// <summary>
/// Movimiento ya resuelto a unidad base, listo para confirmarse. La conversión
/// desde una presentación ocurre antes, en el servicio de dominio.
/// </summary>
public sealed record SolicitudMovimiento(
    int IdProducto,
    int IdDeposito,
    string Tipo,
    decimal CantidadBase,
    int? IdPresentacion,
    decimal? CantidadOriginal,
    decimal? FactorAplicado,
    int? IdMotivoAjuste,
    string? Observacion,
    string? TipoReferencia,
    string? IdReferencia,
    DateTimeOffset FechaDocumento,
    int IdUsuario);

public sealed record ResultadoMovimiento(
    long IdMovimiento,
    decimal SaldoResultante);

/// <summary>
/// Un producto que no se pudo reservar entero, con lo que hacía falta y lo que
/// había. Lleva las dos cantidades y no solo la diferencia: quien mira la
/// pantalla necesita saber si faltaba poco o si no había nada, y la propuesta
/// reducida de US017 se construye sobre <see cref="Disponible"/>.
///
/// Vive en inventario y no en el módulo que lo informa. Lo usan la aprobación de
/// un pedido y la de una orden de producción, y dejarlo en cualquiera de los dos
/// obligaría al otro a depender de él por un solo tipo de datos.
/// </summary>
public sealed record FaltanteStock(
    int IdProducto,
    string CodigoProducto,
    string NombreProducto,
    decimal Requerido,
    decimal Disponible);
