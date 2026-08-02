-- V011: Catalogo de motivos de ajuste (US012)
-- Base de datos: PostgreSQL
--
-- Dato de referencia del sistema: un ajuste de inventario exige un motivo de un
-- catalogo controlado, no un texto libre. La instalacion puede agregar los
-- suyos; estos son el minimo para operar.

INSERT INTO motivo_ajuste (codigo, nombre)
VALUES
    ('CONTEO_FISICO',   'Diferencia detectada en conteo fisico'),
    ('ROTURA',          'Mercaderia rota o inutilizable'),
    ('VENCIMIENTO',     'Mercaderia vencida'),
    ('FALTANTE',        'Faltante sin causa identificada'),
    ('SOBRANTE',        'Sobrante sin causa identificada'),
    ('ERROR_DE_CARGA',  'Correccion de un error de carga')
ON CONFLICT (codigo) DO UPDATE SET
    nombre = EXCLUDED.nombre,
    activo = TRUE,
    fecha_modificacion = NOW();
