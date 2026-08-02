using Distribuidora.Backend.Catalogo;
using Npgsql;
using Xunit;

namespace Distribuidora.Backend.Tests;

/// <summary>
/// Reglas que solo el motor puede demostrar: unicidad normalizada, jerarquía sin
/// ciclos e índices únicos parciales. Se ejecutan cuando hay una base accesible
/// en <c>DISTRIBUIDORA_TEST_CONNECTION</c>; sin esa variable no hay nada que
/// verificar y las pruebas terminan sin afirmar.
/// </summary>
public sealed class CatalogoIntegracionTests : IAsyncLifetime
{
    private const string VariableConexion = "DISTRIBUIDORA_TEST_CONNECTION";

    private readonly string prefijo = $"IT{Guid.NewGuid():N}"[..12].ToUpperInvariant();
    private NpgsqlDataSource? dataSource;

    private bool HayBase => dataSource is not null;

    public Task InitializeAsync()
    {
        var cadena = Environment.GetEnvironmentVariable(VariableConexion);
        if (!string.IsNullOrWhiteSpace(cadena))
        {
            dataSource = NpgsqlDataSource.Create(cadena);
        }

        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        if (dataSource is null)
        {
            return;
        }

        await using (var limpieza = dataSource.CreateCommand($"""
            DELETE FROM codigo_barras WHERE id_presentacion IN (
                SELECT id_presentacion FROM presentacion WHERE sku LIKE '{prefijo}%');
            DELETE FROM composicion_presentacion WHERE id_presentacion_padre IN (
                SELECT id_presentacion FROM presentacion WHERE sku LIKE '{prefijo}%');
            DELETE FROM presentacion WHERE sku LIKE '{prefijo}%';
            DELETE FROM producto WHERE codigo LIKE '{prefijo}%';
            DELETE FROM marca WHERE codigo LIKE '{prefijo}%';
            DELETE FROM categoria WHERE codigo LIKE '{prefijo}%';
            """))
        {
            await limpieza.ExecuteNonQueryAsync();
        }

        await dataSource.DisposeAsync();
    }

    [Fact]
    public async Task DosCodigosDeCategoriaQueSoloDifierenEnFormatoColisionan()
    {
        if (!HayBase)
        {
            return;
        }

        var repositorio = new NpgsqlCategoriaRepository(dataSource!);
        var servicio = new CategoriaService(repositorio);

        var primera = await servicio.CrearAsync(new CategoriaRequest
        {
            Codigo = $"{prefijo}-BEB",
            Nombre = "Bebidas"
        });
        Assert.True(primera.EsExito);

        var segunda = await servicio.CrearAsync(new CategoriaRequest
        {
            Codigo = $"  {prefijo.ToLowerInvariant()}-beb  ",
            Nombre = "Otra"
        });

        Assert.False(segunda.EsExito);
        Assert.Equal(ErroresCatalogo.CodigoDuplicado, segunda.Codigo);
    }

    [Fact]
    public async Task ReasignarElPadreHaciaUnDescendienteFormaCicloYSeRechaza()
    {
        if (!HayBase)
        {
            return;
        }

        var repositorio = new NpgsqlCategoriaRepository(dataSource!);
        var servicio = new CategoriaService(repositorio);

        var abuela = await servicio.CrearAsync(new CategoriaRequest
        {
            Codigo = $"{prefijo}-A",
            Nombre = "Abuela"
        });
        var madre = await servicio.CrearAsync(new CategoriaRequest
        {
            Codigo = $"{prefijo}-M",
            Nombre = "Madre",
            IdCategoriaPadre = abuela.Valor!.IdCategoria
        });
        var hija = await servicio.CrearAsync(new CategoriaRequest
        {
            Codigo = $"{prefijo}-H",
            Nombre = "Hija",
            IdCategoriaPadre = madre.Valor!.IdCategoria
        });

        // Mover la abuela debajo de su propia nieta cerraría la jerarquía.
        var resultado = await servicio.ActualizarAsync(abuela.Valor.IdCategoria, new CategoriaRequest
        {
            Codigo = $"{prefijo}-A",
            Nombre = "Abuela",
            IdCategoriaPadre = hija.Valor!.IdCategoria
        });

        Assert.False(resultado.EsExito);
        Assert.Equal(ErroresCatalogo.CicloDeCategorias, resultado.Codigo);
    }

