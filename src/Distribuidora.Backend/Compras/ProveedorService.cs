using Distribuidora.Backend.Catalogo;

namespace Distribuidora.Backend.Compras;

public sealed record SolicitudProveedor(
    string RazonSocial,
    string? IdentificacionFiscal,
    string? ContactoNombre,
    string? ContactoTelefono,
    string? ContactoEmail);

public sealed class ProveedorService
{
    private readonly IProveedorRepository proveedores;
    private readonly IProductoRepository productos;
    private readonly IPresentacionRepository presentaciones;

    public ProveedorService(
        IProveedorRepository proveedores,
        IProductoRepository productos,
        IPresentacionRepository presentaciones)
    {
        this.proveedores = proveedores;
        this.productos = productos;
        this.presentaciones = presentaciones;
    }

    public Task<IReadOnlyList<Proveedor>> ListarAsync(
        bool soloActivos,
        string? texto,
        CancellationToken cancellationToken = default)
    {
        return proveedores.ListarAsync(soloActivos, texto, cancellationToken);
    }

    public Task<Proveedor?> ObtenerAsync(int idProveedor, CancellationToken cancellationToken = default)
    {
        return proveedores.ObtenerAsync(idProveedor, cancellationToken);
    }

    public async Task<Resultado<Proveedor>> CrearAsync(
        SolicitudProveedor solicitud,
        CancellationToken cancellationToken = default)
    {
        if (Validar(solicitud) is { EsExito: false } invalida)
        {
            return Resultado<Proveedor>.Error(invalida.Codigo!, invalida.Mensaje!);
        }

        var (estado, idProveedor) = await proveedores.CrearAsync(
            Normalizar(0, solicitud, true), cancellationToken);

        return estado == AltaProveedor.Confirmada
            ? Resultado<Proveedor>.Exito((await proveedores.ObtenerAsync(idProveedor!.Value, cancellationToken))!)
            : Resultado<Proveedor>.Error(Codigo(estado), Mensaje(estado));
    }

    public async Task<Resultado<Proveedor>> ActualizarAsync(
        int idProveedor,
        SolicitudProveedor solicitud,
        CancellationToken cancellationToken = default)
    {
        if (Validar(solicitud) is { EsExito: false } invalida)
        {
            return Resultado<Proveedor>.Error(invalida.Codigo!, invalida.Mensaje!);
        }

        var actual = await proveedores.ObtenerAsync(idProveedor, cancellationToken);
        if (actual is null)
        {
            return Resultado<Proveedor>.Error(ErroresCompras.NoEncontrado, "El proveedor no existe.");
        }

        var estado = await proveedores.ActualizarAsync(
            Normalizar(idProveedor, solicitud, actual.Activo), cancellationToken);

        return estado == AltaProveedor.Confirmada
            ? Resultado<Proveedor>.Exito((await proveedores.ObtenerAsync(idProveedor, cancellationToken))!)
            : Resultado<Proveedor>.Error(Codigo(estado), Mensaje(estado));
    }

    /// <summary>
    /// Inactivar conserva el historial: el proveedor sigue apareciendo en sus
    /// órdenes anteriores y solo deja de estar disponible para las nuevas.
    /// </summary>
    public async Task<Resultado> CambiarEstadoAsync(
        int idProveedor,
        bool activo,
        CancellationToken cancellationToken = default)
    {
        var estado = await proveedores.CambiarEstadoAsync(idProveedor, activo, cancellationToken);

        return estado == AltaProveedor.Confirmada
            ? Resultado.Exito()
            : Resultado.Error(Codigo(estado), Mensaje(estado));
    }

    public Task<IReadOnlyList<ProveedorProducto>> ListarCodigosAsync(
        int idProveedor,
        CancellationToken cancellationToken = default)
    {
        return proveedores.ListarCodigosAsync(idProveedor, cancellationToken);
    }

    public async Task<Resultado> AsociarCodigoAsync(
        ProveedorProducto asociacion,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(asociacion.CodigoProveedor))
        {
            return Resultado.Error(
                ErroresCompras.DatosInvalidos,
                "El código del proveedor no puede quedar vacío.");
        }

        if (await proveedores.ObtenerAsync(asociacion.IdProveedor, cancellationToken) is null)
        {
            return Resultado.Error(ErroresCompras.NoEncontrado, "El proveedor no existe.");
        }

        if (await productos.ObtenerAsync(asociacion.IdProducto, cancellationToken) is null)
        {
            return Resultado.Error(ErroresCompras.ReferenciaInvalida, "El producto no existe.");
        }

        if (asociacion.IdPresentacion is { } idPresentacion)
        {
            var presentacion = await presentaciones.ObtenerAsync(idPresentacion, cancellationToken);
            if (presentacion is null || presentacion.IdProducto != asociacion.IdProducto)
            {
                return Resultado.Error(
                    ErroresCompras.ReferenciaInvalida,
                    "La presentación no existe o pertenece a otro producto.");
            }
        }

        var guardado = await proveedores.AsociarCodigoAsync(
            asociacion with { CodigoProveedor = Normalizacion.Codigo(asociacion.CodigoProveedor) },
            cancellationToken);

        return guardado
            ? Resultado.Exito()
            : Resultado.Error(ErroresCompras.ReferenciaInvalida, "La asociación referencia datos inexistentes.");
    }

    private static Resultado Validar(SolicitudProveedor solicitud)
    {
        if (string.IsNullOrWhiteSpace(solicitud.RazonSocial))
        {
            return Resultado.Error(
                ErroresCompras.DatosInvalidos,
                "La razón social o el nombre del proveedor es obligatorio.");
        }

        return Resultado.Exito();
    }

    private static Proveedor Normalizar(int idProveedor, SolicitudProveedor solicitud, bool activo)
    {
        // El código lo asigna el repositorio a partir del identificador interno.
        return new Proveedor(
            idProveedor,
            string.Empty,
            Normalizacion.Texto(solicitud.RazonSocial),
            Opcional(solicitud.IdentificacionFiscal),
            Opcional(solicitud.ContactoNombre),
            Opcional(solicitud.ContactoTelefono),
            Opcional(solicitud.ContactoEmail),
            activo);
    }

    private static string? Opcional(string? valor)
    {
        return string.IsNullOrWhiteSpace(valor) ? null : Normalizacion.Texto(valor);
    }

    private static string Codigo(AltaProveedor estado)
    {
        return estado switch
        {
            AltaProveedor.NoEncontrado => ErroresCompras.NoEncontrado,
            AltaProveedor.IdentificacionDuplicada => ErroresCompras.IdentificacionDuplicada,
            _ => ErroresCompras.CodigoDuplicado
        };
    }

    private static string Mensaje(AltaProveedor estado)
    {
        return estado switch
        {
            AltaProveedor.NoEncontrado => "El proveedor no existe.",
            AltaProveedor.IdentificacionDuplicada =>
                "Otro proveedor activo ya tiene esa identificación fiscal.",
            _ => "El código interno del proveedor ya está en uso."
        };
    }
}
