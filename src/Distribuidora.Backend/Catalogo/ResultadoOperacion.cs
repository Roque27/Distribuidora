namespace Distribuidora.Backend.Catalogo;

/// <summary>
/// Códigos de error del módulo. El controlador los traduce a estados HTTP; el
/// servicio de dominio nunca conoce ASP.NET.
/// </summary>
public static class ErroresCatalogo
{
    public const string NoEncontrado = "no_encontrado";
    public const string CodigoDuplicado = "codigo_duplicado";
    public const string SkuDuplicado = "sku_duplicado";
    public const string CodigoBarrasDuplicado = "codigo_barras_duplicado";
    public const string ReferenciaInvalida = "referencia_invalida";
    public const string ReferenciaInactiva = "referencia_inactiva";
    public const string CicloDeCategorias = "ciclo_de_categorias";
    public const string DimensionIncompatible = "dimension_incompatible";
    public const string PrecisionInvalida = "precision_invalida";
    public const string ConfiguracionIncompleta = "configuracion_incompleta";
    public const string TransicionInvalida = "transicion_invalida";
    public const string ComposicionInvalida = "composicion_invalida";
    public const string DatosInvalidos = "datos_invalidos";
}

public sealed class Resultado<T>
{
    private Resultado(T? valor, string? codigo, string? mensaje)
    {
        Valor = valor;
        Codigo = codigo;
        Mensaje = mensaje;
    }

    public T? Valor { get; }

    public string? Codigo { get; }

    public string? Mensaje { get; }

    public bool EsExito => Codigo is null;

    public static Resultado<T> Exito(T valor)
    {
        return new Resultado<T>(valor, null, null);
    }

    public static Resultado<T> Error(string codigo, string mensaje)
    {
        return new Resultado<T>(default, codigo, mensaje);
    }
}

public sealed class Resultado
{
    private Resultado(string? codigo, string? mensaje)
    {
        Codigo = codigo;
        Mensaje = mensaje;
    }

    public string? Codigo { get; }

    public string? Mensaje { get; }

    public bool EsExito => Codigo is null;

    public static Resultado Exito()
    {
        return new Resultado(null, null);
    }

    public static Resultado Error(string codigo, string mensaje)
    {
        return new Resultado(codigo, mensaje);
    }
}