    [Fact]
    public async Task UnaCategoriaNoPuedeSerSuPropiaPadre()
    {
        if (!HayBase)
        {
            return;
        }

        var servicio = new CategoriaService(new NpgsqlCategoriaRepository(dataSource!));
        var categoria = await servicio.CrearAsync(new CategoriaRequest
        {
            Codigo = $"{prefijo}-SELF",
            Nombre = "Autorreferencia"
        });

        var resultado = await servicio.ActualizarAsync(categoria.Valor!.IdCategoria, new CategoriaRequest
        {
            Codigo = $"{prefijo}-SELF",
            Nombre = "Autorreferencia",
            IdCategoriaPadre = categoria.Valor.IdCategoria
        });

        Assert.False(resultado.EsExito);
        Assert.Equal(ErroresCatalogo.CicloDeCategorias, resultado.Codigo);
    }

    /// <summary>
    /// Comprueba que la reasignación de padre toma realmente el advisory lock.
    /// Lanzar dos reasignaciones a la vez no sirve como prueba: la ventana entre
    /// la verificación de ciclo y el UPDATE es tan corta que no se solapan y el
    /// caso pasa igual sin bloqueo. Aquí la prueba retiene el lock por su cuenta,
    /// así que la operación queda detenida de forma determinista mientras el
    /// candado esté tomado.
    /// </summary>
    [Fact]
    public async Task LaReasignacionDePadreSeSerializaConElAdvisoryLock()
    {
        if (!HayBase)
        {
            return;
        }

        var servicio = new CategoriaService(new NpgsqlCategoriaRepository(dataSource!));
        var categoria = await servicio.CrearAsync(new CategoriaRequest
        {
            Codigo = $"{prefijo}-LK1",
            Nombre = "Bloqueada"
        });
        var padre = await servicio.CrearAsync(new CategoriaRequest
        {
            Codigo = $"{prefijo}-LK2",
            Nombre = "Padre"
        });

        await using var conexionExterna = await dataSource!.OpenConnectionAsync();
        await using var transaccionExterna = await conexionExterna.BeginTransactionAsync();

        await using (var tomarCandado = conexionExterna.CreateCommand())
        {
            tomarCandado.Transaction = transaccionExterna;
            tomarCandado.CommandText = "SELECT pg_advisory_xact_lock(hashtext(@clave));";
            tomarCandado.Parameters.AddWithValue("clave", NpgsqlCategoriaRepository.ClaveJerarquia);
            await tomarCandado.ExecuteNonQueryAsync();
        }

        var reasignacion = servicio.ActualizarAsync(categoria.Valor!.IdCategoria, new CategoriaRequest
        {
            Codigo = $"{prefijo}-LK1",
            Nombre = "Bloqueada",
            IdCategoriaPadre = padre.Valor!.IdCategoria
        });

        var completadaMientrasBloqueada = await Task.WhenAny(reasignacion, Task.Delay(2000)) == reasignacion;
        Assert.False(
            completadaMientrasBloqueada,
            "La reasignación avanzó con el advisory lock tomado: no lo está solicitando.");

        await transaccionExterna.RollbackAsync();

        var completada = await Task.WhenAny(reasignacion, Task.Delay(10000)) == reasignacion;
        Assert.True(completada, "La reasignación no se destrabó tras liberar el advisory lock.");
        Assert.True((await reasignacion).EsExito);
    }

    [Fact]
    public async Task DosReasignacionesConcurrentesNoPuedenFormarUnCiclo()
    {
        if (!HayBase)
        {
            return;
        }

        var servicio = new CategoriaService(new NpgsqlCategoriaRepository(dataSource!));

        var a = await servicio.CrearAsync(new CategoriaRequest
        {
            Codigo = $"{prefijo}-CA",
            Nombre = "Concurrente A"
        });
        var b = await servicio.CrearAsync(new CategoriaRequest
        {
            Codigo = $"{prefijo}-CB",
            Nombre = "Concurrente B"
        });

        var idA = a.Valor!.IdCategoria;
        var idB = b.Valor!.IdCategoria;

        // Cada operación es válida contra el estado inicial. Ejecutadas a la vez
        // sin serializar, ambas pasarían su validación y el commit dejaría A y B
        // apuntándose mutuamente.
        var ponerADebajoDeB = servicio.ActualizarAsync(idA, new CategoriaRequest
        {
            Codigo = $"{prefijo}-CA",
            Nombre = "Concurrente A",
            IdCategoriaPadre = idB
        });
        var ponerBDebajoDeA = servicio.ActualizarAsync(idB, new CategoriaRequest
        {
            Codigo = $"{prefijo}-CB",
            Nombre = "Concurrente B",
            IdCategoriaPadre = idA
        });

        var resultados = await Task.WhenAll(ponerADebajoDeB, ponerBDebajoDeA);

        Assert.Equal(1, resultados.Count(r => r.EsExito));
        var rechazado = resultados.Single(r => !r.EsExito);
        Assert.Equal(ErroresCatalogo.CicloDeCategorias, rechazado.Codigo);

        // Comprobación independiente del servicio: la jerarquía no se cerró.
        var finalA = await servicio.ObtenerAsync(idA);
        var finalB = await servicio.ObtenerAsync(idB);
        Assert.False(
            finalA!.IdCategoriaPadre == idB && finalB!.IdCategoriaPadre == idA,
            "A y B quedaron apuntándose mutuamente: la jerarquía tiene un ciclo.");
    }

