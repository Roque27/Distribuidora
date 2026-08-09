using Distribuidora.Backend.Catalogo;
using Distribuidora.Backend.Precios;

namespace Distribuidora.Backend.Clientes;

/// <summary>
/// Padrón de clientes comerciales y su configuración comercial.
///
/// Un cliente comercial no es un usuario del sistema: las cuentas de portal que
/// lo representan son otra cosa y llegan en la segunda entrega de US015.
/// </summary>
public sealed class ClienteService
{
    private readonly IClienteRepository clientes;
    private readonly IListaPreciosRepository listas;

    public ClienteService(IClienteRepository clientes, IListaPreciosRepository listas)
    {
        this.clientes = clientes;
        this.listas = listas;
    }

    public Task<Pagina<ClienteDeGrilla>> BuscarAsync(
        FiltroClientes filtro,
        CancellationToken cancellationToken = default)
    {
        return clientes.BuscarAsync(filtro, cancellationToken);
    }

    public Task<Cliente?> ObtenerAsync(int idCliente, CancellationToken cancellationToken = default)
    {
        return clientes.ObtenerAsync(idCliente, cancellationToken);
    }

    public async Task<Resultado<Cliente>> CrearAsync(
        SolicitudCliente solicitud,
        int idUsuario,
        CancellationToken cancellationToken = default)
    {
        var validacion = await ValidarAsync(solicitud, null, cancellationToken);
        if (!validacion.EsExito)
        {
            return Resultado<Cliente>.Error(validacion.Codigo!, validacion.Mensaje!);
        }

        var (estado, idCliente) = await clientes.CrearAsync(
            Normalizar(0, solicitud), solicitud.IdSucursalPrincipal, idUsuario, cancellationToken);

        return estado == AltaCliente.Confirmada
            ? Resultado<Cliente>.Exito((await clientes.ObtenerAsync(idCliente!.Value, cancellationToken))!)
            : Resultado<Cliente>.Error(Codigo(estado), Mensaje(estado));
    }

    public async Task<Resultado<Cliente>> ActualizarAsync(
        int idCliente,
        SolicitudCliente solicitud,
        CancellationToken cancellationToken = default)
    {
        var actual = await clientes.ObtenerAsync(idCliente, cancellationToken);
        if (actual is null)
        {
            return Resultado<Cliente>.Error(ErroresClientes.NoEncontrado, "El cliente no existe.");
        }

        var validacion = await ValidarAsync(solicitud, idCliente, cancellationToken);
        if (!validacion.EsExito)
        {
            return Resultado<Cliente>.Error(validacion.Codigo!, validacion.Mensaje!);
        }

        var estado = await clientes.ActualizarAsync(
            Normalizar(idCliente, solicitud) with { Codigo = actual.Codigo }, cancellationToken);

        return estado == AltaCliente.Confirmada
            ? Resultado<Cliente>.Exito((await clientes.ObtenerAsync(idCliente, cancellationToken))!)
            : Resultado<Cliente>.Error(Codigo(estado), Mensaje(estado));
    }

    /// <summary>
    /// Inactivar impide originar pedidos nuevos. Contactos, domicilios e
    /// historial siguen consultables: la baja es lógica y no borra nada.
    /// </summary>
    public async Task<Resultado> CambiarEstadoAsync(
        int idCliente,
        bool activo,
        CancellationToken cancellationToken = default)
    {
        var estado = await clientes.CambiarEstadoAsync(idCliente, activo, cancellationToken);

        return estado == AltaCliente.Confirmada
            ? Resultado.Exito()
            : Resultado.Error(Codigo(estado), Mensaje(estado));
    }

    public Task<IReadOnlyList<ContactoCliente>> ListarContactosAsync(
        int idCliente,
        CancellationToken cancellationToken = default)
    {
        return clientes.ListarContactosAsync(idCliente, cancellationToken);
    }

    public async Task<Resultado<ContactoCliente>> GuardarContactoAsync(
        int idCliente,
        int idContacto,
        SolicitudContacto solicitud,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(solicitud.Nombre))
        {
            return Resultado<ContactoCliente>.Error(
                ErroresClientes.DatosInvalidos, "El nombre del contacto es obligatorio.");
        }

        if (await clientes.ObtenerAsync(idCliente, cancellationToken) is null)
        {
            return Resultado<ContactoCliente>.Error(ErroresClientes.NoEncontrado, "El cliente no existe.");
        }

