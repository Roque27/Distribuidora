namespace Distribuidora.Backend.Identity;

public static class RoleCodes
{
    public const string Administrador = "ADMINISTRADOR";
    public const string Directivo = "DIRECTIVO";
    public const string Administracion = "ADMINISTRACION";
    public const string Vendedor = "VENDEDOR";
    public const string Repartidor = "REPARTIDOR";
    public const string Cliente = "CLIENTE";

    /// <summary>
    /// Representante externo que opera desde Web B2B para una cartera aprobada.
    /// Lo incorpora V015; el vendedor de calle sigue siendo <see cref="Vendedor"/>.
    /// </summary>
    public const string Preventista = "PREVENTISTA";

    public static readonly IReadOnlyCollection<string> All = new[]
    {
        Administrador,
        Directivo,
        Administracion,
        Vendedor,
        Repartidor,
        Cliente,
        Preventista
    };

    public static bool IsKnown(string code)
    {
        return All.Contains(code, StringComparer.Ordinal);
    }
}