    [Fact]
    public async Task LaPresentacionCorrigeNombreYHabilitacionesSinTocarSuFactor()
    {
        if (!HayBase)
        {
            return;
        }

        var (productos, presentaciones, idCategoria, unidades) = await CrearContextoAsync();
        var unidad = unidades.First(u => u.Codigo == "UNIDAD");

        var producto = await productos.CrearAsync(new ProductoRequest
        {
            Codigo = $"{prefijo}-P7",
            Nombre = "Producto editable",
            IdCategoria = idCategoria,
            IdUnidadBase = unidad.IdUnidad,
            TipoFisico = TiposFisicos.Simple,
            Vendible = true,
            Comprable = true
        });

        var creada = await presentaciones.CrearAsync(producto.Valor!.IdProducto, new PresentacionRequest
        {
            Sku = $"{prefijo}-E1",
            Nombre = "Pack x6",
            CantidadContenida = 6m,
            IdUnidadContenida = unidad.IdUnidad,
            HabilitadaVenta = true
        });
        Assert.True(creada.EsExito);

        var actualizada = await presentaciones.ActualizarAsync(
            creada.Valor!.IdPresentacion,
            new ActualizarPresentacionRequest
            {
                Nombre = "  Pack   por 6  ",
                HabilitadaVenta = true,
                HabilitadaCompra = true,
                ControlaCerrada = true,
                PermiteApertura = true
            });

        Assert.True(actualizada.EsExito);
        Assert.Equal("Pack por 6", actualizada.Valor!.Nombre);
        Assert.True(actualizada.Valor.HabilitadaCompra);
        Assert.True(actualizada.Valor.PermiteApertura);
        Assert.Equal(6m, actualizada.Valor.FactorBase);
        Assert.Equal(creada.Valor.Sku, actualizada.Valor.Sku);
    }

    [Fact]
    public async Task NoPuedeDeshabilitarseLaUltimaModalidadDeVentaDeUnProductoActivo()
    {
        if (!HayBase)
        {
            return;
        }

        var (productos, presentaciones, idCategoria, unidades) = await CrearContextoAsync();
        var unidad = unidades.First(u => u.Codigo == "UNIDAD");

        var producto = await productos.CrearAsync(new ProductoRequest
        {
            Codigo = $"{prefijo}-P8",
            Nombre = "Producto activo",
            IdCategoria = idCategoria,
            IdUnidadBase = unidad.IdUnidad,
            TipoFisico = TiposFisicos.Simple,
            Vendible = true
        });

        var unica = await presentaciones.CrearAsync(producto.Valor!.IdProducto, new PresentacionRequest
        {
            Sku = $"{prefijo}-E2",
            Nombre = "Unidad",
            CantidadContenida = 1m,
            IdUnidadContenida = unidad.IdUnidad,
            HabilitadaVenta = true,
            EsBase = true
        });

        Assert.True((await productos.ActivarAsync(producto.Valor.IdProducto)).EsExito);

        var deshabilitar = await presentaciones.ActualizarAsync(
            unica.Valor!.IdPresentacion,
            new ActualizarPresentacionRequest
            {
                Nombre = "Unidad",
                HabilitadaVenta = false
            });

        Assert.False(deshabilitar.EsExito);
        Assert.Equal(ErroresCatalogo.ConfiguracionIncompleta, deshabilitar.Codigo);

        var inactivar = await presentaciones.CambiarEstadoAsync(unica.Valor.IdPresentacion, false);

        Assert.False(inactivar.EsExito);
        Assert.Equal(ErroresCatalogo.ConfiguracionIncompleta, inactivar.Codigo);
    }

