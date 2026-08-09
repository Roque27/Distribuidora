using Distribuidora.Backend.Catalogo;

namespace Distribuidora.Backend.Precios;

/// <summary>
/// Actualización porcentual de una lista completa. No edita importes: cierra
/// cada vigencia y abre una nueva, así el histórico queda intacto.
/// </summary>
public sealed class ActualizacionMasivaService
{
    /// <summary>
    /// Por debajo de -100 % el importe daría negativo. Exactamente -100 % deja
    /// todo en cero, que es un precio válido.
    /// </summary>
    private const decimal PorcentajeMinimo = -100m;

    private readonly IActualizacionMasivaRepository actualizaciones;
    private readonly IListaPreciosRepository listas;

    public ActualizacionMasivaService(
        IActualizacionMasivaRepository actualizaciones,
        IListaPreciosRepository listas)
    {
        this.actualizaciones = actualizaciones;
        this.listas = listas;
    }

    /// <summary>
    /// Importes resultantes sin tocar nada. La historia exige mostrar esto y
    /// pedir confirmación antes de crear las vigencias nuevas.
    /// </summary>
    public async Task<Resultado<IReadOnlyList<VistaPreviaPrecio>>> PrevisualizarAsync(
        int idLista,
        decimal porcentaje,
        DateTimeOffset? fecha = null,
        CancellationToken cancellationToken = default)
    {
        if (Validar(porcentaje) is { EsExito: false } invalido)
        {
            return Resultado<IReadOnlyList<VistaPreviaPrecio>>.Error(invalido.Codigo!, invalido.Mensaje!);
        }

        if (await listas.ObtenerAsync(idLista, cancellationToken) is null)
        {
            return Resultado<IReadOnlyList<VistaPreviaPrecio>>.Error(
                ErroresPrecios.NoEncontrado, "La lista de precios no existe.");
        }

        var vigentes = await actualizaciones.ListarVigentesAsync(
            idLista, fecha ?? DateTimeOffset.UtcNow, cancellationToken);

        IReadOnlyList<VistaPreviaPrecio> vista = vigentes
            .Select(vigente => new VistaPreviaPrecio(vigente, Calcular(vigente.Importe, porcentaje)))
            .ToArray();

        return Resultado<IReadOnlyList<VistaPreviaPrecio>>.Exito(vista);
    }

    public async Task<Resultado<ActualizacionMasiva>> AplicarAsync(
        int idLista,
        decimal porcentaje,
        int idUsuario,
        DateTimeOffset? desde = null,
        CancellationToken cancellationToken = default)
    {
        if (Validar(porcentaje) is { EsExito: false } invalido)
        {
            return Resultado<ActualizacionMasiva>.Error(invalido.Codigo!, invalido.Mensaje!);
        }

        var lista = await listas.ObtenerAsync(idLista, cancellationToken);
        if (lista is null)
        {
            return Resultado<ActualizacionMasiva>.Error(
                ErroresPrecios.NoEncontrado, "La lista de precios no existe.");
        }

        if (!lista.Activo)
        {
            return Resultado<ActualizacionMasiva>.Error(
                ErroresPrecios.ReferenciaInvalida,
                "La lista está inactiva y no admite precios nuevos.");
        }

        var (afectados, auditoria) = await actualizaciones.AplicarAsync(
            idLista,
            porcentaje,
            desde ?? DateTimeOffset.UtcNow,
            idUsuario,
            importe => Calcular(importe, porcentaje),
            cancellationToken);

        if (auditoria is null)
        {
            return Resultado<ActualizacionMasiva>.Error(
                afectados == 0 ? ErroresPrecios.SinPrecio : ErroresPrecios.VigenciaSolapada,
                "No se actualizó ningún precio: la lista no tiene importes vigentes, "
                + "o alguno tiene una vigencia futura que la actualización pisaría.");
        }

        return Resultado<ActualizacionMasiva>.Exito(auditoria);
    }

    public Task<IReadOnlyList<ActualizacionMasiva>> ListarAsync(
        int idLista,
        CancellationToken cancellationToken = default)
    {
        return actualizaciones.ListarAsync(idLista, cancellationToken);
    }

    /// <summary>
    /// El porcentaje se aplica sobre el importe y el resultado se redondea al par
    /// una sola vez, igual que cualquier otro importe de la instalación. Una
    /// actualización que excede la precisión monetaria cae en esa misma regla.
    /// </summary>
    private static decimal Calcular(decimal importe, decimal porcentaje)
    {
        return Importes.Redondear(importe * (1m + (porcentaje / 100m)));
    }

    private static Resultado Validar(decimal porcentaje)
    {
        return porcentaje < PorcentajeMinimo
            ? Resultado.Error(
                ErroresPrecios.DatosInvalidos,
                "Un porcentaje menor que -100 dejaría importes negativos.")
            : Resultado.Exito();
    }
}
