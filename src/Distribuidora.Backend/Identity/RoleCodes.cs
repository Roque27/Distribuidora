namespace Distribuidora.Backend.Identity;

public static class RoleCodes
{
    public const string Administrador = "ADMINISTRADOR";
    public const string Directivo = "DIRECTIVO";
    public const string Administracion = "ADMINISTRACION";
    public const string Vendedor = "VENDEDOR";
    public const string Repartidor = "REPARTIDOR";
    public const string Cliente = "CLIENTE";

    public static readonly IReadOnlyCollection<string> All = new[]
    {
        Administrador,
        Directivo,
        Administracion,
        Vendedor,
        Repartidor,
        Cliente
    };

    public static bool IsKnown(string code)
    {
        return All.Contains(code, StringComparer.Ordinal);
    }
}