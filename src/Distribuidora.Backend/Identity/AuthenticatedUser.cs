namespace Distribuidora.Backend.Identity;

public sealed record AuthenticatedUser(
    int IdUsuario,
    string NombreUsuario,
    string Email,

    /// <summary>
    /// Nulo mientras la cuenta no tiene credencial: US020 crea usuarios sin
    /// password y el administrador genera la inicial en un segundo paso. El
    /// verificador ya rechaza un hash vacío, así que esa cuenta no autentica.
    /// </summary>
    string? PasswordHash,
    bool UsuarioActivo,
    string CodigoRol,
    bool RolActivo,

    /// <summary>
    /// La credencial es temporal y el usuario tiene que cambiarla antes de
    /// operar. No impide autenticarse: impide todo lo demás.
    /// </summary>
    bool CredencialPendiente = false,

    /// <summary>
    /// Vencimiento de la credencial temporal. Una vez vencida no autentica y
    /// hace falta un reseteo nuevo.
    /// </summary>
    DateTimeOffset? CredencialExpira = null);
