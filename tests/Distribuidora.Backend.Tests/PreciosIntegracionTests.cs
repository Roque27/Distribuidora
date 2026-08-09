using System.Globalization;
using Distribuidora.Backend.Catalogo;
using Distribuidora.Backend.Precios;
using Npgsql;
using Xunit;

namespace Distribuidora.Backend.Tests;

/// <summary>
/// Precios contra PostgreSQL real. Las reglas que importan viven en el motor
/// —la prohibición de vigencias solapadas y la clave foránea compuesta de
/// presentación— así que probarlas con dobles no probaría nada.
///
/// Cada prueba arma su propio padrón con un prefijo propio y lo borra al
/// terminar, igual que las de compras e inventario.
/// </summary>
public sealed class PreciosIntegracionTests : IAsyncLifetime
{
    private const string VariableConexion = "DISTRIBUIDORA_TEST_CONNECTION";

    private static readonly DateTimeOffset Origen = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly string prefijo = $"PR{Guid.NewGuid():N}"[..10].ToUpperInvariant();
    private NpgsqlDataSource? dataSource;

    private NpgsqlPrecioRepository precios = null!;
    private NpgsqlListaPreciosRepository listas = null!;
    private NpgsqlActualizacionMasivaRepository masivas = null!;
    private PrecioService servicio = null!;
    private CotizacionService cotizaciones = null!;
    private ActualizacionMasivaService actualizaciones = null!;

    private int idUsuario;
    private int idSucursal;
    private int idSucursalAjena;
    private int idLista;

    private int idProductoSimple;
    private int idUnidad;
    private int idBlister;
    private int idCaja;

    private int idProductoGranel;
    private int idBolsa20;

    private bool HayBase => dataSource is not null;

    public async Task InitializeAsync()
    {
        var cadena = Environment.GetEnvironmentVariable(VariableConexion);
        if (string.IsNullOrWhiteSpace(cadena))
        {
            return;
        }

        dataSource = NpgsqlDataSource.Create(cadena);

        precios = new NpgsqlPrecioRepository(dataSource);
        listas = new NpgsqlListaPreciosRepository(dataSource);
        masivas = new NpgsqlActualizacionMasivaRepository(dataSource);

        var productos = new NpgsqlProductoRepository(dataSource);
        var presentaciones = new NpgsqlPresentacionRepository(dataSource);
        var unidades = new NpgsqlUnidadRepository(dataSource);

        servicio = new PrecioService(precios, listas, productos, presentaciones);
        cotizaciones = new CotizacionService(precios, listas, productos, unidades);
        actualizaciones = new ActualizacionMasivaService(masivas, listas);

        idUsuario = await EscalarAsync<int>($"""
            WITH rol AS (
                INSERT INTO roles (codigo, nombre) VALUES ('{prefijo}R', 'Rol precios') RETURNING id_rol)
            INSERT INTO usuarios (id_rol, email, nombre_usuario, password_hash)
            SELECT rol.id_rol, '{prefijo.ToLowerInvariant()}@prueba.local', '{prefijo}U', 'x' FROM rol
            RETURNING id_usuario;
            """);

        idSucursal = await EscalarAsync<int>(
            $"INSERT INTO sucursal (codigo, nombre) VALUES ('{prefijo}S1', 'Sucursal precios') RETURNING id_sucursal;");
        idSucursalAjena = await EscalarAsync<int>(
            $"INSERT INTO sucursal (codigo, nombre) VALUES ('{prefijo}S2', 'Sucursal ajena') RETURNING id_sucursal;");

        idLista = await EscalarAsync<int>($"""
            INSERT INTO lista_precios (codigo, nombre, activo)
            VALUES ('{prefijo}L', 'Lista general', TRUE)
            RETURNING id_lista;
            """);

        var idCategoria = await EscalarAsync<int>(
            $"INSERT INTO categoria (codigo, nombre) VALUES ('{prefijo}C', 'Categoria precios') RETURNING id_categoria;");

        idProductoSimple = await EscalarAsync<int>($"""
            INSERT INTO producto (codigo, nombre, id_categoria, id_unidad_base, tipo_fisico, vendible, estado)
            SELECT '{prefijo}PS', 'Bebida', {idCategoria}, u.id_unidad, 'UNITARIO_EMPAQUETADO', TRUE, 'ACTIVO'
            FROM unidad_medida u WHERE u.codigo = 'UNIDAD'
            RETURNING id_producto;
            """);

        idUnidad = await CrearPresentacionAsync(idProductoSimple, "UN", "Unidad", 1m, "UNIDAD", esBase: true);
        idBlister = await CrearPresentacionAsync(idProductoSimple, "BL", "Blister x10", 10m, "UNIDAD");
        idCaja = await CrearPresentacionAsync(idProductoSimple, "CJ", "Caja x24", 24m, "UNIDAD");

        // Mínimo e incremento de 0,25 kg: es lo que hace que 0,350 kg no se
        // pueda cotizar sin redondear en silencio.
        idProductoGranel = await EscalarAsync<int>($"""
            INSERT INTO producto (
                codigo, nombre, id_categoria, id_unidad_base, tipo_fisico, vendible, estado,
                venta_granel, cantidad_minima_venta, incremento_venta)
            SELECT '{prefijo}PG', 'Almendras', {idCategoria}, u.id_unidad, 'GRANEL', TRUE, 'ACTIVO',
                   TRUE, 0.25, 0.25
            FROM unidad_medida u WHERE u.codigo = 'KILOGRAMO'
            RETURNING id_producto;
            """);

        idBolsa20 = await CrearPresentacionAsync(idProductoGranel, "B20", "Bolsa cerrada 20 kg", 20m, "KILOGRAMO");
    }

