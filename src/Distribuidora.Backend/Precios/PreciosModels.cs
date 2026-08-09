using System.Text.Json.Serialization;

namespace Distribuidora.Backend.Precios;

/// <summary>
/// Códigos de error del módulo. El controlador los traduce a estados HTTP; el
/// servicio de dominio nunca conoce ASP.NET.
/// </summary>
public static class ErroresPrecios
{
    public const string NoEncontrado = "no_encontrado";
    public const string CodigoDuplicado = "codigo_duplicado";
    public const string ReferenciaInvalida = "referencia_invalida";
    public const string VigenciaSolapada = "vigencia_solapada";
    public const string VigenciaInvalida = "vigencia_invalida";
    public const string PrecisionInvalida = "precision_invalida";
    public const string ImporteInvalido = "importe_invalido";
    public const string ModalidadInvalida = "modalidad_invalida";
    public const string CantidadInvalida = "cantidad_invalida";
    public const string SinPrecio = "sin_precio";
    public const string ProductoExcluido = "producto_excluido";
    public const string DatosInvalidos = "datos_invalidos";
}

/// <summary>
/// Rango de aplicación de un precio, semiabierto <c>[Desde, Hasta)</c>. Un
/// <see cref="Hasta"/> nulo es un precio sin fin de vigencia: el motor lo guarda
/// como <c>'infinity'</c>, no como un rango sin límite superior, para que toda
/// vigencia tenga los dos extremos definidos.
///
/// El rango es semiabierto para que un precio que arranca en el instante en que
/// termina el anterior no solape. Con rango cerrado, todo reemplazo necesitaría
/// restar un tick y el tamaño del tick es una decisión que nadie quiere tomar.
/// </summary>
public sealed record Vigencia(DateTimeOffset Desde, DateTimeOffset? Hasta)
{
    // Es una guarda de validación, no un dato del precio: fuera de la respuesta.
    // Un rango que llegó a persistirse siempre es válido, así que serializarlo
    // solo agrega un campo que siempre dice true.
    [JsonIgnore]
    public bool EsValida => Hasta is null || Hasta > Desde;

    public bool Contiene(DateTimeOffset instante)
    {
        return instante >= Desde && (Hasta is null || instante < Hasta);
    }

    public EstadoVigencia EstadoEn(DateTimeOffset instante)
    {
        if (instante < Desde)
        {
            return EstadoVigencia.Futura;
        }

        return Hasta is null || instante < Hasta ? EstadoVigencia.Vigente : EstadoVigencia.Vencida;
    }
}

// Viaja como texto y no como número: un 0 en el JSON no le dice nada a quien lee
// la respuesta, y renumerar el enum cambiaría en silencio lo que entiende el
// cliente.
[JsonConverter(typeof(JsonStringEnumConverter<EstadoVigencia>))]
public enum EstadoVigencia
{
    Vencida,
    Vigente,
    Futura
}

public sealed record ListaPrecios(
    int IdLista,
    string Codigo,
    string Nombre,
    bool EsPredeterminada,
    bool Activo);

/// <summary>
/// Importe global de una lista para una modalidad de venta.
/// <see cref="IdPresentacion"/> nulo es la venta a granel por unidad base: es lo
/// que mantiene un contenedor cerrado de 20 kg y 20 kg a granel como dos precios
/// independientes, que uno no se deduce del otro.
/// </summary>
public sealed record PrecioLista(
    long IdPrecio,
    int IdLista,
    int IdProducto,
    int? IdPresentacion,
    decimal Importe,
    Vigencia Vigencia,
    int IdUsuario,
    DateTimeOffset FechaAlta);

public sealed record PrecioSucursal(
    long IdPrecioSucursal,
    int IdLista,
    int IdSucursal,
    int IdProducto,
    int? IdPresentacion,
    decimal Importe,
    Vigencia Vigencia,
    int IdUsuario,
    DateTimeOffset FechaAlta);

