using Distribuidora.Backend.Catalogo;

namespace Distribuidora.Backend.Clientes;

public enum AltaCliente
{
    Confirmada,
    NoEncontrado,
    CodigoDuplicado,

    /// <summary>
    /// Otro cliente activo ya tiene esa identificación fiscal, comparada por su
    /// forma normalizada. Lo rechaza el índice del motor, no una consulta previa.
    /// </summary>
    IdentificacionDuplicada,

    ReferenciaInvalida,

    /// <summary>
    /// La vigencia informada se superpone con otra asignación del mismo cliente.
    /// Es la restricción de exclusión de V016.
    /// </summary>
    VigenciaSolapada
}

public interface IClienteRepository
{
    Task<Pagina<ClienteDeGrilla>> BuscarAsync(
        FiltroClientes filtro,
        CancellationToken cancellationToken = default);

    Task<Cliente?> ObtenerAsync(int idCliente, CancellationToken cancellationToken = default);

    /// <summary>
    /// Cliente activo que ya tiene esa identificación. La historia pide que un
    /// duplicado no solo se rechace sino que permita localizar el registro
    /// existente: sin esto, quien carga ve un error y no sabe contra qué chocó.
    /// </summary>
    Task<Cliente?> BuscarPorIdentificacionAsync(
        string tipoIdentificacion,
        string numeroIdentificacion,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Crea el cliente y habilita su sucursal principal en la misma transacción.
    /// Un cliente sin sucursal principal no puede comprar en ningún lado, así
    /// que dejarlo a medias produce un registro que no sirve.
    /// </summary>
    Task<(AltaCliente Estado, int? IdCliente)> CrearAsync(
        Cliente cliente,
        int idSucursalPrincipal,
        int idUsuario,
        CancellationToken cancellationToken = default);

    Task<AltaCliente> ActualizarAsync(Cliente cliente, CancellationToken cancellationToken = default);

    Task<AltaCliente> CambiarEstadoAsync(
        int idCliente,
        bool activo,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ContactoCliente>> ListarContactosAsync(
        int idCliente,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Agrega o corrige un contacto. Marcarlo como predeterminado le retira la
    /// marca al anterior de la misma función en la misma transacción: el índice
    /// único parcial admite uno solo, así que hacerlo en dos pasos falla a la
    /// mitad.
    /// </summary>
    Task<(AltaCliente Estado, int? IdContacto)> GuardarContactoAsync(
        ContactoCliente contacto,
        CancellationToken cancellationToken = default);

    Task<AltaCliente> CambiarEstadoContactoAsync(
        int idContacto,
        bool activo,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DomicilioCliente>> ListarDomiciliosAsync(
        int idCliente,
        CancellationToken cancellationToken = default);

    Task<(AltaCliente Estado, int? IdDomicilio)> GuardarDomicilioAsync(
        DomicilioCliente domicilio,
        CancellationToken cancellationToken = default);

    Task<AltaCliente> CambiarEstadoDomicilioAsync(
        int idDomicilio,
        bool activo,
        CancellationToken cancellationToken = default);
}

public interface IAsignacionComercialRepository
{
    Task<IReadOnlyList<SucursalHabilitada>> ListarSucursalesAsync(
        int idCliente,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Habilita una sucursal. Marcarla como principal le retira la marca a la
    /// anterior en la misma transacción.
    /// </summary>
    Task<AltaCliente> HabilitarSucursalAsync(
        int idCliente,
        int idSucursal,
        bool esPrincipal,
        int idUsuario,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Revoca la habilitación sin borrar la fila: los pedidos anteriores siguen
    /// apuntando a esa sucursal. La principal no se puede revocar; primero hay
    /// que nombrar otra.
    /// </summary>
    Task<AltaCliente> RevocarSucursalAsync(
        int idCliente,
        int idSucursal,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AsignacionComercial>> ListarAsignacionesAsync(
        int idCliente,
        TipoAsignacion tipo,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Cierra la asignación vigente en el instante de arranque de la nueva y la
    /// inserta, en una sola transacción. Es un relevo, no una edición: la
    /// anterior conserva su tramo y el histórico queda.
    /// </summary>
    Task<(AltaCliente Estado, long? IdAsignacion)> AsignarAsync(
        TipoAsignacion tipo,
        AsignacionComercial asignacion,
        CancellationToken cancellationToken = default);

    Task<AltaCliente> CerrarAsignacionAsync(
        TipoAsignacion tipo,
        long idAsignacion,
        DateTimeOffset hasta,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Clientes de la cartera de un usuario en un instante. Es lo que la segunda
    /// entrega cruza con el alcance de sucursal de US012.
    /// </summary>
    Task<IReadOnlyList<int>> ListarCarteraAsync(
        int idUsuario,
        TipoAsignacion tipo,
        DateTimeOffset fecha,
        CancellationToken cancellationToken = default);
}
