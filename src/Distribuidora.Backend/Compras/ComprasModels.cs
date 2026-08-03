namespace Distribuidora.Backend.Compras;

public static class EstadosOrden
{
    public const string Borrador = "BORRADOR";
    public const string Emitida = "EMITIDA";
    public const string RecibidaParcial = "RECIBIDA_PARCIAL";
    public const string Recibida = "RECIBIDA";
    public const string Cancelada = "CANCELADA";

    /// <summary>
    /// Transiciones admitidas. El diagrama de la historia es la fuente: una
    /// orden nunca vuelve a borrador ni resucita de cancelada.
    /// </summary>
    public static bool PuedeTransicionar(string desde, string hasta)
    {
        return (desde, hasta) switch
        {
            (Borrador, Emitida) => true,
            (Borrador, Cancelada) => true,
            (Emitida, RecibidaParcial) => true,
            (Emitida, Recibida) => true,
            (Emitida, Cancelada) => true,
            (RecibidaParcial, Recibida) => true,
            (RecibidaParcial, Cancelada) => true,
            _ => false
        };
    }

    public static bool AdmiteRecepcion(string estado)
    {
        return estado is Emitida or RecibidaParcial;
    }
}

public static class ErroresCompras
{
    public const string NoEncontrado = "no_encontrado";
    public const string CodigoDuplicado = "codigo_duplicado";
    public const string IdentificacionDuplicada = "identificacion_duplicada";
    public const string ReferenciaInvalida = "referencia_invalida";
    public const string ReferenciaInactiva = "referencia_inactiva";
    public const string TransicionInvalida = "transicion_invalida";
    public const string DatosInvalidos = "datos_invalidos";
    public const string FueraDeAlcance = "fuera_de_alcance";
    public const string SobreEntrega = "sobre_entrega";
    public const string SinRenglones = "sin_renglones";
    public const string RecepcionInvalida = "recepcion_invalida";
}

public sealed record Proveedor(
    int IdProveedor,
    string Codigo,
    string RazonSocial,
    string? IdentificacionFiscal,
    string? ContactoNombre,
    string? ContactoTelefono,
    string? ContactoEmail,
    bool Activo);

public sealed record ProveedorProducto(
    int IdProveedor,
    int IdProducto,
    int? IdPresentacion,
    string CodigoProveedor);

public sealed record RenglonOrden(
    int IdRenglon,
    int IdOrden,
    int IdProducto,
    int IdPresentacion,
    decimal Cantidad,
    decimal CantidadRecibida,
    decimal CostoUnitario,
    decimal Subtotal,
    string? CodigoProducto,
    string? NombreProducto,
    string? SkuPresentacion,
    string? NombrePresentacion,
    decimal? FactorAplicado)
{
    public decimal Pendiente => Cantidad - CantidadRecibida;
}

public sealed record OrdenCompra(
    int IdOrden,
    string Numero,
    int IdProveedor,
    string RazonSocialProveedor,
    int IdSucursal,
    string Estado,
    decimal Total,
    string? Observacion,
    DateTimeOffset FechaDocumento,
    DateTimeOffset? FechaEmision,
    int IdUsuario,
    IReadOnlyList<RenglonOrden> Renglones);

public sealed record RenglonRecepcion(
    int IdRenglonRecepcion,
    int? IdOrdenRenglon,
    int IdProducto,
    int IdPresentacion,
    decimal CantidadRecibida,
    decimal CantidadRechazada,
    decimal? CostoUnitarioReal,
    string? MotivoDiferencia,
    long? IdMovimiento);

public sealed record Recepcion(
    int IdRecepcion,
    string Numero,
    int? IdOrden,
    int IdProveedor,
    int IdSucursal,
    int IdDeposito,
    string? NumeroRemito,
    DateOnly? FechaRemito,
    bool EsDirecta,
    string? Motivo,
    string? Observacion,
    int? IdRecepcionOrigen,
    DateTimeOffset FechaConfirmacion,
    int IdUsuario,
    IReadOnlyList<RenglonRecepcion> Renglones);

public sealed record SolicitudRenglonOrden(
    int IdProducto,
    int IdPresentacion,
    decimal Cantidad,
    decimal CostoUnitario);

public sealed record SolicitudRenglonRecepcion(
    int? IdOrdenRenglon,
    int IdProducto,
    int IdPresentacion,
    decimal CantidadRecibida,
    decimal CantidadRechazada,
    decimal? CostoUnitarioReal,
    string? MotivoDiferencia);

public sealed record SolicitudRecepcion(
    int? IdOrden,
    int? IdProveedor,
    int IdDeposito,
    string? NumeroRemito,
    DateOnly? FechaRemito,
    bool EsDirecta,
    string? Motivo,
    string? Observacion,
    IReadOnlyList<SolicitudRenglonRecepcion> Renglones)
{
    /// <summary>
    /// Recepción directa que complementa a otra contra orden. Es como se separa
    /// una sobreentrega: lo pendiente entra contra la orden y el excedente queda
    /// aparte, con las dos partes referenciándose.
    /// </summary>
    public int? IdRecepcionOrigen { get; init; }
}

public sealed record FiltroOrdenes(
    int? IdProveedor,
    int? IdSucursal,
    string? Estado,
    int? IdProducto,
    DateTimeOffset? Desde,
    DateTimeOffset? Hasta,
    int Numero,
    int Tamano);
