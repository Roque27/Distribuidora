namespace Distribuidora.Backend.Identity.Administracion;

/// <summary>
/// Códigos de error del módulo. El controlador los traduce a estados HTTP; el
/// servicio nunca conoce ASP.NET.
/// </summary>
public static class ErroresUsuarios
{
    public const string NoEncontrado = "no_encontrado";
    public const string EmailDuplicado = "email_duplicado";
    public const string NombreUsuarioDuplicado = "nombre_usuario_duplicado";
    public const string RolInvalido = "rol_invalido";
    public const string PasswordDebil = "password_debil";
    public const string PasswordIncorrecto = "password_incorrecto";
    public const string UltimoAdministrador = "ultimo_administrador";
    public const string OperacionSobreSiMismo = "operacion_sobre_si_mismo";
    public const string PrivilegioInsuficiente = "privilegio_insuficiente";
    public const string UsuarioInactivo = "usuario_inactivo";
    public const string SinCredencial = "sin_credencial";
    public const string DatosInvalidos = "datos_invalidos";
}

public static class TiposEventoUsuario
{
    public const string Alta = "ALTA";
    public const string Modificacion = "MODIFICACION";
    public const string CambioRol = "CAMBIO_ROL";
    public const string Inactivacion = "INACTIVACION";
    public const string Reactivacion = "REACTIVACION";
    public const string CredencialInicial = "CREDENCIAL_INICIAL";
    public const string Reseteo = "RESETEO";
    public const string CambioPropio = "CAMBIO_PROPIO";
}

/// <summary>
/// Vista administrativa de una cuenta. **No lleva el hash**: ninguna respuesta,
/// log ni documento OpenAPI lo expone, y la forma más segura de garantizarlo es
/// que el tipo que viaja no lo tenga.
/// </summary>
public sealed record UsuarioInterno(
    int IdUsuario,
    string NombreUsuario,
    string Email,
    string? Nombre,
    string? Apellido,
    int IdRol,
    string CodigoRol,
    bool Activo,
    bool TieneCredencial,
    bool CredencialPendiente,
    DateTimeOffset? CredencialExpira,
    DateTimeOffset FechaAlta);

public sealed record EventoUsuario(
    long IdEvento,
    int IdUsuario,
    string Tipo,
    int IdUsuarioEjecutor,
    string? NombreEjecutor,
    string? ValorAnterior,
    string? ValorNuevo,
    string? Motivo,
    DateTimeOffset Fecha);

public sealed record Rol(int IdRol, string Codigo, string Nombre, bool Activo);

public sealed record SolicitudUsuario(
    string NombreUsuario,
    string Email,
    string? Nombre,
    string? Apellido,
    string CodigoRol);

public sealed record FiltroUsuarios(
    string? Texto,
    string? CodigoRol,
    bool? Activo,
    int Numero,
    int Tamano);

/// <summary>
/// Resultado de generar o resetear una credencial. El password en claro va acá
/// y en ningún otro lado: se muestra una sola vez a quien lo generó y el
/// servidor no vuelve a poder leerlo.
/// </summary>
public sealed record CredencialGenerada(
    int IdUsuario,
    string NombreUsuario,
    string PasswordTemporal,
    DateTimeOffset Expira);

/// <summary>
/// Cambio de password propio. Devuelve nada: la respuesta de un cambio de
/// credencial no tiene por qué llevar información.
/// </summary>
public sealed record SolicitudCambioPropio(string PasswordActual, string PasswordNuevo);
