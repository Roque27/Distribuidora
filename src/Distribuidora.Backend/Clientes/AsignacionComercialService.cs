using Distribuidora.Backend.Catalogo;
using Distribuidora.Backend.Identity;
using Distribuidora.Backend.Identity.Administracion;
using Distribuidora.Backend.Inventario;
using Distribuidora.Backend.Precios;

namespace Distribuidora.Backend.Clientes;

/// <summary>
/// Sucursales habilitadas y asignación de vendedor y preventista.
///
/// La intersección entre el alcance de sucursal del usuario (US012) y las
/// sucursales habilitadas al cliente se calcula acá y en ningún otro lado: dos
/// implementaciones de la misma regla terminan discrepando el día que alguien
/// revoca una habilitación.
/// </summary>
public sealed class AsignacionComercialService
{
    private readonly IAsignacionComercialRepository asignaciones;
    private readonly IClienteRepository clientes;
    private readonly IUsuarioAdministracionRepository usuarios;
    private readonly IAdministracionRepository administracion;

    public AsignacionComercialService(
        IAsignacionComercialRepository asignaciones,
        IClienteRepository clientes,
        IUsuarioAdministracionRepository usuarios,
        IAdministracionRepository administracion)
    {
        this.asignaciones = asignaciones;
        this.clientes = clientes;
        this.usuarios = usuarios;
        this.administracion = administracion;
    }

    public Task<IReadOnlyList<SucursalHabilitada>> ListarSucursalesAsync(
        int idCliente,
        CancellationToken cancellationToken = default)
    {
        return asignaciones.ListarSucursalesAsync(idCliente, cancellationToken);
    }

    public async Task<Resultado> HabilitarSucursalAsync(
        int idCliente,
        int idSucursal,
        bool esPrincipal,
        int idUsuario,
        CancellationToken cancellationToken = default)
    {
        if (await clientes.ObtenerAsync(idCliente, cancellationToken) is null)
        {
            return Resultado.Error(ErroresClientes.NoEncontrado, "El cliente no existe.");
        }

        var estado = await asignaciones.HabilitarSucursalAsync(
            idCliente, idSucursal, esPrincipal, idUsuario, cancellationToken);

        return estado == AltaCliente.Confirmada
            ? Resultado.Exito()
            : Resultado.Error(ClienteService.Codigo(estado), ClienteService.Mensaje(estado));
    }

    /// <summary>
    /// Revocar no altera los pedidos históricos: la sucursal deja de admitir
    /// pedidos nuevos y nada más.
    /// </summary>
    public async Task<Resultado> RevocarSucursalAsync(
        int idCliente,
        int idSucursal,
        CancellationToken cancellationToken = default)
    {
        var habilitadas = await asignaciones.ListarSucursalesAsync(idCliente, cancellationToken);
        var objetivo = habilitadas.FirstOrDefault(sucursal => sucursal.IdSucursal == idSucursal);

        if (objetivo is null || !objetivo.Activo)
        {
            return Resultado.Error(
                ErroresClientes.NoEncontrado, "El cliente no tenía esa sucursal habilitada.");
        }

        if (objetivo.EsPrincipal)
        {
            return Resultado.Error(
                ErroresClientes.SucursalNoHabilitada,
                "Es la sucursal principal: primero hay que nombrar otra.");
        }

        var estado = await asignaciones.RevocarSucursalAsync(idCliente, idSucursal, cancellationToken);

        return estado == AltaCliente.Confirmada
            ? Resultado.Exito()
            : Resultado.Error(ClienteService.Codigo(estado), ClienteService.Mensaje(estado));
    }

    public Task<IReadOnlyList<AsignacionComercial>> ListarAsignacionesAsync(
        int idCliente,
        TipoAsignacion tipo,
        CancellationToken cancellationToken = default)
    {
        return asignaciones.ListarAsignacionesAsync(idCliente, tipo, cancellationToken);
    }

