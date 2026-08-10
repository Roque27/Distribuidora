-- V019: Indice de ordenamiento del catalogo cotizable (US016)
-- Base de datos: PostgreSQL
--
-- El catalogo cotizable es la consulta mas pesada del proyecto: cruza productos,
-- presentaciones, precios con vigencia, exclusiones de surtido y existencias.
-- Se la midio contra 5.000 productos y 15.000 presentaciones antes de escribir
-- esta migracion, y de ahi salio una sola conclusion accionable.
--
-- La forma ingenua -- armar el catalogo entero y recortarlo con LIMIT -- tarda
-- 54 ms y no mejora al paginar: la pagina 2 cuesta igual que la 1, porque el
-- ORDER BY obliga a materializar las 15.355 filas antes de quedarse con 50.
-- Paginando primero la ventana de productos y expandiendo despues sus
-- modalidades, la misma pagina baja a 0,5 ms.
--
-- Ese salto necesita que la ventana recorra los productos ya ordenados por
-- nombre en vez de ordenar los 5.000 y quedarse con 25. Eso es lo que hace este
-- indice, y es lo unico que agrega la migracion: los precios ya estan cubiertos
-- por idx_precio_lista_clave y por los indices gist de las restricciones de
-- exclusion de V013, y la senal de stock por pk_existencia.
--
-- Es parcial y no total. El catalogo nunca ofrece un producto inactivo ni uno no
-- vendible, asi que las filas que no cumplen la condicion solo agrandarian el
-- indice sin que ninguna consulta las busque.

CREATE INDEX IF NOT EXISTS idx_producto_catalogo
    ON producto (nombre, id_producto)
    WHERE estado = 'ACTIVO' AND vendible;
