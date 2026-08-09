using Distribuidora.Backend.Clientes;
using Distribuidora.Backend.Identity.Administracion;
using Distribuidora.Backend.Inventario;
using Distribuidora.Backend.Precios;
using Npgsql;
using Xunit;

namespace Distribuidora.Backend.Tests;

/// <summary>
/// Padrón de clientes contra PostgreSQL real. Lo que importa vive en el motor:
/// la identificación normalizada es una columna generada, los predeterminados
/// son índices únicos parciales y la asignación comercial usa restricciones de
/// exclusión. Probarlo con dobles no probaría ninguna de las tres.
/// </summary>
public sealed class ClientesIntegracionTests : IAsyncLifetime
{
    private const string VariableConexion = "DISTRIBUIDORA_TEST_CONNECTION";

    private static readonly DateTimeOffset Origen = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly string prefijo = $"CL{Guid.NewGuid():N}"[..10].ToUpperInvariant();
    private NpgsqlDataSource? dataSource;

    private ClienteService clientes = null!;
    private AsignacionComercialService comercial = null!;
    private NpgsqlAsignacionComercialRepository asignaciones = null!;

    private int idUsuario;
    private int idVendedor;
    private int idPreventista;
    private int idSucursal;
    private int idSucursalAjena;
    private int idLista;
    private int idListaInactiva;

    private bool HayBase => dataSource is not null;

    public async Task InitializeAsync()
    {
        var cadena = Environment.GetEnvironmentVariable(VariableConexion);
        if (string.IsNullOrWhiteSpace(cadena))
        {
            return;
        }

        dataSource = NpgsqlDataSource.Create(cadena);

        var repositorio = new NpgsqlClienteRepository(dataSource);
        asignaciones = new NpgsqlAsignacionComercialRepository(dataSource);
        var listas = new NpgsqlListaPreciosRepository(dataSource);
        var usuarios = new NpgsqlUsuarioAdministracionRepository(dataSource);
        var administracion = new NpgsqlAdministracionRepository(dataSource);

        clientes = new ClienteService(repositorio, listas);
        comercial = new AsignacionComercialService(asignaciones, repositorio, usuarios, administracion);

        // ADMINISTRACION y no ADMINISTRADOR: acá solo hace falta un ejecutor
        // para la auditoría, y crear administradores desde varias clases de
        // prueba interfiere con la de US020 que cuenta cuántos quedan activos.
        idUsuario = await CrearUsuarioAsync("ADM", "ADMINISTRACION");
        idVendedor = await CrearUsuarioAsync("VEN", "VENDEDOR");
        idPreventista = await CrearUsuarioAsync("PRE", "PREVENTISTA");

        idSucursal = await EscalarAsync<int>(
            $"INSERT INTO sucursal (codigo, nombre) VALUES ('{prefijo}S1', 'Sucursal cliente') RETURNING id_sucursal;");
        idSucursalAjena = await EscalarAsync<int>(
            $"INSERT INTO sucursal (codigo, nombre) VALUES ('{prefijo}S2', 'Sucursal ajena') RETURNING id_sucursal;");

        idLista = await EscalarAsync<int>(
            $"INSERT INTO lista_precios (codigo, nombre, activo) VALUES ('{prefijo}L1', 'Lista', TRUE) RETURNING id_lista;");
        idListaInactiva = await EscalarAsync<int>(
            $"INSERT INTO lista_precios (codigo, nombre, activo) VALUES ('{prefijo}L2', 'Vieja', FALSE) RETURNING id_lista;");
    }

    public async Task DisposeAsync()
    {
        if (dataSource is null)
        {
            return;
        }

        await EjecutarAsync($"""
            DELETE FROM cliente_preventista WHERE id_cliente IN (
                SELECT id_cliente FROM cliente WHERE codigo LIKE '{prefijo}%');
            DELETE FROM cliente_vendedor WHERE id_cliente IN (
                SELECT id_cliente FROM cliente WHERE codigo LIKE '{prefijo}%');
            DELETE FROM cliente_sucursal WHERE id_cliente IN (
                SELECT id_cliente FROM cliente WHERE codigo LIKE '{prefijo}%');
            DELETE FROM domicilio_cliente WHERE id_cliente IN (
                SELECT id_cliente FROM cliente WHERE codigo LIKE '{prefijo}%');
            DELETE FROM contacto_cliente WHERE id_cliente IN (
                SELECT id_cliente FROM cliente WHERE codigo LIKE '{prefijo}%');
            DELETE FROM cliente WHERE codigo LIKE '{prefijo}%';
            DELETE FROM lista_precios WHERE codigo LIKE '{prefijo}%';
            DELETE FROM usuario_sucursal WHERE id_sucursal IN (
                SELECT id_sucursal FROM sucursal WHERE codigo LIKE '{prefijo}%');
            DELETE FROM sucursal WHERE codigo LIKE '{prefijo}%';
            DELETE FROM evento_usuario WHERE id_usuario IN (
                SELECT id_usuario FROM usuarios WHERE nombre_usuario LIKE '{prefijo}%');
            DELETE FROM usuarios WHERE nombre_usuario LIKE '{prefijo}%';
            """);

        await dataSource.DisposeAsync();
    }

