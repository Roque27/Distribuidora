-- V015: Rol PREVENTISTA (US015)
-- Base de datos: PostgreSQL
--
-- El preventista es un representante externo que opera desde Web B2B para una
-- cartera de clientes aprobada. No es personal de la distribuidora: el vendedor
-- de calle es el rol VENDEDOR y usa la PWA.
--
-- Va en su propio script y no junto al padron de clientes porque el seed de
-- desarrollo necesita el rol antes de poder crear un usuario que lo tenga, y
-- porque V003 ya esta aplicada: los seis roles originales no se editan.

INSERT INTO roles (codigo, nombre, descripcion, activo)
VALUES (
    'PREVENTISTA',
    'Preventista',
    'Representante externo que toma pedidos desde Web B2B para su cartera de clientes aprobada.',
    TRUE)
ON CONFLICT (codigo) DO UPDATE SET
    nombre = EXCLUDED.nombre,
    descripcion = EXCLUDED.descripcion,
    activo = EXCLUDED.activo,
    fecha_modificacion = NOW();