    public async Task DisposeAsync()
    {
        if (dataSource is null)
        {
            return;
        }

        await EjecutarAsync($"""
            DELETE FROM actualizacion_masiva WHERE id_lista IN (
                SELECT id_lista FROM lista_precios WHERE codigo LIKE '{prefijo}%');
            DELETE FROM precio_lista_sucursal WHERE id_lista IN (
                SELECT id_lista FROM lista_precios WHERE codigo LIKE '{prefijo}%');
            DELETE FROM precio_lista WHERE id_lista IN (
                SELECT id_lista FROM lista_precios WHERE codigo LIKE '{prefijo}%');
            DELETE FROM exclusion_surtido_sucursal WHERE id_sucursal IN (
                SELECT id_sucursal FROM sucursal WHERE codigo LIKE '{prefijo}%');
            DELETE FROM lista_precios WHERE codigo LIKE '{prefijo}%';
            DELETE FROM presentacion WHERE sku LIKE '{prefijo}%';
            DELETE FROM producto WHERE codigo LIKE '{prefijo}%';
            DELETE FROM categoria WHERE codigo LIKE '{prefijo}%';
            DELETE FROM sucursal WHERE codigo LIKE '{prefijo}%';
            DELETE FROM usuarios WHERE nombre_usuario LIKE '{prefijo}%';
            DELETE FROM roles WHERE codigo LIKE '{prefijo}%';
            """);

        await dataSource.DisposeAsync();
    }

    // ------------------------------------------------------------ independencia

    [Fact]
    public async Task CambiarElPrecioDeUnaPresentacionNoTocaLasOtras()
    {
        if (!HayBase)
        {
            return;
        }

        await RegistrarAsync(idProductoSimple, idUnidad, 1350m);
        await RegistrarAsync(idProductoSimple, idBlister, 12000m);
        await RegistrarAsync(idProductoSimple, idCaja, 27000m);

        // El reemplazo arranca antes del instante que se consulta: si arrancara
        // después, lo que rige sigue siendo el importe anterior y la prueba no
        // estaría midiendo la independencia entre modalidades.
        await RegistrarAsync(idProductoSimple, idBlister, 13500m, Origen.AddDays(10));

        Assert.Equal(1350m, await ImporteAsync(idProductoSimple, idUnidad));
        Assert.Equal(13500m, await ImporteAsync(idProductoSimple, idBlister));
        Assert.Equal(27000m, await ImporteAsync(idProductoSimple, idCaja));
    }

    [Fact]
    public async Task ElContenedorCerradoYElGranelSonModalidadesConPreciosIndependientes()
    {
        if (!HayBase)
        {
            return;
        }

        await RegistrarAsync(idProductoGranel, idBolsa20, 200000m);
        await RegistrarAsync(idProductoGranel, null, 12000m);

        // 20 kg a granel son 240000, la bolsa cerrada 200000: ninguno se deduce
        // del otro y esa diferencia es una decisión comercial, no un error.
        var bolsa = await cotizaciones.CotizarAsync(idLista, idSucursal, idProductoGranel, idBolsa20, 1m, Ahora());
        var granel = await cotizaciones.CotizarAsync(idLista, idSucursal, idProductoGranel, null, 20m, Ahora());

        Assert.Equal(200000m, bolsa.Valor!.Subtotal);
        Assert.Equal(240000m, granel.Valor!.Subtotal);
    }

