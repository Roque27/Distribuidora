using Distribuidora.Backend.Catalogo;

namespace Distribuidora.Backend.Precios;

public enum AltaLista
{
    Confirmada,
    NoEncontrada,
    CodigoDuplicado
}

public interface IListaPreciosRepository
{
    Task<IReadOnlyList<ListaPrecios>> ListarAsync(
        bool soloActivas,
        CancellationToken cancellationToken = default);

    Task<ListaPrecios?> ObtenerAsync(int idLista, CancellationToken cancellationToken = default);

    Task<ListaPrecios?> ObtenerPredeterminadaAsync(CancellationToken cancellationToken = default);

    Task<(AltaLista Estado, int? IdLista)> CrearAsync(
        ListaPrecios lista,
        CancellationToken cancellationToken = default);

    Task<AltaLista> ActualizarAsync(ListaPrecios lista, CancellationToken cancellationToken = default);

    Task<AltaLista> CambiarEstadoAsync(
        int idLista,
        bool activo,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Marca la lista como predeterminada y retira la marca de la anterior en la
    /// misma transacción. El índice único parcial de V013 admite una sola lista
    /// predeterminada activa, así que hacerlo en dos pasos falla a la mitad.
    /// </summary>
    Task<AltaLista> MarcarPredeterminadaAsync(
        int idLista,
        CancellationToken cancellationToken = default);
}

public enum AltaPrecio
{
    Confirmado,
    NoEncontrado,

    /// <summary>
    /// El motor rechazó la vigencia por solaparse con otra de la misma clave
    /// comercial. Es la restricción de exclusión de V013, no una validación de
    /// aplicación: dos altas simultáneas validan contra el estado previo y las
    /// dos entrarían.
    /// </summary>
    VigenciaSolapada,

    ReferenciaInvalida
}

/// <summary>
/// Estado del producto y de la modalidad frente a una sucursal, más los dos
/// importes candidatos. El repositorio no elige: devuelve lo que hay y el
/// servicio aplica la precedencia. La exclusión de surtido gana sobre el
/// override, y esa regla tiene que estar escrita, no implícita en el orden de
/// los <c>JOIN</c>.
/// </summary>
public sealed record CandidatosPrecio(
    bool ProductoExiste,
    bool ModalidadVendible,
    bool Excluida,
    PrecioLista? Global,
    PrecioSucursal? Sucursal);

public interface IPrecioRepository
{
    Task<Pagina<PrecioDeLista>> BuscarAsync(
        FiltroPrecios filtro,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Todas las vigencias de una clave comercial, de la más nueva a la más
    /// vieja. Es la auditoría que la historia pide: ningún precio anterior se
    /// pierde ni se reescribe.
    /// </summary>
    Task<IReadOnlyList<PrecioLista>> ListarVigenciasAsync(
        int idLista,
        int idProducto,
        int? idPresentacion,
        CancellationToken cancellationToken = default);

    Task<PrecioLista?> ObtenerAsync(long idPrecio, CancellationToken cancellationToken = default);

    Task<(AltaPrecio Estado, long? IdPrecio)> CrearAsync(
        PrecioLista precio,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Cierra la vigencia que estuviera abierta en el instante de arranque del
    /// precio nuevo y lo inserta, en una sola transacción. Es la operación de
    /// reemplazo: no edita el importe anterior, lo termina.
    /// </summary>
    Task<(AltaPrecio Estado, long? IdPrecio)> ReemplazarAsync(
        PrecioLista precio,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Termina la vigencia de un precio. Inactivar un precio es ponerle un fin,
    /// nunca borrarlo.
    /// </summary>
    Task<AltaPrecio> CerrarAsync(
        long idPrecio,
        DateTimeOffset hasta,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PrecioDeSucursal>> ListarOverridesAsync(
        int idLista,
        int idSucursal,
        CancellationToken cancellationToken = default);

    Task<PrecioSucursal?> ObtenerOverrideAsync(
        long idPrecioSucursal,
        CancellationToken cancellationToken = default);

    Task<(AltaPrecio Estado, long? IdPrecio)> ReemplazarOverrideAsync(
        PrecioSucursal precio,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retira el override cerrando su vigencia. A partir de ahí la sucursal
    /// vuelve a cotizar con el importe global, sin que haga falta copiarlo.
    /// </summary>
    Task<AltaPrecio> CerrarOverrideAsync(
        long idPrecioSucursal,
        DateTimeOffset hasta,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ExclusionDeSurtido>> ListarExclusionesAsync(
        int idSucursal,
        CancellationToken cancellationToken = default);

    Task<bool> ExcluirAsync(ExclusionSurtido exclusion, CancellationToken cancellationToken = default);

    Task<bool> IncluirAsync(
        int idSucursal,
        int idProducto,
        int? idPresentacion,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Estado y candidatos de una clave comercial en una fecha. Una sola consulta:
    /// preguntar dos veces abre una ventana en la que el override puede cerrarse
    /// entre una y otra y la resolución mezcla dos instantes.
    /// </summary>
    Task<CandidatosPrecio> ResolverAsync(
        int idLista,
        int idSucursal,
        int idProducto,
        int? idPresentacion,
        DateTimeOffset fecha,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Modalidades vendibles sin precio vigente en la lista. Un precio cero es un
    /// precio: no aparece acá.
    /// </summary>
    Task<IReadOnlyList<ModalidadSinPrecio>> ListarFaltantesAsync(
        int idLista,
        DateTimeOffset fecha,
        CancellationToken cancellationToken = default);
}

public interface IActualizacionMasivaRepository
{
    /// <summary>
    /// Precios vigentes de la lista, con los datos del catálogo que la vista
    /// previa necesita mostrar.
    /// </summary>
    Task<IReadOnlyList<PrecioVigente>> ListarVigentesAsync(
        int idLista,
        DateTimeOffset fecha,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Cierra cada precio vigente y abre uno nuevo con el importe actualizado, en
    /// una sola transacción, y registra la auditoría. No edita importes: el
    /// histórico queda intacto porque nunca se lo toca.
    ///
    /// El importe nuevo lo calcula <paramref name="calcular"/>, que llega desde el
    /// servicio: la regla monetaria de D001 es redondeo al par y PostgreSQL
    /// redondea hacia arriba, así que hacer la cuenta en SQL daría una vista
    /// previa que no coincide con lo que después se confirma.
    ///
    /// Las filas se leen con <c>FOR UPDATE</c> dentro de la misma transacción: sin
    /// eso, un precio cargado entre la lectura y la escritura quedaría sin
    /// actualizar y la auditoría diría que se actualizó.
    /// </summary>
    Task<(int Afectados, ActualizacionMasiva? Auditoria)> AplicarAsync(
        int idLista,
        decimal porcentaje,
        DateTimeOffset desde,
        int idUsuario,
        Func<decimal, decimal> calcular,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ActualizacionMasiva>> ListarAsync(
        int idLista,
        CancellationToken cancellationToken = default);
}
