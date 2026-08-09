using Distribuidora.Backend.Catalogo;
using Distribuidora.Backend.Identity;
using Distribuidora.Backend.Identity.Sessions;

namespace Distribuidora.Backend.Clientes;

/// <summary>
/// Autorregistro, revisión de solicitudes, vínculos de cuenta y resolución del
/// contexto del portal.
///
/// El aislamiento se resuelve siempre acá: el cliente sale del vínculo aprobado
/// de la sesión y nunca de un parámetro del request.
/// </summary>
public sealed class AccesoService
{
    private readonly IAccesoRepository accesos;
    private readonly IClienteRepository clientes;
    private readonly IAsignacionComercialRepository asignaciones;
    private readonly AsignacionComercialService comercial;
    private readonly PasswordHashVerifier hasher;
    private readonly SessionService sesiones;

    public AccesoService(
        IAccesoRepository accesos,
        IClienteRepository clientes,
        IAsignacionComercialRepository asignaciones,
        AsignacionComercialService comercial,
        PasswordHashVerifier hasher,
        SessionService sesiones)
    {
        this.accesos = accesos;
        this.clientes = clientes;
        this.asignaciones = asignaciones;
        this.comercial = comercial;
        this.hasher = hasher;
        this.sesiones = sesiones;
    }

    /// <summary>
    /// Autorregistro desde Web B2B. Crea la cuenta inactiva con el password que
    /// la persona eligió y deja la solicitud pendiente.
    ///
    /// La respuesta no dice si el comercio declarado existe en el padrón: quien
    /// revisa es el que busca y vincula, así que no hay nada que este endpoint
    /// pueda filtrar.
    /// </summary>
    public async Task<Resultado> RegistrarAsync(
        SolicitudAutorregistro solicitud,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(solicitud.NombreUsuario)
            || string.IsNullOrWhiteSpace(solicitud.Email))
        {
            return Resultado.Error(
                ErroresClientes.DatosInvalidos, "El nombre de usuario y el correo son obligatorios.");
        }

        if (string.IsNullOrWhiteSpace(solicitud.ComercioDeclarado))
        {
            return Resultado.Error(
                ErroresClientes.DatosInvalidos, "Hay que informar el comercio que se representa.");
        }

        if (PoliticaPassword.Describir(solicitud.Password) is { } motivo)
        {
            return Resultado.Error(ErroresClientes.DatosInvalidos, motivo);
        }

        var (estado, _) = await accesos.RegistrarAsync(
            solicitud.NombreUsuario.Trim(),
            solicitud.Email.Trim(),
            hasher.Hash(solicitud.Password),
            Normalizacion.Texto(solicitud.ComercioDeclarado),
            Opcional(solicitud.IdentificacionDeclarada),
            Opcional(solicitud.ContactoDeclarado),
            cancellationToken);