    // ------------------------------------------------------------ override

    [Fact]
    public async Task UnaSucursalSinOverrideCotizaConElImporteGlobal()
    {
        if (!HayBase)
        {
            return;
        }

        await RegistrarAsync(idProductoSimple, idUnidad, 1350m);

        var resuelto = await cotizaciones.ResolverAsync(
            idLista, idSucursal, idProductoSimple, idUnidad, Ahora());

        Assert.True(resuelto.EsExito);
        Assert.Equal(1350m, resuelto.Valor!.Importe);
        Assert.Equal(OrigenPrecio.Global, resuelto.Valor.Origen);
    }

    [Fact]
    public async Task ElOverrideDeUnaSucursalNoAfectaALasDemasYRetirarloVuelveAlGlobal()
    {
        if (!HayBase)
        {
            return;
        }

        await RegistrarAsync(idProductoSimple, idUnidad, 1350m);
        var propio = await servicio.RegistrarOverrideAsync(
            new SolicitudPrecioSucursal(idLista, idSucursal, idProductoSimple, idUnidad, 1500m, Origen, null),
            idUsuario);
        Assert.True(propio.EsExito);

        var conOverride = await cotizaciones.ResolverAsync(
            idLista, idSucursal, idProductoSimple, idUnidad, Ahora());
        var ajena = await cotizaciones.ResolverAsync(
            idLista, idSucursalAjena, idProductoSimple, idUnidad, Ahora());

        Assert.Equal(1500m, conOverride.Valor!.Importe);
        Assert.Equal(OrigenPrecio.Sucursal, conOverride.Valor.Origen);
        Assert.Equal(1350m, ajena.Valor!.Importe);
        Assert.Equal(OrigenPrecio.Global, ajena.Valor.Origen);

        var retiro = Ahora().AddDays(1);
        Assert.True((await servicio.CerrarOverrideAsync(propio.Valor!.IdPrecioSucursal, retiro)).EsExito);

        var despues = await cotizaciones.ResolverAsync(
            idLista, idSucursal, idProductoSimple, idUnidad, retiro.AddMinutes(1));

        Assert.Equal(1350m, despues.Valor!.Importe);
        Assert.Equal(OrigenPrecio.Global, despues.Valor.Origen);
    }

    // ------------------------------------------------------------ surtido

    [Fact]
    public async Task LaExclusionDeUnaSucursalNoAlteraElRestoYGanaSobreElOverride()
    {
        if (!HayBase)
        {
            return;
        }

        await RegistrarAsync(idProductoSimple, idUnidad, 1350m);
        Assert.True((await servicio.RegistrarOverrideAsync(
            new SolicitudPrecioSucursal(idLista, idSucursal, idProductoSimple, idUnidad, 1500m, Origen, null),
            idUsuario)).EsExito);

        Assert.True((await servicio.ExcluirAsync(new ExclusionSurtido(
            idSucursal, idProductoSimple, null, "No se comercializa", idUsuario, Ahora()))).EsExito);

        var excluida = await cotizaciones.ResolverAsync(
            idLista, idSucursal, idProductoSimple, idUnidad, Ahora());
        var ajena = await cotizaciones.ResolverAsync(
            idLista, idSucursalAjena, idProductoSimple, idUnidad, Ahora());

        Assert.Equal(ErroresPrecios.ProductoExcluido, excluida.Codigo);
        Assert.True(ajena.EsExito);

        Assert.True((await servicio.IncluirAsync(idSucursal, idProductoSimple, null)).EsExito);

        var reincorporada = await cotizaciones.ResolverAsync(
            idLista, idSucursal, idProductoSimple, idUnidad, Ahora());

        Assert.True(reincorporada.EsExito);
        Assert.Equal(OrigenPrecio.Sucursal, reincorporada.Valor!.Origen);
    }

    // ------------------------------------------------------------ vigencias