/// <summary>
/// Producto o modalidad que una sucursal no comercializa (decisión D004). Una
/// <see cref="IdPresentacion"/> nula excluye el producto entero, no solo su
/// granel: es el caso que pide la historia, "una sucursal no comercializa este
/// producto", y no obliga a enumerar presentación por presentación.
/// </summary>
public sealed record ExclusionSurtido(
    int IdSucursal,
    int IdProducto,
    int? IdPresentacion,
    string? Motivo,
    int IdUsuario,
    DateTimeOffset FechaAlta);

public sealed record ActualizacionMasiva(
    int IdActualizacion,
    int IdLista,
    decimal Porcentaje,
    int PreciosAfectados,
    int IdUsuario,
    DateTimeOffset Fecha);

[JsonConverter(typeof(JsonStringEnumConverter<OrigenPrecio>))]
public enum OrigenPrecio
{
    /// <summary>Importe global de la lista, sin override de la sucursal.</summary>
    Global,

    /// <summary>Importe propio de la sucursal, que pisa al global.</summary>
    Sucursal
}

/// <summary>
/// Resultado de la resolución. Lleva el origen porque Web Core tiene que mostrar
/// la diferencia entre un importe global y uno sobrescrito, y no puede deducirla
/// consultando dos veces.
/// </summary>
public sealed record PrecioResuelto(
    int IdLista,
    int IdSucursal,
    int IdProducto,
    int? IdPresentacion,
    decimal Importe,
    OrigenPrecio Origen,
    Vigencia Vigencia);

public sealed record Cotizacion(
    PrecioResuelto Precio,
    decimal Cantidad,
    decimal Subtotal);

/// <summary>
/// Modalidad vendible sin precio vigente en la lista. Es el tablero de faltantes
/// que la historia pide antes de activar una lista.
/// </summary>
public sealed record ModalidadSinPrecio(
    int IdProducto,
    string CodigoProducto,
    string NombreProducto,
    int? IdPresentacion,
    string? SkuPresentacion,
    string? NombrePresentacion,
    bool EsGranel);

/// <summary>
/// Importe con los datos de catálogo que la grilla necesita mostrar. Sin esto la
/// pantalla tendría que resolver cada identificador por su cuenta, una consulta
/// por fila, para escribir el nombre de un producto que la misma consulta ya
/// tenía a mano.
/// </summary>
public sealed record PrecioDeLista(
    PrecioLista Precio,
    string CodigoProducto,
    string NombreProducto,
    string? SkuPresentacion,
    string? NombrePresentacion);

public sealed record PrecioDeSucursal(
    PrecioSucursal Precio,
    string CodigoProducto,
    string NombreProducto,
    string? SkuPresentacion,
    string? NombrePresentacion);

/// <summary>
/// Exclusión con el nombre de lo que saca del surtido. Sin presentación, la
/// exclusión alcanza al producto entero.
/// </summary>
public sealed record ExclusionDeSurtido(
    ExclusionSurtido Exclusion,
    string CodigoProducto,
    string NombreProducto,
    string? SkuPresentacion,
    string? NombrePresentacion);

/// <summary>
/// Precio vigente de una lista con los datos de catálogo que hacen falta para
/// mostrarlo. Es la entrada de la vista previa de la actualización masiva.
/// </summary>
public sealed record PrecioVigente(
    long IdPrecio,
    int IdProducto,
    string CodigoProducto,
    string NombreProducto,
    int? IdPresentacion,
    string? SkuPresentacion,
    decimal Importe);

public sealed record VistaPreviaPrecio(PrecioVigente Actual, decimal ImporteResultante);

public sealed record SolicitudPrecio(
    int IdLista,
    int IdProducto,
    int? IdPresentacion,
    decimal Importe,
    DateTimeOffset Desde,
    DateTimeOffset? Hasta);

public sealed record SolicitudPrecioSucursal(
    int IdLista,
    int IdSucursal,
    int IdProducto,
    int? IdPresentacion,
    decimal Importe,
    DateTimeOffset Desde,
    DateTimeOffset? Hasta);

public sealed record FiltroPrecios(
    int IdLista,
    string? Texto,
    int? IdCategoria,
    int? IdProducto,
    EstadoVigencia? Estado,
    DateTimeOffset Referencia,
    int Numero,
    int Tamano);
