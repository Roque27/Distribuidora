using Distribuidora.Backend.Precios;
using Npgsql;
using NpgsqlTypes;

namespace Distribuidora.Backend.Pedidos;

public interface ICatalogoVentaRepository
{
    /// <summary>
    /// Modalidades cotizables de una sucursal para una lista, paginadas por
    /// producto. La lista y la sucursal ya vienen resueltas y autorizadas: este
    /// repositorio no decide de quién es el catálogo.
    /// </summary>
    Task<PaginaCatalogo> ConsultarAsync(
        int idLista,
        FiltroCatalogo filtro,
        DateTimeOffset momento,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// El catálogo cotizable de una sucursal, en una sola consulta.
///
/// **La paginación es por producto y no por modalidad**, y eso no es una
/// preferencia de presentación sino lo que hace que la consulta escale. Medida
/// contra 5.000 productos y 15.000 presentaciones: armar el catálogo entero y
/// recortarlo con LIMIT tarda 54 ms y la página 2 cuesta igual que la 1, porque
/// el ORDER BY obliga a materializar las 15.355 filas antes de quedarse con 50.
/// Recortando primero la ventana de productos y expandiendo después solo esos, la
/// misma página baja a 0,5 ms.
///
/// La ventana exige que el producto tenga al menos una modalidad **vendible** con
/// precio vigente, y no solamente un precio. Con la condición laxa, 167 de 3.750
/// productos de la medición entraban a la página y salían después al no aportar
/// ninguna modalidad, y cada página volvía corta.
/// </summary>
public sealed class NpgsqlCatalogoVentaRepository : ICatalogoVentaRepository
{
    /// <summary>
    /// Productos que la sucursal ofrece, ya ordenados y recortados. Todo lo caro
    /// que sigue trabaja solo sobre estas filas.
    ///
    /// El EXISTS lleva las dos fuentes de precio en un UNION ALL y no en un OR de
    /// dos EXISTS. Los dos dan exactamente el mismo conjunto -- se comprobó sobre
    /// los 3.750 productos de la medición, sin una sola diferencia -- pero el OR
    /// impide correlacionar, y PostgreSQL termina leyendo las tablas de precios
    /// enteras: 5,7 ms contra 0,5 ms.
    /// </summary>
    private const string Ventana = """
        SELECT p.id_producto, p.codigo, p.nombre, p.id_categoria,
               p.venta_granel, p.cantidad_minima_venta, p.incremento_venta,
               p.id_unidad_base
        FROM producto p
        WHERE p.estado = 'ACTIVO' AND p.vendible
          AND (@texto IS NULL
               OR p.nombre ILIKE '%' || @texto || '%'
               OR p.codigo ILIKE '%' || @texto || '%')
          AND (@idCategoria IS NULL OR p.id_categoria = @idCategoria)
          AND NOT EXISTS (
              SELECT 1 FROM exclusion_surtido_sucursal x
              WHERE x.id_sucursal = @idSucursal
                AND x.id_producto = p.id_producto
                AND x.id_presentacion IS NULL)
          AND EXISTS (
              SELECT 1
              FROM (
                  SELECT pl.id_presentacion
                  FROM precio_lista pl
                  WHERE pl.id_lista = @idLista
                    AND pl.id_producto = p.id_producto
                    AND pl.vigencia @> @momento
                  UNION ALL
                  SELECT ps.id_presentacion
                  FROM precio_lista_sucursal ps
                  WHERE ps.id_lista = @idLista
                    AND ps.id_sucursal = @idSucursal
                    AND ps.id_producto = p.id_producto
                    AND ps.vigencia @> @momento) v
              WHERE (v.id_presentacion IS NULL AND p.venta_granel)
                 OR EXISTS (
                     SELECT 1 FROM presentacion pr
                     WHERE pr.id_presentacion = v.id_presentacion
                       AND pr.activo AND pr.habilitada_venta))
        ORDER BY p.nombre, p.id_producto
        LIMIT @tamano OFFSET @salto
        """;

    private readonly NpgsqlDataSource dataSource;

    public NpgsqlCatalogoVentaRepository(NpgsqlDataSource dataSource)
    {
        this.dataSource = dataSource;
    }

    public async Task<PaginaCatalogo> ConsultarAsync(
        int idLista,
        FiltroCatalogo filtro,
        DateTimeOffset momento,
        CancellationToken cancellationToken = default)
    {
        var numero = Math.Max(filtro.Numero, 1);
        var tamano = Math.Clamp(filtro.Tamano, 1, 100);

        // Se pide un producto de más para saber si hay página siguiente sin
        // contar el catálogo entero: el conteo cuesta 88 ms contra 0,5 ms de la
        // página, y crece con el catálogo mientras la página no.
        await using var command = dataSource.CreateCommand($"""
            WITH pagina AS (
                {Ventana}
            ),
            modalidades AS (
                SELECT p.id_producto, p.codigo, p.nombre, p.id_categoria,
                       p.cantidad_minima_venta, p.incremento_venta,
                       pr.id_presentacion, pr.sku, pr.nombre AS nombre_modalidad,
                       pr.factor_base AS factor, FALSE AS es_granel,
                       pr.id_unidad_contenida AS id_unidad
                FROM pagina p
                INNER JOIN presentacion pr ON pr.id_producto = p.id_producto
                WHERE pr.activo AND pr.habilitada_venta
                UNION ALL
                SELECT p.id_producto, p.codigo, p.nombre, p.id_categoria,
                       p.cantidad_minima_venta, p.incremento_venta,
                       NULL, NULL, NULL, 1, TRUE, p.id_unidad_base
                FROM pagina p
                WHERE p.venta_granel
            )
            SELECT m.id_producto, m.codigo, m.nombre, m.id_categoria, c.nombre,
                   m.id_presentacion, m.sku, m.nombre_modalidad, m.es_granel,
                   u.codigo, m.factor,
                   CASE WHEN m.es_granel THEN m.cantidad_minima_venta END,
                   CASE WHEN m.es_granel THEN m.incremento_venta END,
                   COALESCE(ps.importe, pl.importe),
                   CASE WHEN ps.importe IS NOT NULL THEN 'Sucursal' ELSE 'Global' END,
                   COALESCE(ex.cantidad, 0) >= CASE
                       WHEN m.es_granel THEN COALESCE(m.cantidad_minima_venta, 0)
                       ELSE m.factor
                   END
            FROM modalidades m
            LEFT JOIN categoria c ON c.id_categoria = m.id_categoria
            LEFT JOIN unidad_medida u ON u.id_unidad = m.id_unidad
            LEFT JOIN precio_lista pl
                   ON pl.id_lista = @idLista
                  AND pl.id_producto = m.id_producto
                  AND COALESCE(pl.id_presentacion, 0) = COALESCE(m.id_presentacion, 0)
                  AND pl.vigencia @> @momento
            LEFT JOIN precio_lista_sucursal ps
                   ON ps.id_lista = @idLista
                  AND ps.id_sucursal = @idSucursal
                  AND ps.id_producto = m.id_producto
                  AND COALESCE(ps.id_presentacion, 0) = COALESCE(m.id_presentacion, 0)
                  AND ps.vigencia @> @momento
            LEFT JOIN LATERAL (
                SELECT SUM(e.cantidad) AS cantidad
                FROM existencia e
                INNER JOIN deposito d ON d.id_deposito = e.id_deposito
                WHERE e.id_producto = m.id_producto
                  AND d.id_sucursal = @idSucursal
                  AND d.activo
            ) ex ON TRUE
            WHERE COALESCE(ps.importe, pl.importe) IS NOT NULL
              AND NOT EXISTS (
                  SELECT 1 FROM exclusion_surtido_sucursal x
                  WHERE x.id_sucursal = @idSucursal
                    AND x.id_producto = m.id_producto
                    AND x.id_presentacion = m.id_presentacion)
            ORDER BY m.nombre, m.id_producto, COALESCE(m.id_presentacion, 0);
            """);

        command.Parameters.AddWithValue("idLista", idLista);
        command.Parameters.AddWithValue("idSucursal", filtro.IdSucursal);
        command.Parameters.AddWithValue("momento", momento);
        command.Parameters.AddWithValue("tamano", tamano + 1);
        command.Parameters.AddWithValue("salto", (numero - 1) * tamano);

        // Los dos filtros opcionales llevan el tipo escrito. Un nulo sin tipo en
        // "@texto IS NULL" no le deja al motor de dónde deducirlo y la consulta
        // falla entera con 42P08.
        command.Parameters.Add(new NpgsqlParameter("texto", NpgsqlDbType.Text)
        {
            Value = string.IsNullOrWhiteSpace(filtro.Texto)
                ? DBNull.Value
                : filtro.Texto.Trim()
        });
        command.Parameters.Add(new NpgsqlParameter("idCategoria", NpgsqlDbType.Integer)
        {
            Value = filtro.IdCategoria.HasValue ? filtro.IdCategoria.Value : DBNull.Value
        });

        // El lector viene ordenado por producto, así que las modalidades de uno
        // llegan juntas y se agrupan en una pasada.
        var productos = new List<ProductoCotizable>();
        var modalidades = new List<ModalidadCotizable>();
        var actual = default(ProductoCotizable);
        var vistos = 0;
        var hayMas = false;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var idProducto = reader.GetInt32(0);
            if (actual is null || actual.IdProducto != idProducto)
            {
                Cerrar();

                // El producto de más solo existía para contestar si hay otra
                // página. Se corta al cambiar de producto y no por cantidad de
                // filas: cortando por filas se perdería la última modalidad del
                // último producto.
                if (++vistos > tamano)
                {
                    hayMas = true;
                    break;
                }

                actual = new ProductoCotizable(
                    idProducto,
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.IsDBNull(3) ? null : reader.GetInt32(3),
                    reader.IsDBNull(4) ? null : reader.GetString(4),
                    Array.Empty<ModalidadCotizable>());
            }

            var hayStock = !reader.IsDBNull(15) && reader.GetBoolean(15);
            if (filtro.SoloConStock && !hayStock)
            {
                continue;
            }

            modalidades.Add(new ModalidadCotizable(
                reader.IsDBNull(5) ? null : reader.GetInt32(5),
                reader.IsDBNull(6) ? null : reader.GetString(6),
                reader.IsDBNull(7) ? null : reader.GetString(7),
                reader.GetBoolean(8),
                reader.IsDBNull(9) ? null : reader.GetString(9),
                reader.GetDecimal(10),
                reader.IsDBNull(11) ? null : reader.GetDecimal(11),
                reader.IsDBNull(12) ? null : reader.GetDecimal(12),
                reader.GetDecimal(13),
                Enum.Parse<OrigenPrecio>(reader.GetString(14), true),
                hayStock));
        }

        Cerrar();

        // Se cuenta lo que devolvió la ventana y no lo que sobrevivió al filtro
        // de stock. El salto de la página siguiente se calcula sobre la ventana,
        // así que "hay más" tiene que contestar por ella: si contestara por los
        // productos que quedaron, una página donde el filtro se llevó todo diría
        // que el catálogo se terminó cuando todavía faltan páginas enteras.
        return new PaginaCatalogo(productos, numero, tamano, hayMas);

        void Cerrar()
        {
            // Un producto cuyas modalidades cayeron todas por el filtro de stock
            // no llega a la respuesta: el catálogo no ofrece lo que no se puede
            // pedir.
            if (actual is not null && modalidades.Count > 0)
            {
                productos.Add(actual with { Modalidades = modalidades.ToArray() });
            }

            modalidades.Clear();
        }
    }
}