    [Fact]
    public async Task UnPrecioFuturoNoCotizaYElAnteriorSigueDisponibleParaAuditoria()
    {
        if (!HayBase)
        {
            return;
        }

        await RegistrarAsync(idProductoSimple, idUnidad, 1350m);
        await RegistrarAsync(idProductoSimple, idUnidad, 1500m, Origen.AddYears(5));

        var hoy = await cotizaciones.ResolverAsync(
            idLista, idSucursal, idProductoSimple, idUnidad, Origen.AddMonths(1));
        var futuro = await cotizaciones.ResolverAsync(
            idLista, idSucursal, idProductoSimple, idUnidad, Origen.AddYears(5).AddDays(1));

        Assert.Equal(1350m, hoy.Valor!.Importe);
        Assert.Equal(1500m, futuro.Valor!.Importe);

        var historial = await servicio.ListarVigenciasAsync(idLista, idProductoSimple, idUnidad);
        Assert.Equal(2, historial.Count);
        Assert.Contains(historial, precio => precio.Importe == 1350m);
    }

    [Fact]
    public async Task DosAltasConcurrentesConVigenciasSolapadasDejanEntrarUnaSola()
    {
        if (!HayBase)
        {
            return;
        }

        var primera = new PrecioLista(
            0, idLista, idProductoSimple, idUnidad, 1000m,
            new Vigencia(Origen, Origen.AddYears(1)), idUsuario, Ahora());
        var segunda = primera with { Importe = 2000m };

        // Las dos salen al mismo tiempo contra la misma clave comercial. La
        // restricción de exclusión de V013 es lo único que las separa: validar
        // contra el estado previo dejaría entrar las dos.
        var resultados = await Task.WhenAll(
            precios.CrearAsync(primera),
            precios.CrearAsync(segunda));

        Assert.Equal(1, resultados.Count(resultado => resultado.Estado == AltaPrecio.Confirmado));
        Assert.Equal(1, resultados.Count(resultado => resultado.Estado == AltaPrecio.VigenciaSolapada));
    }

    [Fact]
    public async Task VigenciasContiguasNoSeSolapan()
    {
        if (!HayBase)
        {
            return;
        }

        var corte = Origen.AddMonths(6);
        var primera = await precios.CrearAsync(new PrecioLista(
            0, idLista, idProductoSimple, idUnidad, 1000m,
            new Vigencia(Origen, corte), idUsuario, Ahora()));
        var segunda = await precios.CrearAsync(new PrecioLista(
            0, idLista, idProductoSimple, idUnidad, 1200m,
            new Vigencia(corte, null), idUsuario, Ahora()));

        Assert.Equal(AltaPrecio.Confirmado, primera.Estado);
        Assert.Equal(AltaPrecio.Confirmado, segunda.Estado);

        // El instante del corte pertenece a la segunda: el rango es [desde, hasta).
        var justoAntes = await cotizaciones.ResolverAsync(
            idLista, idSucursal, idProductoSimple, idUnidad, corte.AddTicks(-1));
        var justoDespues = await cotizaciones.ResolverAsync(
            idLista, idSucursal, idProductoSimple, idUnidad, corte);

        Assert.Equal(1000m, justoAntes.Valor!.Importe);
        Assert.Equal(1200m, justoDespues.Valor!.Importe);
    }

    // ------------------------------------------------------------ precio cero

    [Fact]
    public async Task ElPrecioCeroCotizaComoCeroYNoSeConfundeConPrecioFaltante()
    {
        if (!HayBase)
        {
            return;
        }

        await RegistrarAsync(idProductoSimple, idUnidad, 0m);

        var conCero = await cotizaciones.CotizarAsync(
            idLista, idSucursal, idProductoSimple, idUnidad, 3m, Ahora());
        var sinPrecio = await cotizaciones.ResolverAsync(
            idLista, idSucursal, idProductoSimple, idCaja, Ahora());

        Assert.True(conCero.EsExito);
        Assert.Equal(0m, conCero.Valor!.Subtotal);
        Assert.Equal(ErroresPrecios.SinPrecio, sinPrecio.Codigo);

        // El faltante es la ausencia de fila. Un importe cero es un precio y por
        // eso no aparece en el tablero.
        var faltantes = await servicio.ListarFaltantesAsync(idLista, Ahora());
        Assert.DoesNotContain(
            faltantes,
            faltante => faltante.IdProducto == idProductoSimple && faltante.IdPresentacion == idUnidad);
        Assert.Contains(
            faltantes,
            faltante => faltante.IdProducto == idProductoSimple && faltante.IdPresentacion == idCaja);
    }

