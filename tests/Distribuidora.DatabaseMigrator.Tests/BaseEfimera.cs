using Npgsql;

namespace Distribuidora.DatabaseMigrator.Tests;

/// <summary>
/// Base de datos descartable para una sola prueba.
///
/// El migrador aplica DDL sobre toda la instalación, así que no puede
/// ejercitarse contra la base de desarrollo compartida: cada caso necesita la
/// suya. Se crea desde la conexión de mantenimiento indicada en
/// <c>DISTRIBUIDORA_TEST_CONNECTION</c> y se elimina al terminar.
/// </summary>
public sealed class BaseEfimera : IAsyncDisposable
{
    private const string VariableConexion = "DISTRIBUIDORA_TEST_CONNECTION";

    private BaseEfimera(string cadenaMantenimiento, string nombre, string cadena)
    {
        CadenaMantenimiento = cadenaMantenimiento;
        Nombre = nombre;
        Cadena = cadena;
    }

    public string CadenaMantenimiento { get; }

    public string Nombre { get; }

    public string Cadena { get; }

    public static bool Disponible => !string.IsNullOrWhiteSpace(
        Environment.GetEnvironmentVariable(VariableConexion));

    public static async Task<BaseEfimera?> CrearAsync()
    {
        var cadenaMantenimiento = Environment.GetEnvironmentVariable(VariableConexion);
        if (string.IsNullOrWhiteSpace(cadenaMantenimiento))
        {
            return null;
        }

        var nombre = $"mig_test_{Guid.NewGuid():N}"[..24];

        await using (var conexion = new NpgsqlConnection(cadenaMantenimiento))
        {
            await conexion.OpenAsync();
            await using var comando = conexion.CreateCommand();
            comando.CommandText = $"CREATE DATABASE \"{nombre}\";";
            await comando.ExecuteNonQueryAsync();
        }

        var constructor = new NpgsqlConnectionStringBuilder(cadenaMantenimiento)
        {
            Database = nombre
        };

        return new BaseEfimera(cadenaMantenimiento, nombre, constructor.ConnectionString);
    }

    public NpgsqlDataSource CrearDataSource()
    {
        return NpgsqlDataSource.Create(Cadena);
    }

    public async Task<object?> EscalarAsync(string sql)
    {
        await using var origen = CrearDataSource();
        await using var comando = origen.CreateCommand(sql);
        return await comando.ExecuteScalarAsync();
    }

    public async Task EjecutarAsync(string sql)
    {
        await using var origen = CrearDataSource();
        await using var comando = origen.CreateCommand(sql);
        await comando.ExecuteNonQueryAsync();
    }

    public async ValueTask DisposeAsync()
    {
        NpgsqlConnection.ClearAllPools();

        await using var conexion = new NpgsqlConnection(CadenaMantenimiento);
        await conexion.OpenAsync();
        await using var comando = conexion.CreateCommand();
        comando.CommandText = $"DROP DATABASE IF EXISTS \"{Nombre}\" WITH (FORCE);";
        await comando.ExecuteNonQueryAsync();
    }
}