    /// <summary>
    /// Asigna el vendedor o el preventista vigente. Si ya había uno, su
    /// asignación se cierra en el instante en que arranca la nueva: es un
    /// relevo, y la anterior queda con su tramo para la auditoría.
    /// </summary>
    public async Task<Resultado> AsignarAsync(
        int idCliente,
        TipoAsignacion tipo,
        SolicitudAsignacion solicitud,
        int idUsuarioAsigna,
        CancellationToken cancellationToken = default)
    {
        var vigencia = new Vigencia(solicitud.Desde, solicitud.Hasta);
        if (!vigencia.EsValida)
        {
            return Resultado.Error(
                ErroresClientes.VigenciaInvalida,
                "El fin de vigencia tiene que ser posterior a su inicio.");
        }

        if (await clientes.ObtenerAsync(idCliente, cancellationToken) is null)
        {
            return Resultado.Error(ErroresClientes.NoEncontrado, "El cliente no existe.");
        }

        var validacion = await ValidarUsuarioAsync(solicitud.IdUsuario, tipo, cancellationToken);
        if (!validacion.EsExito)
        {
            return validacion;
        }

        var (estado, _) = await asignaciones.AsignarAsync(
            tipo,
            new AsignacionComercial(
                0, idCliente, solicitud.IdUsuario, string.Empty, true,
                vigencia, idUsuarioAsigna, DateTimeOffset.UtcNow),
            cancellationToken);

        return estado == AltaCliente.Confirmada
            ? Resultado.Exito()
            : Resultado.Error(ClienteService.Codigo(estado), ClienteService.Mensaje(estado));
    }

    public async Task<Resultado> CerrarAsignacionAsync(
        TipoAsignacion tipo,
        long idAsignacion,
        DateTimeOffset hasta,
        CancellationToken cancellationToken = default)
    {
        var estado = await asignaciones.CerrarAsignacionAsync(
            tipo, idAsignacion, hasta, cancellationToken);

        return estado == AltaCliente.Confirmada
            ? Resultado.Exito()
            : Resultado.Error(ClienteService.Codigo(estado), ClienteService.Mensaje(estado));
    }

    /// <summary>
    /// Sucursales donde un usuario de cartera puede operar para un cliente: la
    /// intersección entre su alcance de US012 y las sucursales habilitadas.
    ///
    /// Devuelve la lista vacía cuando no hay intersección. Quien la consume
    /// tiene que traducir eso a un rechazo y no a "todavía no cargaron nada",
    /// que es lo que la historia pide evitar.
    /// </summary>
    public async Task<IReadOnlyList<SucursalHabilitada>> ResolverSucursalesOperablesAsync(
        int idUsuario,
        int idCliente,
        CancellationToken cancellationToken = default)
    {
        var alcance = await administracion.ListarSucursalesDeUsuarioAsync(idUsuario, cancellationToken);
        var habilitadas = await asignaciones.ListarSucursalesAsync(idCliente, cancellationToken);

        return habilitadas
            .Where(sucursal => sucursal.Activo && alcance.Contains(sucursal.IdSucursal))
            .ToArray();
    }

    public Task<IReadOnlyList<int>> ListarCarteraAsync(
        int idUsuario,
        TipoAsignacion tipo,
        DateTimeOffset? fecha = null,
        CancellationToken cancellationToken = default)
    {
        return asignaciones.ListarCarteraAsync(
            idUsuario, tipo, fecha ?? DateTimeOffset.UtcNow, cancellationToken);
    }

    /// <summary>
    /// El rol tiene que corresponder con el tipo de asignación. Un preventista
    /// en el lugar del vendedor operaría desde el portal equivocado, y la clave
    /// foránea no lo puede distinguir porque las dos apuntan a la misma tabla de
    /// usuarios.
    /// </summary>
    private async Task<Resultado> ValidarUsuarioAsync(
        int idUsuario,
        TipoAsignacion tipo,
        CancellationToken cancellationToken)
    {
        var usuario = await usuarios.ObtenerAsync(idUsuario, cancellationToken);
        if (usuario is null)
        {
            return Resultado.Error(ErroresClientes.ReferenciaInvalida, "El usuario no existe.");
        }

        if (!usuario.Activo)
        {
            return Resultado.Error(
                ErroresClientes.ReferenciaInvalida,
                "El usuario está inactivo y no puede recibir cartera.");
        }

        var esperado = tipo == TipoAsignacion.Vendedor ? RoleCodes.Vendedor : RoleCodes.Preventista;
        return string.Equals(usuario.CodigoRol, esperado, StringComparison.Ordinal)
            ? Resultado.Exito()
            : Resultado.Error(
                ErroresClientes.RolInvalido,
                $"La asignación exige un usuario con rol {esperado}.");
    }
}
