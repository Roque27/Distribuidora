-- V009: Seed de tipos de medicion y unidades (US011, decision D009)
-- Base de datos: PostgreSQL
--
-- Dato de referencia del sistema, no dato comercial: pertenece a la cadena
-- versionada y debe existir en todos los ambientes.
--
-- No se siembran DOCENA, PACK, CAJA ni similares: US011 establece que pack,
-- blister, caja, bolsa y cajon son presentaciones, no unidades de medida.

INSERT INTO tipo_medicion (codigo, nombre)
VALUES
    ('CANTIDAD', 'Cantidad'),
    ('MASA',     'Masa'),
    ('VOLUMEN',  'Volumen')
ON CONFLICT (codigo) DO UPDATE SET
    nombre = EXCLUDED.nombre,
    activo = TRUE,
    fecha_modificacion = NOW();

INSERT INTO unidad_medida (
    id_tipo_medicion,
    codigo,
    nombre,
    simbolo,
    factor,
    decimales,
    es_referencia
)
SELECT
    t.id_tipo_medicion,
    s.codigo,
    s.nombre,
    s.simbolo,
    s.factor,
    s.decimales,
    s.es_referencia
FROM (VALUES
    ('CANTIDAD', 'UNIDAD',    'Unidad',    'u',  1::NUMERIC(18,6), 0::SMALLINT, TRUE),
    ('MASA',     'KILOGRAMO', 'Kilogramo', 'kg', 1,                3,           TRUE),
    ('MASA',     'GRAMO',     'Gramo',     'g',  0.001,            3,           FALSE),
    ('VOLUMEN',  'LITRO',     'Litro',     'L',  1,                3,           TRUE),
    ('VOLUMEN',  'MILILITRO', 'Mililitro', 'ml', 0.001,            3,           FALSE)
) AS s(codigo_tipo, codigo, nombre, simbolo, factor, decimales, es_referencia)
INNER JOIN tipo_medicion t
    ON t.codigo = s.codigo_tipo
ON CONFLICT (codigo) DO UPDATE SET
    id_tipo_medicion = EXCLUDED.id_tipo_medicion,
    nombre = EXCLUDED.nombre,
    simbolo = EXCLUDED.simbolo,
    factor = EXCLUDED.factor,
    decimales = EXCLUDED.decimales,
    es_referencia = EXCLUDED.es_referencia,
    activo = TRUE,
    fecha_modificacion = NOW();