    [Fact]
    public async Task ElTableroDeFaltantesIncluyeLaModalidadGranel()
    {
        if (!HayBase)
        {
            return;
        }

        var faltantes = await servicio.ListarFaltantesAsync(idLista, Ahora());

        Assert.Contains(
            faltantes,
            faltante => faltante.IdProducto == idProductoGranel && faltante.EsGranel);
    }

    // ------------------------------------------------------------ granel

    [Fact]
    public async Task UnaCantidadFueraDelIncrementoNoSeCotizaRedondeandoEnSilencio()
    {
        if (!HayBase)
        {
            return;
        }

        await RegistrarAsync(idProductoGranel, null, 12000m);

        var valida = await cotizaciones.CotizarAsync(
            idLista, idSucursal, idProductoGranel, null, 0.75m, Ahora());
        var invalida = await cotizaciones.CotizarAsync(
            idLista, idSucursal, idProductoGranel, null, 0.35m, Ahora());

        Assert.Equal(9000m, valida.Valor!.Subtotal);
        Assert.Equal(ErroresPrecios.CantidadInvalida, invalida.Codigo);
    }

    [Fact]
    public async Task UnaPresentacionNoSeVendeFraccionada()
    {
        if (!HayBase)
        {
            return;
        }

        await RegistrarAsync(idProductoSimple, idBlister, 12000m);

        var fraccion = await cotizaciones.CotizarAsync(
            idLista, idSucursal, idProductoSimple, idBlister, 2.5m, Ahora());

        Assert.Equal(ErroresPrecios.CantidadInvalida, fraccion.Codigo);
    }

    [Fact]
    public async Task ElRedondeoSeAplicaUnaSolaVezSobreElSubtotal()
    {
        if (!HayBase)
        {
            return;
        }

        // 0,25 × 10,01 = 2,5025. Redondear al par sobre el subtotal da 2,50.
        // Redondear el unitario primero y multiplicar después daría lo mismo acá,
        // pero el punto es que la cuenta la hace una sola pieza: Importes.
        await RegistrarAsync(idProductoGranel, null, 10.01m);

        var cotizacion = await cotizaciones.CotizarAsync(
            idLista, idSucursal, idProductoGranel, null, 0.25m, Ahora());

        Assert.Equal(2.50m, cotizacion.Valor!.Subtotal);
        Assert.Equal(Importes.Redondear(0.25m * 10.01m), cotizacion.Valor.Subtotal);
    }

    // ------------------------------------------------------------ actualización masiva

    [Fact]
    public async Task LaActualizacionMasivaCierraYAbreSinTocarElHistorico()
    {
        if (!HayBase)
        {
            return;
        }

        await RegistrarAsync(idProductoSimple, idUnidad, 1000m);
        await RegistrarAsync(idProductoSimple, idBlister, 9500m);

        var corte = Ahora().AddDays(1);
        var vista = await actualizaciones.PrevisualizarAsync(idLista, 12.5m, corte);
        Assert.True(vista.EsExito);
        Assert.Equal(2, vista.Valor!.Count);
        Assert.Contains(vista.Valor, fila => fila.ImporteResultante == 1125.00m);
        Assert.Contains(vista.Valor, fila => fila.ImporteResultante == 10687.50m);

        var aplicada = await actualizaciones.AplicarAsync(idLista, 12.5m, idUsuario, corte);
        Assert.True(aplicada.EsExito);
        Assert.Equal(2, aplicada.Valor!.PreciosAfectados);
        Assert.Equal(12.5m, aplicada.Valor.Porcentaje);

        var historial = await servicio.ListarVigenciasAsync(idLista, idProductoSimple, idUnidad);
        Assert.Equal(2, historial.Count);

        // El importe anterior sigue ahí, con su tramo terminado justo donde
        // arranca el nuevo.
        var anterior = historial.Single(precio => precio.Importe == 1000m);
        var nuevo = historial.Single(precio => precio.Importe == 1125.00m);
        Assert.Equal(corte, anterior.Vigencia.Hasta);
        Assert.Equal(corte, nuevo.Vigencia.Desde);
        Assert.Null(nuevo.Vigencia.Hasta);

        var auditoria = await actualizaciones.ListarAsync(idLista);
        Assert.Single(auditoria);
        Assert.Equal(idUsuario, auditoria[0].IdUsuario);
    }