    [Fact]
    public async Task InactivarElProductoLiberaLaEdicionDeSusPresentaciones()
    {
        if (!HayBase)
        {
            return;
        }

        var (productos, presentaciones, idCategoria, unidades) = await CrearContextoAsync();
        var unidad = unidades.First(u => u.Codigo == "UNIDAD");

        var producto = await productos.CrearAsync(new ProductoRequest
        {
            Codigo = $"{prefijo}-P9",
            Nombre = "Producto a inactivar",
            IdCategoria = idCategoria,
            IdUnidadBase = unidad.IdUnidad,
            TipoFisico = TiposFisicos.Simple,
            Vendible = true
        });

        var unica = await presentaciones.CrearAsync(producto.Valor!.IdProducto, new PresentacionRequest
        {
            Sku = $"{prefijo}-E3",
            Nombre = "Unidad",
            CantidadContenida = 1m,
            IdUnidadContenida = unidad.IdUnidad,
            HabilitadaVenta = true
        });

        await productos.ActivarAsync(producto.Valor.IdProducto);
        await productos.InactivarAsync(producto.Valor.IdProducto);

        // Con el producto inactivo la presentación ya no sostiene ninguna
        // configuración: puede inactivarse sin bloquear.
        var inactivar = await presentaciones.CambiarEstadoAsync(unica.Valor!.IdPresentacion, false);
        Assert.True(inactivar.EsExito);

        // Pero editarla sí se rechaza: un producto inactivo no se modifica.
        var edicion = await presentaciones.ActualizarAsync(
            unica.Valor.IdPresentacion,
            new ActualizarPresentacionRequest { Nombre = "Otro nombre" });

        Assert.False(edicion.EsExito);
        Assert.Equal(ErroresCatalogo.TransicionInvalida, edicion.Codigo);
    }

    [Fact]
    public async Task UnProductoSoloSeActivaConUnaModalidadDeVentaValida()
    {
        if (!HayBase)
        {
            return;
        }

        var (productos, presentaciones, idCategoria, unidades) = await CrearContextoAsync();
        var unidad = unidades.First(u => u.Codigo == "UNIDAD");

        var creado = await productos.CrearAsync(new ProductoRequest
        {
            Codigo = $"{prefijo}-P1",
            Nombre = "Gaseosa 500 ml",
            IdCategoria = idCategoria,
            IdUnidadBase = unidad.IdUnidad,
            TipoFisico = TiposFisicos.Simple,
            Vendible = true
        });
        Assert.True(creado.EsExito);
        Assert.Equal(EstadosProducto.Borrador, creado.Valor!.Estado);

        var sinModalidad = await productos.ActivarAsync(creado.Valor.IdProducto);
        Assert.False(sinModalidad.EsExito);
        Assert.Equal(ErroresCatalogo.ConfiguracionIncompleta, sinModalidad.Codigo);

        var presentacion = await presentaciones.CrearAsync(creado.Valor.IdProducto, new PresentacionRequest
        {
            Sku = $"{prefijo}-U",
            Nombre = "Unidad",
            CantidadContenida = 1m,
            IdUnidadContenida = unidad.IdUnidad,
            HabilitadaVenta = true,
            EsBase = true
        });
        Assert.True(presentacion.EsExito);
        Assert.Equal(1m, presentacion.Valor!.FactorBase);

        var activado = await productos.ActivarAsync(creado.Valor.IdProducto);
        Assert.True(activado.EsExito);
        Assert.Equal(EstadosProducto.Activo, activado.Valor!.Estado);
    }

