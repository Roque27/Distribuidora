using System.Text.Json.Serialization;

namespace Distribuidora.Backend.Clientes;

/// <summary>
/// Una solicitud termina aprobada o rechazada. Suspender y revocar le pasan al
/// vínculo, que es lo que existe después de aprobar: con un solo conjunto de
/// estados, "revocada" significaría cosas distintas según si hubo aprobación.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<EstadoSolicitud>))]
public enum EstadoSolicitud
{
    Pendiente,
    Aprobada,
    Rechazada
}

[JsonConverter(typeof(JsonStringEnumConverter<EstadoVinculo>))]
public enum EstadoVinculo
{
    Aprobada,
    Suspendida,
    Revocada
}

public sealed record SolicitudAcceso(
    int IdSolicitud,
    int IdUsuario,
    string NombreUsuario,
    string Email,
    string ComercioDeclarado,
    string? IdentificacionDeclarada,
    string? ContactoDeclarado,
    EstadoSolicitud Estado,
    int? IdUsuarioReviso,
    string? NombreRevisor,
    DateTimeOffset FechaSolicitud,
    DateTimeOffset? FechaEstado,
    string? Motivo);

public sealed record VinculoCliente(
    int IdClienteUsuario,
    int IdCliente,
    string RazonSocial,
    int IdUsuario,
    string NombreUsuario,
    string Email,
    EstadoVinculo Estado,
    int IdUsuarioReviso,
    DateTimeOffset FechaEstado,
    string? Motivo);

/// <summary>
/// Lo que declara quien se autorregistra. Es texto: el comercio puede no existir
/// en el padrón, o existir con otro nombre, y quien revisa es el que busca y
/// vincula.
/// </summary>
public sealed record SolicitudAutorregistro(
    string NombreUsuario,
    string Email,
    string Password,
    string ComercioDeclarado,
    string? IdentificacionDeclarada,
    string? ContactoDeclarado);

/// <summary>
/// Contexto de una cuenta de portal: quién es y para qué comercio opera. El
/// cliente sale de la sesión y nunca de un parámetro, así que no hay nada que
/// falsear.
/// </summary>
public sealed record ContextoPortal(
    int IdUsuario,
    string NombreUsuario,
    int IdCliente,
    string CodigoCliente,
    string RazonSocial,
    bool ClienteActivo,
    IReadOnlyList<SucursalHabilitada> Sucursales);

/// <summary>
/// Un cliente de la cartera de un vendedor o preventista, con las sucursales
/// donde ese usuario puede operar para él. Una lista vacía de sucursales es una
/// intersección vacía: el cliente está en la cartera pero no se puede atender.
/// </summary>
public sealed record ClienteDeCartera(
    int IdCliente,
    string Codigo,
    string RazonSocial,
    string? NombreComercial,
    IReadOnlyList<SucursalHabilitada> Sucursales);