    [Fact]
    public async Task LaVistaPreviaNoModificaNingunPrecio()
    {
        if (!HayBase)
        {
            return;
        }

        await RegistrarAsync(idProductoSimple, idUnidad, 1000m);

        await actualizaciones.PrevisualizarAsync(idLista, 30m, Ahora());

        Assert.Equal(1000m, await ImporteAsync(idProductoSimple, idUnidad));
        Assert.Empty(await actualizaciones.ListarAsync(idLista));
    }

    // ------------------------------------------------------------ validaciones

    [Fact]
    public async Task UnPrecioNoPuedeApuntarALaPresentacionDeOtroProducto()
    {
        if (!HayBase)
        {
            return;
        }

        var ajena = await servicio.RegistrarAsync(
            new SolicitudPrecio(idLista, idProductoSimple, idBolsa20, 100m, Origen, null), idUsuario);

        Assert.Equal(ErroresPrecios.ReferenciaInvalida, ajena.Codigo);
    }

    [Fact]
    public async Task UnProductoQueNoSeVendeAGranelNoAdmitePrecioSinPresentacion()
    {
        if (!HayBase)
        {
            return;
        }

        var invalido = await servicio.RegistrarAsync(
            new SolicitudPrecio(idLista, idProductoSimple, null, 100m, Origen, null), idUsuario);

        Assert.Equal(ErroresPrecios.ModalidadInvalida, invalido.Codigo);
    }

    [Fact]
    public async Task UnImporteConMasDecimalesQueLaMonedaSeRechaza()
    {
        if (!HayBase)
        {
            return;
        }

        var invalido = await servicio.RegistrarAsync(
            new SolicitudPrecio(idLista, idProductoSimple, idUnidad, 1350.125m, Origen, null), idUsuario);

        Assert.Equal(ErroresPrecios.PrecisionInvalida, invalido.Codigo);
    }

    [Fact]
    public async Task UnaPresentacionInactivaConservaSuPrecioPeroNoCotiza()
    {
        if (!HayBase)
        {
            return;
        }

        await RegistrarAsync(idProductoSimple, idCaja, 27000m);
        await EjecutarAsync($"UPDATE presentacion SET activo = FALSE WHERE id_presentacion = {idCaja};");

        var resuelto = await cotizaciones.ResolverAsync(
            idLista, idSucursal, idProductoSimple, idCaja, Ahora());
        var historial = await servicio.ListarVigenciasAsync(idLista, idProductoSimple, idCaja);

        Assert.Equal(ErroresPrecios.ModalidadInvalida, resuelto.Codigo);
        Assert.Single(historial);
    }

    // ------------------------------------------------------------ auxiliares

    private static DateTimeOffset Ahora()
    {
        return Origen.AddDays(30);
    }

    private async Task RegistrarAsync(
        int idProducto,
        int? idPresentacion,
        decimal importe,
        DateTimeOffset? desde = null)
    {
        var resultado = await servicio.RegistrarAsync(
            new SolicitudPrecio(idLista, idProducto, idPresentacion, importe, desde ?? Origen, null),
            idUsuario);

        Assert.True(resultado.EsExito, resultado.Mensaje);
    }

    private async Task<decimal> ImporteAsync(int idProducto, int? idPresentacion)
    {
        var resuelto = await cotizaciones.ResolverAsync(
            idLista, idSucursal, idProducto, idPresentacion, Ahora());

        Assert.True(resuelto.EsExito, resuelto.Mensaje);
        return resuelto.Valor!.Importe;
    }

    private async Task<int> CrearPresentacionAsync(
        int idProducto,
        string sufijo,
        string nombre,
        decimal factor,
        string unidad,
        bool esBase = false)
    {
        var texto = factor.ToString(CultureInfo.InvariantCulture);
        return await EscalarAsync<int>($"""
            INSERT INTO presentacion (
                id_producto, sku, nombre, cantidad_contenida, id_unidad_contenida,
                factor_base, habilitada_venta, es_base)
            SELECT {idProducto}, '{prefijo}{sufijo}', '{nombre}', {texto}, u.id_unidad, {texto}, TRUE,
                   {(esBase ? "TRUE" : "FALSE")}
            FROM unidad_medida u WHERE u.codigo = '{unidad}'
            RETURNING id_presentacion;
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
