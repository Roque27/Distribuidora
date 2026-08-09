using System.Text.Json.Serialization;
using Distribuidora.Backend.Precios;

namespace Distribuidora.Backend.Clientes;

/// <summary>
/// Códigos de error del módulo. El controlador los traduce a estados HTTP; el
/// servicio nunca conoce ASP.NET.
/// </summary>
public static class ErroresClientes
{
    public const string NoEncontrado = "no_encontrado";
    public const string CodigoDuplicado = "codigo_duplicado";
    public const string IdentificacionDuplicada = "identificacion_duplicada";
    public const string ReferenciaInvalida = "referencia_invalida";
    public const string RolInvalido = "rol_invalido";
    public const string VigenciaInvalida = "vigencia_invalida";
    public const string VigenciaSolapada = "vigencia_solapada";
    public const string SucursalNoHabilitada = "sucursal_no_habilitada";
    public const string DatosInvalidos = "datos_invalidos";
}

/// <summary>
/// Vendedor y preventista viven en tablas distintas porque son relaciones
/// distintas y es previsible que una gane atributos que la otra no necesita.
/// Este enum no las unifica: solo elige a cuál de las dos apunta una operación.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<TipoAsignacion>))]
public enum TipoAsignacion
{
    Vendedor,
    Preventista
}

public sealed record Cliente(
    int IdCliente,
    string Codigo,
    string RazonSocial,
    string? NombreComercial,
    string? TipoIdentificacion,
    string? NumeroIdentificacion,

    /// <summary>
    /// Lo calcula el motor a partir de <see cref="NumeroIdentificacion"/>: es
    /// una columna generada, no un valor que escriba la aplicación. Así no puede
    /// quedar desalineado de su origen, que es la única forma en que una
    /// detección de duplicados falla en silencio.
    /// </summary>
    string? NumeroNormalizado,
    int IdLista,
    bool Activo,
    DateTimeOffset FechaAlta);

public sealed record ContactoCliente(
    int IdContacto,
    int IdCliente,
    string Nombre,
    string? Funcion,
    string? Telefono,
    string? Email,
    bool EsPredeterminado,
    bool Activo);

public sealed record DomicilioCliente(
    int IdDomicilio,
    int IdCliente,
    string Calle,
    string? Numero,
    string? Piso,
    string? Departamento,
    string Localidad,
    string? Provincia,
    string? CodigoPostal,
    string? Referencia,
    bool EsComercial,
    bool EsFacturacion,
    bool EsEntrega,
    bool EsEntregaPredeterminado,
    bool Activo);

public sealed record SucursalHabilitada(
    int IdCliente,
    int IdSucursal,
    string CodigoSucursal,
    string NombreSucursal,
    bool EsPrincipal,
    bool Activo,
    DateTimeOffset FechaAlta);

public sealed record AsignacionComercial(
    long IdAsignacion,
    int IdCliente,
    int IdUsuario,
    string NombreUsuario,
    bool UsuarioActivo,
    Vigencia Vigencia,
    int IdUsuarioAsigna,
    DateTimeOffset FechaAlta);

/// <summary>
/// Fila de la grilla: el cliente más lo que hace falta para entender su estado
/// sin abrirlo. Resolver esos datos desde la pantalla sería una consulta por
/// fila para escribir algo que la misma consulta ya tenía a mano.
/// </summary>
public sealed record ClienteDeGrilla(
    Cliente Cliente,
    string CodigoLista,
    string NombreLista,
    bool ListaActiva,
    string? SucursalPrincipal,
    int SucursalesHabilitadas,
    string? Vendedor,

    /// <summary>
    /// El vendedor asignado dejó de estar activo. La historia pide señalarlo: el
    /// cliente conserva la referencia histórica y queda pendiente de
    /// reasignación.
    /// </summary>
    bool VendedorInactivo);

public sealed record SolicitudCliente(
    string Codigo,
    string RazonSocial,
    string? NombreComercial,
    string? TipoIdentificacion,
    string? NumeroIdentificacion,
    int IdLista,
    int IdSucursalPrincipal);

public sealed record SolicitudContacto(
    string Nombre,
    string? Funcion,
    string? Telefono,
    string? Email,
    bool EsPredeterminado);

public sealed record SolicitudDomicilio(
    string Calle,
    string? Numero,
    string? Piso,
    string? Departamento,
    string Localidad,
    string? Provincia,
    string? CodigoPostal,
    string? Referencia,
    bool EsComercial,
    bool EsFacturacion,
    bool EsEntrega,
    bool EsEntregaPredeterminado);

public sealed record SolicitudAsignacion(
    int IdUsuario,
    DateTimeOffset Desde,
    DateTimeOffset? Hasta);

public sealed record FiltroClientes(
    string? Texto,
    int? IdVendedor,
    int? IdSucursal,
    bool? Activo,
    int Numero,
    int Tamano);
