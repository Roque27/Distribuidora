using Distribuidora.Backend.Catalogo;

namespace Distribuidora.Backend.Precios;

public sealed record SolicitudLista(string Codigo, string Nombre);

public sealed class ListaPreciosService
{
    private readonly IListaPreciosRepository listas;

    public ListaPreciosService(IListaPreciosRepository listas)
    {
        this.listas = listas;
    }

    public Task<IReadOnlyList<ListaPrecios>> ListarAsync(
        bool soloActivas,
        CancellationToken cancellationToken = default)
    {
        return listas.ListarAsync(soloActivas, cancellationToken);
    }

    public Task<ListaPrecios?> ObtenerAsync(int idLista, CancellationToken cancellationToken = default)
    {
        return listas.ObtenerAsync(idLista, cancellationToken);
    }

    /// <summary>
    /// Lista con la que se cotiza cuando no se informa otra. Hasta US015 no hay
    /// cliente al que asignarle una, así que la predeterminada es el único
    /// respaldo.
    /// </summary>
    public Task<ListaPrecios?> ObtenerPredeterminadaAsync(CancellationToken cancellationToken = default)
    {
        return listas.ObtenerPredeterminadaAsync(cancellationToken);
    }

    public async Task<Resultado<ListaPrecios>> CrearAsync(
        SolicitudLista solicitud,
        CancellationToken cancellationToken = default)
    {
        if (Validar(solicitud) is { EsExito: false } invalida)
        {
            return Resultado<ListaPrecios>.Error(invalida.Codigo!, invalida.Mensaje!);
        }

        var (estado, idLista) = await listas.CrearAsync(Normalizar(0, solicitud, true), cancellationToken);

        return estado == AltaLista.Confirmada
            ? Resultado<ListaPrecios>.Exito((await listas.ObtenerAsync(idLista!.Value, cancellationToken))!)
            : Resultado<ListaPrecios>.Error(Codigo(estado), Mensaje(estado));
    }

    public async Task<Resultado<ListaPrecios>> ActualizarAsync(
        int idLista,
        SolicitudLista solicitud,
        CancellationToken cancellationToken = default)
    {
        if (Validar(solicitud) is { EsExito: false } invalida)
        {
            return Resultado<ListaPrecios>.Error(invalida.Codigo!, invalida.Mensaje!);
        }

        var estado = await listas.ActualizarAsync(Normalizar(idLista, solicitud, true), cancellationToken);

        return estado == AltaLista.Confirmada
            ? Resultado<ListaPrecios>.Exito((await listas.ObtenerAsync(idLista, cancellationToken))!)
            : Resultado<ListaPrecios>.Error(Codigo(estado), Mensaje(estado));
    }

    /// <summary>
    /// Inactivar una lista no toca sus precios: siguen ahí, con sus vigencias, y
    /// vuelven a servir si la lista se reactiva.
    /// </summary>
    public async Task<Resultado> CambiarEstadoAsync(
        int idLista,
        bool activo,
        CancellationToken cancellationToken = default)
    {
        var estado = await listas.CambiarEstadoAsync(idLista, activo, cancellationToken);

        return estado == AltaLista.Confirmada
            ? Resultado.Exito()
            : Resultado.Error(Codigo(estado), Mensaje(estado));
    }

    public async Task<Resultado> MarcarPredeterminadaAsync(
        int idLista,
        CancellationToken cancellationToken = default)
    {
        var estado = await listas.MarcarPredeterminadaAsync(idLista, cancellationToken);

        return estado == AltaLista.Confirmada
            ? Resultado.Exito()
            : Resultado.Error(
                ErroresPrecios.NoEncontrado,
                "La lista no existe o está inactiva: una lista inactiva no puede ser la predeterminada.");
    }

    private static Resultado Validar(SolicitudLista solicitud)
    {
        if (string.IsNullOrWhiteSpace(solicitud.Codigo))
        {
            return Resultado.Error(ErroresPrecios.DatosInvalidos, "El código de la lista es obligatorio.");
        }

        if (string.IsNullOrWhiteSpace(solicitud.Nombre))
        {
            return Resultado.Error(ErroresPrecios.DatosInvalidos, "El nombre de la lista es obligatorio.");
        }

        return Resultado.Exito();
    }

    private static ListaPrecios Normalizar(int idLista, SolicitudLista solicitud, bool activo)
    {
        return new ListaPrecios(
            idLista,
            Normalizacion.Codigo(solicitud.Codigo),
            Normalizacion.Texto(solicitud.Nombre),
            false,
            activo);
    }

    private static string Codigo(AltaLista estado)
    {
        return estado switch
        {
            AltaLista.NoEncontrada => ErroresPrecios.NoEncontrado,
            _ => ErroresPrecios.CodigoDuplicado
        };
    }

    private static string Mensaje(AltaLista estado)
    {
        return estado switch
        {
            AltaLista.NoEncontrada => "La lista de precios no existe.",
            _ => "El código de la lista ya está en uso."
        };
    }
}
