using System.Text.RegularExpressions;

namespace Distribuidora.Backend.Catalogo;

/// <summary>
/// Normaliza códigos internos, SKU y códigos de barras antes de persistirlos.
/// Se conserva el valor tal como lo escribió el usuario salvo el recorte y el
/// colapso de espacios internos; la unicidad la garantizan los índices
/// funcionales <c>UPPER(TRIM(...))</c> de V008.
/// </summary>
public static partial class Normalizacion
{
    public static string Codigo(string valor)
    {
        return EspaciosRedundantes().Replace(valor.Trim(), " ");
    }

    /// <summary>
    /// Clave de comparación equivalente a la del índice funcional del motor.
    /// </summary>
    public static string Clave(string valor)
    {
        return Codigo(valor).ToUpperInvariant();
    }

    public static string Texto(string valor)
    {
        return EspaciosRedundantes().Replace(valor.Trim(), " ");
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex EspaciosRedundantes();
}
