using System.Security.Cryptography;

namespace Distribuidora.Backend.Identity;

/// <summary>
/// Reglas del password, declaradas una sola vez y aplicadas siempre en el
/// backend. Web Core las muestra pero no las implementa: una validación de
/// cliente que difiera de la del servidor produce un rechazo que el usuario no
/// entiende y no puede corregir.
/// </summary>
public static class PoliticaPassword
{
    /// <summary>
    /// Mínimo corporativo clásico. Es bajo para un sistema con acceso a precios,
    /// stock y pedidos, y quedó asumido a conciencia al planificar US020: subirlo
    /// es cambiar este número.
    /// </summary>
    public const int LongitudMinima = 8;

    /// <summary>El verificador rechaza cualquier password más largo que esto.</summary>
    public const int LongitudMaxima = 1024;

    /// <summary>
    /// Alfabeto del password temporal. Sin caracteres que se confundan al
    /// dictarlos o copiarlos de una pantalla: cero y O, uno y ele y i mayúscula.
    /// </summary>
    private const string Alfabeto = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789";

    private const int LongitudTemporal = 16;

    public static bool EsValido(string? password)
    {
        return Describir(password) is null;
    }

    /// <summary>
    /// Devuelve el motivo del rechazo, o <c>null</c> si el password cumple. El
    /// mensaje nunca repite el password.
    /// </summary>
    public static string? Describir(string? password)
    {
        if (string.IsNullOrEmpty(password) || password.Length < LongitudMinima)
        {
            return $"El password necesita al menos {LongitudMinima} caracteres.";
        }

        if (password.Length > LongitudMaxima)
        {
            return $"El password no puede superar los {LongitudMaxima} caracteres.";
        }

        if (!password.Any(char.IsUpper)
            || !password.Any(char.IsLower)
            || !password.Any(char.IsDigit))
        {
            return "El password necesita al menos una mayúscula, una minúscula y un dígito.";
        }

        return null;
    }

    /// <summary>
    /// Genera un password temporal. Se muestra una sola vez a quien lo generó y
    /// el servidor no vuelve a poder leerlo: lo que persiste es su hash.
    ///
    /// Los tres caracteres obligatorios se colocan en posiciones sorteadas en
    /// lugar de al principio: un prefijo fijo reduce la entropía real a la del
    /// resto de la cadena.
    /// </summary>
    public static string GenerarTemporal()
    {
        var caracteres = new char[LongitudTemporal];
        for (var indice = 0; indice < caracteres.Length; indice++)
        {
            caracteres[indice] = Alfabeto[RandomNumberGenerator.GetInt32(Alfabeto.Length)];
        }

        foreach (var (posicion, obligatorio) in Posiciones(caracteres.Length))
        {
            caracteres[posicion] = obligatorio;
        }

        return new string(caracteres);
    }

    private static IEnumerable<(int Posicion, char Caracter)> Posiciones(int longitud)
    {
        var elegidas = new HashSet<int>();
        foreach (var alfabeto in new[] { "ABCDEFGHJKLMNPQRSTUVWXYZ", "abcdefghijkmnopqrstuvwxyz", "23456789" })
        {
            int posicion;
            do
            {
                posicion = RandomNumberGenerator.GetInt32(longitud);
            }
            while (!elegidas.Add(posicion));

            yield return (posicion, alfabeto[RandomNumberGenerator.GetInt32(alfabeto.Length)]);
        }
    }
}
