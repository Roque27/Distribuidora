namespace Distribuidora.Backend.Identity;

public sealed record AuthenticatedUser(
    int IdUsuario,
    string NombreUsuario,
    string Email,
    string PasswordHash,
    bool UsuarioActivo,
    string CodigoRol,
    bool RolActivo);