    [Fact]
    public async Task UnProductoAdmiteUnaSolaPresentacionBase()
    {
        if (!HayBase)
        {
            return;
        }

        var (productos, presentaciones, idCategoria, unidades) = await CrearContextoAsync();
        var unidad = unidades.First(u => u.Codigo == "UNIDAD");

        var producto = await productos.CrearAsync(new ProductoRequest
        {
            Codigo = $"{prefijo}-P2",
            Nombre = "Producto con base",
            IdCategoria = idCategoria,
            IdUnidadBase = unidad.IdUnidad,
            TipoFisico = TiposFisicos.Simple,
            Vendible = true
        });

        var primera = await presentaciones.CrearAsync(producto.Valor!.IdProducto, new PresentacionRequest
        {
            Sku = $"{prefijo}-B1",
            Nombre = "Base",
            CantidadContenida = 1m,
            IdUnidadContenida = unidad.IdUnidad,
            HabilitadaVenta = true,
            EsBase = true
        });
        Assert.True(primera.EsExito);

        var segunda = await presentaciones.CrearAsync(producto.Valor.IdProducto, new PresentacionRequest
        {
            Sku = $"{prefijo}-B2",
            Nombre = "Otra base",
            CantidadContenida = 1m,
            IdUnidadContenida = unidad.IdUnidad,
            HabilitadaVenta = true,
            EsBase = true
        });

        Assert.False(segunda.EsExito);
        Assert.Equal(ErroresCatalogo.SkuDuplicado, segunda.Codigo);
    }

    [Fact]
    public async Task UnCodigoDeBarrasNoSeReutilizaNiSiquieraInactivo()
    {
        if (!HayBase)
        {
            return;
        }

        var (productos, presentaciones, idCategoria, unidades) = await CrearContextoAsync();
        var unidad = unidades.First(u => u.Codigo == "UNIDAD");

        var producto = await productos.CrearAsync(new ProductoRequest
        {
            Codigo = $"{prefijo}-P3",
            Nombre = "Producto con códigos",
            IdCategoria = idCategoria,
            IdUnidadBase = unidad.IdUnidad,
            TipoFisico = TiposFisicos.Simple,
            Vendible = true
        });

        var primera = await presentaciones.CrearAsync(producto.Valor!.IdProducto, new PresentacionRequest
        {
            Sku = $"{prefijo}-C1",
            Nombre = "Unidad",
            CantidadContenida = 1m,
            IdUnidadContenida = unidad.IdUnidad,
            HabilitadaVenta = true
        });
        var segunda = await presentaciones.CrearAsync(producto.Valor.IdProducto, new PresentacionRequest
        {
            Sku = $"{prefijo}-C2",
            Nombre = "Pack",
            CantidadContenida = 6m,
            IdUnidadContenida = unidad.IdUnidad,
            HabilitadaVenta = true
        });

        var codigo = $"{prefijo}0001";
        var alta = await presentaciones.AgregarCodigoAsync(
            primera.Valor!.IdPresentacion,
            new CodigoBarrasRequest { Codigo = codigo });
        Assert.True(alta.EsExito);

        var duplicado = await presentaciones.AgregarCodigoAsync(
            segunda.Valor!.IdPresentacion,
            new CodigoBarrasRequest { Codigo = codigo });
        Assert.False(duplicado.EsExito);
        Assert.Equal(ErroresCatalogo.CodigoBarrasDuplicado, duplicado.Codigo);

        await presentaciones.InactivarCodigoAsync(alta.Valor!.IdCodigoBarras);

        var trasInactivar = await presentaciones.AgregarCodigoAsync(
            segunda.Valor.IdPresentacion,
            new CodigoBarrasRequest { Codigo = codigo });

        Assert.False(trasInactivar.EsExito);
        Assert.Equal(ErroresCatalogo.CodigoBarrasDuplicado, trasInactivar.Codigo);
    }