        return estado switch
        {
            AltaCliente.Confirmada => Resultado.Exito(),
            AltaCliente.CodigoDuplicado => Resultado.Error(
                ErroresClientes.CodigoDuplicado,
                "Ya hay una cuenta con ese nombre de usuario o correo."),
            _ => Resultado.Error(
                ErroresClientes.ReferenciaInvalida, "No se pudo registrar la solicitud.")
        };
    }

    public Task<IReadOnlyList<SolicitudAcceso>> ListarSolicitudesAsync(
        EstadoSolicitud? estado,
        CancellationToken cancellationToken = default)
    {
        return accesos.ListarSolicitudesAsync(estado, cancellationToken);
    }

    public async Task<Resultado> AprobarAsync(
        int idSolicitud,
        int idCliente,
        int idUsuarioReviso,
        string? motivo,
        CancellationToken cancellationToken = default)
    {
        if (await clientes.ObtenerAsync(idCliente, cancellationToken) is null)
        {
            return Resultado.Error(ErroresClientes.ReferenciaInvalida, "El cliente no existe.");
        }

        var estado = await accesos.AprobarAsync(
            idSolicitud, idCliente, idUsuarioReviso, motivo, cancellationToken);

        return estado switch
        {
            AltaCliente.Confirmada => Resultado.Exito(),
            AltaCliente.IdentificacionDuplicada => Resultado.Error(
                ErroresClientes.ReferenciaInvalida,
                "Esa cuenta ya está vinculada con otro comercio."),
            AltaCliente.NoEncontrado => Resultado.Error(
                ErroresClientes.NoEncontrado, "La solicitud no existe o ya fue revisada."),
            _ => Resultado.Error(ErroresClientes.ReferenciaInvalida, "No se pudo aprobar la solicitud.")
        };
    }

    public async Task<Resultado> RechazarAsync(
        int idSolicitud,
        int idUsuarioReviso,
        string? motivo,
        CancellationToken cancellationToken = default)
    {
        var estado = await accesos.RechazarAsync(
            idSolicitud, idUsuarioReviso, motivo, cancellationToken);

        return estado == AltaCliente.Confirmada
            ? Resultado.Exito()
            : Resultado.Error(ErroresClientes.NoEncontrado, "La solicitud no existe o ya fue revisada.");
    }

    public Task<IReadOnlyList<VinculoCliente>> ListarVinculosAsync(
        int? idCliente,
        CancellationToken cancellationToken = default)
    {
        return accesos.ListarVinculosAsync(idCliente, cancellationToken);
    }

    /// <summary>
    /// Suspender o revocar corta el acceso comercial y cierra las sesiones de esa
    /// cuenta: dejarlas vivas le daría hasta quince minutos operando sobre datos
    /// que ya no le corresponden.
    /// </summary>
    public async Task<Resultado> CambiarEstadoVinculoAsync(
        int idClienteUsuario,
        EstadoVinculo estado,
        int idUsuarioReviso,
        string? motivo,
        CancellationToken cancellationToken = default)
    {
        var vinculos = await accesos.ListarVinculosAsync(null, cancellationToken);
        var objetivo = vinculos.FirstOrDefault(v => v.IdClienteUsuario == idClienteUsuario);
        if (objetivo is null)
        {
            return Resultado.Error(ErroresClientes.NoEncontrado, "El vínculo no existe.");
        }

        var resultado = await accesos.CambiarEstadoVinculoAsync(
            idClienteUsuario, estado, idUsuarioReviso, motivo, cancellationToken);

        if (resultado != AltaCliente.Confirmada)
        {
            return resultado == AltaCliente.IdentificacionDuplicada
                ? Resultado.Error(
                    ErroresClientes.ReferenciaInvalida,
                    "Esa cuenta ya está vinculada con otro comercio.")
                : Resultado.Error(ErroresClientes.NoEncontrado, "El vínculo ya estaba en ese estado.");
        }

        if (estado != EstadoVinculo.Aprobada)
        {
            await sesiones.RevokeAllForUserAsync(
                objetivo.IdUsuario, estado.ToString().ToLowerInvariant(), cancellationToken);
        }

        return Resultado.Exito();
    }

    /// <summary>
    /// Contexto de una cuenta `CLIENTE`. Devuelve error, no una respuesta vacía,
    /// cuando la cuenta no tiene vínculo aprobado: una respuesta vacía se ve
    /// igual que "todavía no cargaron nada".
    /// </summary>
    public async Task<Resultado<ContextoPortal>> ResolverContextoAsync(
        int idUsuario,
        string nombreUsuario,
        CancellationToken cancellationToken = default)
    {
        var idCliente = await accesos.ResolverClienteAsync(idUsuario, cancellationToken);
        if (idCliente is null)
        {
            return Resultado<ContextoPortal>.Error(
                ErroresClientes.NoEncontrado,
                "La cuenta no tiene un vínculo aprobado con ningún comercio.");
        }

        var cliente = (await clientes.ObtenerAsync(idCliente.Value, cancellationToken))!;
        var sucursales = await asignaciones.ListarSucursalesAsync(idCliente.Value, cancellationToken);

        return Resultado<ContextoPortal>.Exito(new ContextoPortal(
            idUsuario,
            nombreUsuario,
            cliente.IdCliente,
            cliente.Codigo,
            cliente.RazonSocial,
            cliente.Activo,
            sucursales.Where(sucursal => sucursal.Activo).ToArray()));
    }

    /// <summary>
    /// Cartera de un vendedor o un preventista, con las sucursales donde puede
    /// operar para cada cliente. La intersección se calcula por cliente porque
    /// las sucursales habilitadas cambian de uno a otro.
    /// </summary>
    public async Task<IReadOnlyList<ClienteDeCartera>> ResolverCarteraAsync(
        int idUsuario,
        TipoAsignacion tipo,
        CancellationToken cancellationToken = default)
    {
        var cartera = await comercial.ListarCarteraAsync(idUsuario, tipo, null, cancellationToken);
        var resultado = new List<ClienteDeCartera>();

        foreach (var idCliente in cartera)
        {
            var cliente = await clientes.ObtenerAsync(idCliente, cancellationToken);
            if (cliente is null)
            {
                continue;
            }

            resultado.Add(new ClienteDeCartera(
                cliente.IdCliente,
                cliente.Codigo,
                cliente.RazonSocial,
                cliente.NombreComercial,
                await comercial.ResolverSucursalesOperablesAsync(
                    idUsuario, idCliente, cancellationToken)));
        }

        return resultado;
    }

    private static string? Opcional(string? valor)
    {
        return string.IsNullOrWhiteSpace(valor) ? null : Normalizacion.Texto(valor);
    }
}