    // ------------------------------------------------------------ identificación

    [Fact]
    public async Task LaIdentificacionSeComparaNormalizadaAunqueSeEscribaDistinto()
    {
        if (!HayBase)
        {
            return;
        }

        var primero = await clientes.CrearAsync(Solicitud("C1", "20-12345678-9"), idUsuario);
        Assert.True(primero.EsExito, primero.Mensaje);
        Assert.Equal("20123456789", primero.Valor!.NumeroNormalizado);

        var duplicado = await clientes.CrearAsync(Solicitud("C2", "20.12345678/9"), idUsuario);

        Assert.Equal(ErroresClientes.IdentificacionDuplicada, duplicado.Codigo);

        // La historia pide que el duplicado permita localizar el registro
        // existente: sin el nombre, quien carga ve un error y no sabe contra qué
        // chocó.
        Assert.Contains(primero.Valor.RazonSocial, duplicado.Mensaje!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnClienteInactivoLiberaSuIdentificacion()
    {
        if (!HayBase)
        {
            return;
        }

        var primero = await clientes.CrearAsync(Solicitud("C1", "30-99999999-1"), idUsuario);
        Assert.True((await clientes.CambiarEstadoAsync(primero.Valor!.IdCliente, false)).EsExito);

        var sucesor = await clientes.CrearAsync(Solicitud("C2", "30999999991"), idUsuario);
        Assert.True(sucesor.EsExito, sucesor.Mensaje);

        // Reactivar al primero chocaría contra el sucesor, y lo rechaza el motor.
        var reactivacion = await clientes.CambiarEstadoAsync(primero.Valor.IdCliente, true);
        Assert.Equal(ErroresClientes.IdentificacionDuplicada, reactivacion.Codigo);
    }

    [Fact]
    public async Task UnClienteSinIdentificacionFiscalSeAdmite()
    {
        if (!HayBase)
        {
            return;
        }

        var creado = await clientes.CrearAsync(Solicitud("C1", null), idUsuario);

        Assert.True(creado.EsExito, creado.Mensaje);
        Assert.Null(creado.Valor!.NumeroNormalizado);
    }

    [Fact]
    public async Task ElTipoYElNumeroDeIdentificacionViajanJuntos()
    {
        if (!HayBase)
        {
            return;
        }

        var invalido = await clientes.CrearAsync(
            Solicitud("C1", null) with { TipoIdentificacion = "CUIT" }, idUsuario);

        Assert.Equal(ErroresClientes.DatosInvalidos, invalido.Codigo);
    }

    [Fact]
    public async Task NoSeAsignaUnaListaInactiva()
    {
        if (!HayBase)
        {
            return;
        }

        var invalido = await clientes.CrearAsync(
            Solicitud("C1", null) with { IdLista = idListaInactiva }, idUsuario);

        Assert.Equal(ErroresClientes.ReferenciaInvalida, invalido.Codigo);
    }

    // ------------------------------------------------------------ sucursales

    [Fact]
    public async Task LaSucursalPrincipalQuedaHabilitadaSinUnSegundoPaso()
    {
        if (!HayBase)
        {
            return;
        }

        var creado = await clientes.CrearAsync(Solicitud("C1", null), idUsuario);
        var sucursales = await comercial.ListarSucursalesAsync(creado.Valor!.IdCliente);

        var principal = Assert.Single(sucursales);
        Assert.True(principal.EsPrincipal);
        Assert.True(principal.Activo);
        Assert.Equal(idSucursal, principal.IdSucursal);
    }

    [Fact]
    public async Task CambiarLaPrincipalRetiraLaMarcaDeLaAnterior()
    {
        if (!HayBase)
        {
            return;
        }

        var creado = await clientes.CrearAsync(Solicitud("C1", null), idUsuario);
        var id = creado.Valor!.IdCliente;

        Assert.True((await comercial.HabilitarSucursalAsync(id, idSucursalAjena, true, idUsuario)).EsExito);

        var sucursales = await comercial.ListarSucursalesAsync(id);
        Assert.Equal(idSucursalAjena, sucursales.Single(s => s.EsPrincipal).IdSucursal);
        Assert.Equal(2, sucursales.Count(s => s.Activo));
    }

    [Fact]
    public async Task LaPrincipalNoSePuedeRevocarYLasDemasSi()
    {
        if (!HayBase)
        {
            return;
        }

        var creado = await clientes.CrearAsync(Solicitud("C1", null), idUsuario);
        var id = creado.Valor!.IdCliente;
        Assert.True((await comercial.HabilitarSucursalAsync(id, idSucursalAjena, false, idUsuario)).EsExito);

        var principal = await comercial.RevocarSucursalAsync(id, idSucursal);
        var otra = await comercial.RevocarSucursalAsync(id, idSucursalAjena);

        Assert.Equal(ErroresClientes.SucursalNoHabilitada, principal.Codigo);
        Assert.True(otra.EsExito, otra.Mensaje);

        // Revocar no borra la fila: se conserva desde cuándo estuvo habilitada.
        var sucursales = await comercial.ListarSucursalesAsync(id);
        Assert.Equal(2, sucursales.Count);
        Assert.False(sucursales.Single(s => s.IdSucursal == idSucursalAjena).Activo);
    }

    // ------------------------------------------------------------ contactos y domicilios

    [Fact]
    public async Task SoloHayUnContactoPredeterminadoPorFuncion()
    {
        if (!HayBase)
        {
            return;
        }

        var id = (await clientes.CrearAsync(Solicitud("C1", null), idUsuario)).Valor!.IdCliente;

        await clientes.GuardarContactoAsync(id, 0, new SolicitudContacto("Ana", "Compras", null, null, true));
        await clientes.GuardarContactoAsync(id, 0, new SolicitudContacto("Beto", "Pagos", null, null, true));
        // La misma función escrita distinto sigue siendo la misma función.
        await clientes.GuardarContactoAsync(id, 0, new SolicitudContacto("Caro", "compras", null, null, true));

        var contactos = await clientes.ListarContactosAsync(id);

        Assert.Equal(3, contactos.Count);
        Assert.Equal("Caro", contactos.Single(c => c.EsPredeterminado && c.Funcion == "compras").Nombre);
        Assert.False(contactos.Single(c => c.Nombre == "Ana").EsPredeterminado);
        Assert.True(contactos.Single(c => c.Nombre == "Beto").EsPredeterminado);
    }

    [Fact]
    public async Task InactivarElContactoPredeterminadoLeRetiraLaMarca()
    {
        if (!HayBase)
        {
            return;
        }

        var id = (await clientes.CrearAsync(Solicitud("C1", null), idUsuario)).Valor!.IdCliente;
        var contacto = await clientes.GuardarContactoAsync(
            id, 0, new SolicitudContacto("Ana", "Compras", null, null, true));

        Assert.True((await clientes.CambiarEstadoContactoAsync(contacto.Valor!.IdContacto, false)).EsExito);

        // Otro puede tomar la marca sin chocar contra el que quedó inactivo.
        var reemplazo = await clientes.GuardarContactoAsync(
            id, 0, new SolicitudContacto("Beto", "Compras", null, null, true));

        Assert.True(reemplazo.EsExito, reemplazo.Mensaje);
    }

    [Fact]
    public async Task UnDomicilioNecesitaAlMenosUnaClasificacion()
    {
        if (!HayBase)
        {
            return;
        }

        var id = (await clientes.CrearAsync(Solicitud("C1", null), idUsuario)).Valor!.IdCliente;

        var invalido = await clientes.GuardarDomicilioAsync(id, 0, Domicilio() with
        {
            EsComercial = false,
            EsFacturacion = false,
            EsEntrega = false,
            EsEntregaPredeterminado = false
        });

        Assert.Equal(ErroresClientes.DatosInvalidos, invalido.Codigo);
    }

    [Fact]
    public async Task SoloHayUnDomicilioDeEntregaPredeterminado()
    {
        if (!HayBase)
        {
            return;
        }

        var id = (await clientes.CrearAsync(Solicitud("C1", null), idUsuario)).Valor!.IdCliente;

        await clientes.GuardarDomicilioAsync(id, 0, Domicilio());
        var segundo = await clientes.GuardarDomicilioAsync(id, 0, Domicilio() with { Calle = "Otra" });

        Assert.True(segundo.EsExito, segundo.Mensaje);

        var domicilios = await clientes.ListarDomiciliosAsync(id);
        Assert.Single(domicilios, d => d.EsEntregaPredeterminado);
        Assert.Equal("Otra", domicilios.Single(d => d.EsEntregaPredeterminado).Calle);
    }

    // ------------------------------------------------------------ asignación comercial

    [Fact]
    public async Task VendedorYPreventistaCoexistenSobreElMismoCliente()
    {
        if (!HayBase)
        {
            return;
        }

        var id = (await clientes.CrearAsync(Solicitud("C1", null), idUsuario)).Valor!.IdCliente;

        var vendedor = await comercial.AsignarAsync(
            id, TipoAsignacion.Vendedor, new SolicitudAsignacion(idVendedor, Origen, null), idUsuario);
        var preventista = await comercial.AsignarAsync(
            id, TipoAsignacion.Preventista, new SolicitudAsignacion(idPreventista, Origen, null), idUsuario);

        Assert.True(vendedor.EsExito, vendedor.Mensaje);
        Assert.True(preventista.EsExito, preventista.Mensaje);
    }

    [Fact]
    public async Task ElRolTieneQueCorresponderConElTipoDeAsignacion()
    {
        if (!HayBase)
        {
            return;
        }

        var id = (await clientes.CrearAsync(Solicitud("C1", null), idUsuario)).Valor!.IdCliente;

        var cruzado = await comercial.AsignarAsync(
            id, TipoAsignacion.Vendedor, new SolicitudAsignacion(idPreventista, Origen, null), idUsuario);

        Assert.Equal(ErroresClientes.RolInvalido, cruzado.Codigo);
    }

    [Fact]
    public async Task ReasignarCierraLaAnteriorYConservaSuTramo()
    {
        if (!HayBase)
        {
            return;
        }

        var id = (await clientes.CrearAsync(Solicitud("C1", null), idUsuario)).Valor!.IdCliente;
        var otroVendedor = await CrearUsuarioAsync("VE2", "VENDEDOR");
        var relevo = Origen.AddMonths(6);

        Assert.True((await comercial.AsignarAsync(
            id, TipoAsignacion.Vendedor, new SolicitudAsignacion(idVendedor, Origen, null), idUsuario)).EsExito);
        Assert.True((await comercial.AsignarAsync(
            id, TipoAsignacion.Vendedor, new SolicitudAsignacion(otroVendedor, relevo, null), idUsuario)).EsExito);

        var historico = await comercial.ListarAsignacionesAsync(id, TipoAsignacion.Vendedor);

        Assert.Equal(2, historico.Count);
        Assert.Equal(relevo, historico.Single(a => a.IdUsuario == idVendedor).Vigencia.Hasta);
        Assert.Null(historico.Single(a => a.IdUsuario == otroVendedor).Vigencia.Hasta);
    }

    [Fact]
    public async Task DosAsignacionesConcurrentesDelMismoTipoDejanEntrarUnaSola()
    {
        if (!HayBase)
        {
            return;
        }

        var id = (await clientes.CrearAsync(Solicitud("C1", null), idUsuario)).Valor!.IdCliente;
        var otroVendedor = await CrearUsuarioAsync("VE2", "VENDEDOR");

        // Las dos salen al mismo tiempo contra el mismo cliente. La restricción
        // de exclusión de V016 es lo único que las separa: validar contra el
        // estado previo dejaría entrar las dos.
        var resultados = await Task.WhenAll(
            asignaciones.AsignarAsync(TipoAsignacion.Vendedor, Asignacion(id, idVendedor)),
            asignaciones.AsignarAsync(TipoAsignacion.Vendedor, Asignacion(id, otroVendedor)));

        Assert.Equal(1, resultados.Count(r => r.Estado == AltaCliente.Confirmada));
        Assert.Equal(1, resultados.Count(r => r.Estado == AltaCliente.VigenciaSolapada));
    }

    [Fact]
    public async Task UnVendedorInactivoQuedaSenaladoParaReasignar()
    {
        if (!HayBase)
        {
            return;
        }

        var id = (await clientes.CrearAsync(Solicitud("C1", null), idUsuario)).Valor!.IdCliente;
        await comercial.AsignarAsync(
            id,
            TipoAsignacion.Vendedor,
            new SolicitudAsignacion(idVendedor, DateTimeOffset.UtcNow.AddDays(-1), null),
            idUsuario);

        await EjecutarAsync($"UPDATE usuarios SET activo = FALSE WHERE id_usuario = {idVendedor};");

        var pagina = await clientes.BuscarAsync(new FiltroClientes(prefijo, null, null, null, 1, 25));
        var fila = pagina.Elementos.Single(c => c.Cliente.IdCliente == id);

        // El cliente conserva la referencia histórica: la asignación sigue ahí y
        // la grilla la muestra marcada.
        Assert.NotNull(fila.Vendedor);
        Assert.True(fila.VendedorInactivo);
    }

    // ------------------------------------------------------------ alcance

    [Fact]
    public async Task LasSucursalesOperablesSonLaInterseccionConElAlcanceDelUsuario()
    {
        if (!HayBase)
        {
            return;
        }

        var id = (await clientes.CrearAsync(Solicitud("C1", null), idUsuario)).Valor!.IdCliente;
        Assert.True((await comercial.HabilitarSucursalAsync(id, idSucursalAjena, false, idUsuario)).EsExito);

        // El vendedor solo alcanza una de las dos sucursales habilitadas.
        await EjecutarAsync($"""
            INSERT INTO usuario_sucursal (id_usuario, id_sucursal, es_predeterminada)
            VALUES ({idVendedor}, {idSucursal}, TRUE);
            """);

        var operables = await comercial.ResolverSucursalesOperablesAsync(idVendedor, id);

        Assert.Equal(idSucursal, Assert.Single(operables).IdSucursal);
    }

    [Fact]
    public async Task SinInterseccionLaListaViaVaciaYQuienLaConsumeLaRechaza()
    {
        if (!HayBase)
        {
            return;
        }

        var id = (await clientes.CrearAsync(Solicitud("C1", null), idUsuario)).Valor!.IdCliente;

        // El vendedor opera en una sucursal que el cliente no tiene habilitada.
        await EjecutarAsync($"""
            INSERT INTO usuario_sucursal (id_usuario, id_sucursal, es_predeterminada)
            VALUES ({idVendedor}, {idSucursalAjena}, TRUE);
            """);

        Assert.Empty(await comercial.ResolverSucursalesOperablesAsync(idVendedor, id));
    }

    [Fact]
    public async Task LaCarteraNoIncluyeClientesInactivos()
    {
        if (!HayBase)
        {
            return;
        }

        var activo = (await clientes.CrearAsync(Solicitud("C1", null), idUsuario)).Valor!.IdCliente;
        var inactivo = (await clientes.CrearAsync(Solicitud("C2", null), idUsuario)).Valor!.IdCliente;

        foreach (var id in new[] { activo, inactivo })
        {
            Assert.True((await comercial.AsignarAsync(
                id,
                TipoAsignacion.Preventista,
                new SolicitudAsignacion(idPreventista, DateTimeOffset.UtcNow.AddDays(-1), null),
                idUsuario)).EsExito);
        }

        Assert.True((await clientes.CambiarEstadoAsync(inactivo, false)).EsExito);

        var cartera = await comercial.ListarCarteraAsync(idPreventista, TipoAsignacion.Preventista);

        Assert.Equal(activo, Assert.Single(cartera));
    }

    // ------------------------------------------------------------ auxiliares

    private SolicitudCliente Solicitud(string sufijo, string? identificacion)
    {
        return new SolicitudCliente(
            $"{prefijo}{sufijo}",
            $"Comercio {prefijo}{sufijo}",
            null,
            identificacion is null ? null : "CUIT",
            identificacion,
            idLista,
            idSucursal);
    }

    private static SolicitudDomicilio Domicilio()
    {
        return new SolicitudDomicilio(
            "Av. Siempreviva", "742", null, null, "Springfield", null, null, null,
            true, false, true, true);
    }

    private AsignacionComercial Asignacion(int idCliente, int idUsuarioAsignado)
    {
        return new AsignacionComercial(
            0, idCliente, idUsuarioAsignado, string.Empty, true,
            new Vigencia(Origen, null), idUsuario, DateTimeOffset.UtcNow);
    }

    private async Task<int> CrearUsuarioAsync(string sufijo, string codigoRol)
    {
        return await EscalarAsync<int>($"""
            INSERT INTO usuarios (id_rol, email, nombre_usuario, password_hash)
            SELECT r.id_rol, '{prefijo.ToLowerInvariant()}{sufijo.ToLowerInvariant()}@prueba.local',
                   '{prefijo}{sufijo}', NULL
            FROM roles r WHERE r.codigo = '{codigoRol}'
            RETURNING id_usuario;
            """);
    }

    private async Task<T> EscalarAsync<T>(string sql)
    {
        await using var comando = dataSource!.CreateCommand(sql);
        return (T)(await comando.ExecuteScalarAsync())!;
    }

    private async Task EjecutarAsync(string sql)
    {
        await using var comando = dataSource!.CreateCommand(sql);
        await comando.ExecuteNonQueryAsync();
    }
}