    [Fact]
    public async Task LaComposicionDeTresNivelesConcilliaConLosFactores()
    {
        if (!HayBase)
        {
            return;
        }

        var (productos, presentaciones, idCategoria, unidades) = await CrearContextoAsync();
        var unidad = unidades.First(u => u.Codigo == "UNIDAD");

        var producto = await productos.CrearAsync(new ProductoRequest
        {
            Codigo = $"{prefijo}-P4",
            Nombre = "Producto en blíster",
            IdCategoria = idCategoria,
            IdUnidadBase = unidad.IdUnidad,
            TipoFisico = TiposFisicos.UnitarioEmpaquetado,
            Vendible = true
        });

        var unidadPres = await presentaciones.CrearAsync(producto.Valor!.IdProducto, new PresentacionRequest
        {
            Sku = $"{prefijo}-N1",
            Nombre = "Unidad",
            Nivel = NivelesPresentacion.Unidad,
            CantidadContenida = 1m,
            IdUnidadContenida = unidad.IdUnidad,
            HabilitadaVenta = true,
            EsBase = true
        });
        var blister = await presentaciones.CrearAsync(producto.Valor.IdProducto, new PresentacionRequest
        {
            Sku = $"{prefijo}-N2",
            Nombre = "Blíster x10",
            Nivel = NivelesPresentacion.Blister,
            CantidadContenida = 10m,
            IdUnidadContenida = unidad.IdUnidad,
            HabilitadaVenta = true
        });
        var caja = await presentaciones.CrearAsync(producto.Valor.IdProducto, new PresentacionRequest
        {
            Sku = $"{prefijo}-N3",
            Nombre = "Caja x20 blísteres",
            Nivel = NivelesPresentacion.Caja,
            CantidadContenida = 200m,
            IdUnidadContenida = unidad.IdUnidad,
            HabilitadaCompra = true
        });

        Assert.Equal(200m, caja.Valor!.FactorBase);

        var valida = await presentaciones.DefinirComposicionAsync(
            caja.Valor.IdPresentacion,
            new ComposicionRequest { IdPresentacionHija = blister.Valor!.IdPresentacion, Cantidad = 20m });
        Assert.True(valida.EsExito);

        var invalida = await presentaciones.DefinirComposicionAsync(
            blister.Valor.IdPresentacion,
            new ComposicionRequest { IdPresentacionHija = unidadPres.Valor!.IdPresentacion, Cantidad = 5m });

        Assert.False(invalida.EsExito);
        Assert.Equal(ErroresCatalogo.ComposicionInvalida, invalida.Codigo);
    }

    [Fact]
    public async Task UnProductoAGranelRechazaUnaUnidadBaseDeCantidad()
    {
        if (!HayBase)
        {
            return;
        }

        var (productos, _, idCategoria, unidades) = await CrearContextoAsync();
        var unidad = unidades.First(u => u.Codigo == "UNIDAD");

        var resultado = await productos.CrearAsync(new ProductoRequest
        {
            Codigo = $"{prefijo}-P5",
            Nombre = "Granel inválido",
            IdCategoria = idCategoria,
            IdUnidadBase = unidad.IdUnidad,
            TipoFisico = TiposFisicos.Granel,
            Vendible = true
        });

        Assert.False(resultado.EsExito);
        Assert.Equal(ErroresCatalogo.DimensionIncompatible, resultado.Codigo);
    }

    [Fact]
    public async Task UnProductoAGranelSeActivaConMinimoEIncremento()
    {
        if (!HayBase)
        {
            return;
        }

        var (productos, _, idCategoria, unidades) = await CrearContextoAsync();
        var kilogramo = unidades.First(u => u.Codigo == "KILOGRAMO");

        var creado = await productos.CrearAsync(new ProductoRequest
        {
            Codigo = $"{prefijo}-P6",
            Nombre = "Almendras",
            IdCategoria = idCategoria,
            IdUnidadBase = kilogramo.IdUnidad,
            TipoFisico = TiposFisicos.Granel,
            Vendible = true,
            VentaGranel = true,
            CantidadMinimaVenta = 0.100m,
            IncrementoVenta = 0.050m
        });
        Assert.True(creado.EsExito);

        var activado = await productos.ActivarAsync(creado.Valor!.IdProducto);

        Assert.True(activado.EsExito);
        Assert.Equal(EstadosProducto.Activo, activado.Valor!.Estado);
    }

    private async Task<(ProductoService Productos, PresentacionService Presentaciones, int IdCategoria, IReadOnlyList<UnidadMedida> Unidades)> CrearContextoAsync()
    {
        var unidadRepo = new NpgsqlUnidadRepository(dataSource!);
        var categoriaRepo = new NpgsqlCategoriaRepository(dataSource!);
        var marcaRepo = new NpgsqlMarcaRepository(dataSource!);
        var productoRepo = new NpgsqlProductoRepository(dataSource!);
        var presentacionRepo = new NpgsqlPresentacionRepository(dataSource!);

        var categoria = await new CategoriaService(categoriaRepo).CrearAsync(new CategoriaRequest
        {
            Codigo = $"{prefijo}-CAT{Guid.NewGuid():N}"[..24],
            Nombre = "Categoría de prueba"
        });

        var unidades = await unidadRepo.ListarUnidadesAsync();

        return (
            new ProductoService(productoRepo, categoriaRepo, marcaRepo, unidadRepo, presentacionRepo),
            new PresentacionService(presentacionRepo, productoRepo, unidadRepo),
            categoria.Valor!.IdCategoria,
            unidades);
    }
}