        var (estado, identificador) = await clientes.GuardarContactoAsync(
            new ContactoCliente(
                idContacto,
                idCliente,
                Normalizacion.Texto(solicitud.Nombre),
                Opcional(solicitud.Funcion),
                Opcional(solicitud.Telefono),
                Opcional(solicitud.Email),
                solicitud.EsPredeterminado,
                true),
            cancellationToken);

        if (estado != AltaCliente.Confirmada)
        {
            return Resultado<ContactoCliente>.Error(Codigo(estado), Mensaje(estado));
        }

        var contactos = await clientes.ListarContactosAsync(idCliente, cancellationToken);
        return Resultado<ContactoCliente>.Exito(
            contactos.Single(contacto => contacto.IdContacto == identificador!.Value));
    }

    public async Task<Resultado> CambiarEstadoContactoAsync(
        int idContacto,
        bool activo,
        CancellationToken cancellationToken = default)
    {
        var estado = await clientes.CambiarEstadoContactoAsync(idContacto, activo, cancellationToken);

        return estado == AltaCliente.Confirmada
            ? Resultado.Exito()
            : Resultado.Error(ErroresClientes.NoEncontrado, "El contacto no existe.");
    }

    public Task<IReadOnlyList<DomicilioCliente>> ListarDomiciliosAsync(
        int idCliente,
        CancellationToken cancellationToken = default)
    {
        return clientes.ListarDomiciliosAsync(idCliente, cancellationToken);
    }

    public async Task<Resultado<DomicilioCliente>> GuardarDomicilioAsync(
        int idCliente,
        int idDomicilio,
        SolicitudDomicilio solicitud,
        CancellationToken cancellationToken = default)
    {
        if (Validar(solicitud) is { EsExito: false } invalido)
        {
            return Resultado<DomicilioCliente>.Error(invalido.Codigo!, invalido.Mensaje!);
        }

        if (await clientes.ObtenerAsync(idCliente, cancellationToken) is null)
        {
            return Resultado<DomicilioCliente>.Error(ErroresClientes.NoEncontrado, "El cliente no existe.");
        }

        var (estado, identificador) = await clientes.GuardarDomicilioAsync(
            new DomicilioCliente(
                idDomicilio,
                idCliente,
                Normalizacion.Texto(solicitud.Calle),
                Opcional(solicitud.Numero),
                Opcional(solicitud.Piso),
                Opcional(solicitud.Departamento),
                Normalizacion.Texto(solicitud.Localidad),
                Opcional(solicitud.Provincia),
                Opcional(solicitud.CodigoPostal),
                Opcional(solicitud.Referencia),
                solicitud.EsComercial,
                solicitud.EsFacturacion,
                solicitud.EsEntrega,
                solicitud.EsEntregaPredeterminado,
                true),
            cancellationToken);

        if (estado != AltaCliente.Confirmada)
        {
            return Resultado<DomicilioCliente>.Error(Codigo(estado), Mensaje(estado));
        }

        var domicilios = await clientes.ListarDomiciliosAsync(idCliente, cancellationToken);
        return Resultado<DomicilioCliente>.Exito(
            domicilios.Single(domicilio => domicilio.IdDomicilio == identificador!.Value));
    }

    public async Task<Resultado> CambiarEstadoDomicilioAsync(
        int idDomicilio,
        bool activo,
        CancellationToken cancellationToken = default)
    {
        var estado = await clientes.CambiarEstadoDomicilioAsync(idDomicilio, activo, cancellationToken);

        return estado == AltaCliente.Confirmada
            ? Resultado.Exito()
            : Resultado.Error(ErroresClientes.NoEncontrado, "El domicilio no existe.");
    }

    /// <summary>
    /// Comprueba que el código sea propio, la lista exista y esté activa, la
    /// sucursal principal se pueda usar, y que la identificación no la tenga
    /// otro cliente activo. El duplicado lo rechaza igual el motor; acá se
    /// valida para poder decir contra qué cliente chocó, que es lo que la
    /// historia pide.
    /// </summary>
    private async Task<Resultado> ValidarAsync(
        SolicitudCliente solicitud,
        int? idClienteActual,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(solicitud.Codigo))
        {
            return Resultado.Error(ErroresClientes.DatosInvalidos, "El código del cliente es obligatorio.");
        }

        if (string.IsNullOrWhiteSpace(solicitud.RazonSocial))
        {
            return Resultado.Error(
                ErroresClientes.DatosInvalidos, "La razón social o el nombre es obligatorio.");
        }

        var tieneTipo = !string.IsNullOrWhiteSpace(solicitud.TipoIdentificacion);
        var tieneNumero = !string.IsNullOrWhiteSpace(solicitud.NumeroIdentificacion);
        if (tieneTipo != tieneNumero)
        {
            return Resultado.Error(
                ErroresClientes.DatosInvalidos,
                "El tipo y el número de identificación se informan juntos o no se informan.");
        }

        var lista = await listas.ObtenerAsync(solicitud.IdLista, cancellationToken);
        if (lista is null)
        {
            return Resultado.Error(ErroresClientes.ReferenciaInvalida, "La lista de precios no existe.");
        }

        if (!lista.Activo)
        {
            return Resultado.Error(
                ErroresClientes.ReferenciaInvalida,
                "La lista de precios está inactiva: el cliente no podría cotizar.");
        }

        if (tieneNumero)
        {
            var existente = await clientes.BuscarPorIdentificacionAsync(
                solicitud.TipoIdentificacion!, solicitud.NumeroIdentificacion!, cancellationToken);

            if (existente is not null && existente.IdCliente != idClienteActual)
            {
                return Resultado.Error(
                    ErroresClientes.IdentificacionDuplicada,
                    $"Esa identificación ya la tiene {existente.RazonSocial} ({existente.Codigo}).");
            }
        }

        return Resultado.Exito();
    }

    private static Resultado Validar(SolicitudDomicilio solicitud)
    {
        if (string.IsNullOrWhiteSpace(solicitud.Calle) || string.IsNullOrWhiteSpace(solicitud.Localidad))
        {
            return Resultado.Error(
                ErroresClientes.DatosInvalidos, "La calle y la localidad son obligatorias.");
        }

        if (!solicitud.EsComercial && !solicitud.EsFacturacion && !solicitud.EsEntrega)
        {
            return Resultado.Error(
                ErroresClientes.DatosInvalidos,
                "El domicilio tiene que ser comercial, de facturación o de entrega.");
        }

        if (solicitud.EsEntregaPredeterminado && !solicitud.EsEntrega)
        {
            return Resultado.Error(
                ErroresClientes.DatosInvalidos,
                "Un domicilio predeterminado de entrega tiene que ser de entrega.");
        }

        return Resultado.Exito();
    }

    private static Cliente Normalizar(int idCliente, SolicitudCliente solicitud)
    {
        return new Cliente(
            idCliente,
            Normalizacion.Codigo(solicitud.Codigo),
            Normalizacion.Texto(solicitud.RazonSocial),
            Opcional(solicitud.NombreComercial),
            Opcional(solicitud.TipoIdentificacion)?.ToUpperInvariant(),
            Opcional(solicitud.NumeroIdentificacion),
            null,
            solicitud.IdLista,
            true,
            DateTimeOffset.UtcNow);
    }

    private static string? Opcional(string? valor)
    {
        return string.IsNullOrWhiteSpace(valor) ? null : Normalizacion.Texto(valor);
    }

    internal static string Codigo(AltaCliente estado)
    {
        return estado switch
        {
            AltaCliente.NoEncontrado => ErroresClientes.NoEncontrado,
            AltaCliente.CodigoDuplicado => ErroresClientes.CodigoDuplicado,
            AltaCliente.IdentificacionDuplicada => ErroresClientes.IdentificacionDuplicada,
            AltaCliente.VigenciaSolapada => ErroresClientes.VigenciaSolapada,
            _ => ErroresClientes.ReferenciaInvalida
        };
    }

    internal static string Mensaje(AltaCliente estado)
    {
        return estado switch
        {
            AltaCliente.NoEncontrado => "El registro no existe o su estado no admite la operación.",
            AltaCliente.CodigoDuplicado => "Ya hay un cliente con ese código.",
            AltaCliente.IdentificacionDuplicada =>
                "Otro cliente activo ya tiene esa identificación fiscal.",
            AltaCliente.VigenciaSolapada =>
                "Ya hay una asignación con una vigencia que se superpone con la informada.",
            _ => "La operación referencia datos inexistentes."
        };
    }
}
