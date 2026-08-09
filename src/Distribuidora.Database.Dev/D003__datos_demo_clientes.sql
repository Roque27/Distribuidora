-- =========================================================
-- Script: D003__datos_demo_clientes.sql
-- Motor: PostgreSQL
-- Ambito: SOLO DESARROLLO. Datos de ejemplo para recorrer clientes y precios.
-- =========================================================
--
-- Requisito previo: la cadena versionada hasta V016, los usuarios de D001 y los
-- datos de D002. Este script se apoya en las sucursales y los productos que
-- D002 crea.
--
-- Es repetible: borra sus propios datos y los vuelve a crear. Todo lo que
-- inserta usa el prefijo DEMO- salvo el usuario preventista, que sigue la
-- convencion de nombres de D001.
--
-- Deja una lista de precios con importes cargados y dos clientes comerciales:
-- uno completo, con contactos, domicilios, dos sucursales habilitadas, vendedor
-- y preventista; y otro minimo, sin identificacion fiscal, para ver el caso que
-- la historia admite.

BEGIN;

DO $$
BEGIN
    IF to_regclass('public.cliente') IS NULL THEN
        RAISE EXCEPTION
            'Falta el esquema de clientes. Aplicar antes la cadena versionada con Distribuidora.DatabaseMigrator.';
    END IF;

    IF NOT EXISTS (SELECT 1 FROM sucursal WHERE codigo = 'DEMO-CENTRAL') THEN
        RAISE EXCEPTION
            'Faltan los datos de demostracion. Aplicar antes D002__datos_demo.sql.';
    END IF;

    IF NOT EXISTS (SELECT 1 FROM roles WHERE codigo = 'PREVENTISTA') THEN
        RAISE EXCEPTION
            'Falta el rol PREVENTISTA. Aplicar antes V015__create_rol_preventista.sql.';
    END IF;
END$$;

-- Limpieza de una corrida anterior, en orden de dependencias.
DELETE FROM cliente_preventista WHERE id_cliente IN (SELECT id_cliente FROM cliente WHERE codigo LIKE 'DEMO-%');
DELETE FROM cliente_vendedor    WHERE id_cliente IN (SELECT id_cliente FROM cliente WHERE codigo LIKE 'DEMO-%');
DELETE FROM cliente_sucursal    WHERE id_cliente IN (SELECT id_cliente FROM cliente WHERE codigo LIKE 'DEMO-%');
DELETE FROM domicilio_cliente   WHERE id_cliente IN (SELECT id_cliente FROM cliente WHERE codigo LIKE 'DEMO-%');
DELETE FROM contacto_cliente    WHERE id_cliente IN (SELECT id_cliente FROM cliente WHERE codigo LIKE 'DEMO-%');
DELETE FROM cliente             WHERE codigo LIKE 'DEMO-%';
DELETE FROM actualizacion_masiva      WHERE id_lista IN (SELECT id_lista FROM lista_precios WHERE codigo LIKE 'DEMO-%');
DELETE FROM precio_lista_sucursal     WHERE id_lista IN (SELECT id_lista FROM lista_precios WHERE codigo LIKE 'DEMO-%');
DELETE FROM precio_lista              WHERE id_lista IN (SELECT id_lista FROM lista_precios WHERE codigo LIKE 'DEMO-%');
DELETE FROM exclusion_surtido_sucursal WHERE id_sucursal IN (SELECT id_sucursal FROM sucursal WHERE codigo LIKE 'DEMO-%');
DELETE FROM lista_precios       WHERE codigo LIKE 'DEMO-%';

-- ---------------------------------------------------------------- preventista

-- El password se deriva igual que en D001, con el mismo pepper. Ver la
-- advertencia sobre credenciales al final de este archivo.
INSERT INTO usuarios (id_rol, email, nombre_usuario, password_hash, nombre, apellido)
SELECT r.id_rol,
       'preventista27@distribuidora.local',
       'Preventista27',
       'PBKDF2-SHA256$100000$X4tF6QRNjj2i1QfUHp8nag==$Gi2armWDlkrzvFLTgmsc+Q+k0Y84H+prtsilk0sunRE=',
       'Usuario',
       'Preventista'
FROM roles r WHERE r.codigo = 'PREVENTISTA'
ON CONFLICT (nombre_usuario) DO UPDATE SET
    id_rol = EXCLUDED.id_rol,
    email = EXCLUDED.email,
    password_hash = EXCLUDED.password_hash,
    password_temporal = FALSE,
    password_expira = NULL,
    activo = TRUE,
    fecha_modificacion = NOW();

-- El preventista opera en las dos sucursales de D002. Su cartera se cruza
-- despues con las sucursales habilitadas de cada cliente.
INSERT INTO usuario_sucursal (id_usuario, id_sucursal, es_predeterminada)
SELECT u.id_usuario, s.id_sucursal, s.codigo = 'DEMO-CENTRAL'
FROM usuarios u
CROSS JOIN sucursal s
WHERE u.nombre_usuario = 'Preventista27' AND s.codigo LIKE 'DEMO-%'
ON CONFLICT (id_usuario, id_sucursal) DO NOTHING;

-- ---------------------------------------------------------------- lista y precios

INSERT INTO lista_precios (codigo, nombre, es_predeterminada, activo)
VALUES ('DEMO-GENERAL', 'Lista general de demostracion', TRUE, TRUE);

-- Un importe por cada modalidad vendible de D002, para que la cotizacion tenga
-- algo que resolver.
--
-- La bolsa cerrada de almendras no aparece: D002 la deja con habilitada_venta
-- en falso, y cargarle precio a una modalidad que no se vende seria cargar algo
-- que despues no cotiza. El caso de "contenedor cerrado y granel con precios
-- independientes" que US014 usa de ejemplo esta cubierto por sus pruebas de
-- integracion, que arman su propio catalogo.
INSERT INTO precio_lista (id_lista, id_producto, id_presentacion, importe, vigencia, id_usuario)
SELECT l.id_lista, p.id_producto, pr.id_presentacion, v.importe,
       tstzrange(NOW() - INTERVAL '30 days', 'infinity', '[)'), u.id_usuario
FROM (VALUES
    ('DEMO-GAS500-U',  1350.00),
    ('DEMO-GAS500-P6', 7200.00),
    ('DEMO-CHIC-U',     450.00),
    ('DEMO-CHIC-B10',  4000.00)
) AS v(sku, importe)
INNER JOIN presentacion pr ON pr.sku = v.sku
INNER JOIN producto p ON p.id_producto = pr.id_producto
CROSS JOIN lista_precios l
CROSS JOIN usuarios u
WHERE l.codigo = 'DEMO-GENERAL' AND u.nombre_usuario = 'Admin27'
  AND pr.habilitada_venta;

-- Precio del granel por unidad base: presentacion nula.
INSERT INTO precio_lista (id_lista, id_producto, id_presentacion, importe, vigencia, id_usuario)
SELECT l.id_lista, p.id_producto, NULL, 12000.00,
       tstzrange(NOW() - INTERVAL '30 days', 'infinity', '[)'), u.id_usuario
FROM producto p
CROSS JOIN lista_precios l
CROSS JOIN usuarios u
WHERE p.codigo = 'DEMO-ALME' AND l.codigo = 'DEMO-GENERAL' AND u.nombre_usuario = 'Admin27';

-- La sucursal norte cobra la unidad mas cara que el resto.
INSERT INTO precio_lista_sucursal (
    id_lista, id_sucursal, id_producto, id_presentacion, importe, vigencia, id_usuario)
SELECT l.id_lista, s.id_sucursal, pr.id_producto, pr.id_presentacion, 1500.00,
       tstzrange(NOW() - INTERVAL '15 days', 'infinity', '[)'), u.id_usuario
FROM presentacion pr
CROSS JOIN lista_precios l
CROSS JOIN sucursal s
CROSS JOIN usuarios u
WHERE pr.sku = 'DEMO-GAS500-U' AND l.codigo = 'DEMO-GENERAL'
  AND s.codigo = 'DEMO-NORTE' AND u.nombre_usuario = 'Admin27';

-- ---------------------------------------------------------------- clientes

INSERT INTO cliente (
    codigo, razon_social, nombre_comercial, tipo_identificacion, numero_identificacion, id_lista)
SELECT 'DEMO-CLI-001', 'Almacen Don Jose S.R.L.', 'Don Jose', 'CUIT', '30-71234567-8', id_lista
FROM lista_precios WHERE codigo = 'DEMO-GENERAL';

-- Cliente sin identificacion fiscal: la historia lo admite si tiene codigo
-- interno, y conviene tenerlo cargado para que la pantalla lo muestre.
INSERT INTO cliente (codigo, razon_social, nombre_comercial, id_lista)
SELECT 'DEMO-CLI-002', 'Puesto de feria La Esquina', 'La Esquina', id_lista
FROM lista_precios WHERE codigo = 'DEMO-GENERAL';

INSERT INTO contacto_cliente (id_cliente, nombre, funcion, telefono, email, es_predeterminado)
SELECT c.id_cliente, v.nombre, v.funcion, v.telefono, v.email, v.predeterminado
FROM (VALUES
    ('Jose Perez',  'Compras', '11-4000-0001', 'compras@donjose.local',  TRUE),
    ('Marta Gomez', 'Pagos',   '11-4000-0002', 'pagos@donjose.local',    TRUE),
    ('Luis Diaz',   'Compras', '11-4000-0003', NULL,                     FALSE)
) AS v(nombre, funcion, telefono, email, predeterminado)
CROSS JOIN cliente c
WHERE c.codigo = 'DEMO-CLI-001';

INSERT INTO domicilio_cliente (
    id_cliente, calle, numero, localidad, provincia, codigo_postal, referencia,
    es_comercial, es_facturacion, es_entrega, es_entrega_predeterminado)
SELECT c.id_cliente, v.calle, v.numero, v.localidad, v.provincia, v.cp, v.referencia,
       v.comercial, v.facturacion, v.entrega, v.predeterminado
FROM (VALUES
    ('Av. Rivadavia', '1234', 'Ciudad Central', 'Provincia Norte', 'X1000',
     'Local a la calle, persiana verde', TRUE, TRUE, TRUE, TRUE),
    ('Calle Deposito', '55', 'Parque Industrial', 'Provincia Norte', 'X1100',
     'Entregar por porton lateral', FALSE, FALSE, TRUE, FALSE)
) AS v(calle, numero, localidad, provincia, cp, referencia, comercial, facturacion, entrega, predeterminado)
CROSS JOIN cliente c
WHERE c.codigo = 'DEMO-CLI-001';

INSERT INTO domicilio_cliente (
    id_cliente, calle, numero, localidad, es_comercial, es_entrega, es_entrega_predeterminado)
SELECT c.id_cliente, 'Feria Municipal', 'Puesto 12', 'Ciudad Central', TRUE, TRUE, TRUE
FROM cliente c WHERE c.codigo = 'DEMO-CLI-002';

-- El primero compra en las dos sucursales; el segundo solo en la central. La
-- principal queda habilitada por definicion: es la misma fila.
INSERT INTO cliente_sucursal (id_cliente, id_sucursal, es_principal, id_usuario)
SELECT c.id_cliente, s.id_sucursal, s.codigo = 'DEMO-CENTRAL', u.id_usuario
FROM cliente c
CROSS JOIN sucursal s
CROSS JOIN usuarios u
WHERE c.codigo = 'DEMO-CLI-001' AND s.codigo LIKE 'DEMO-%' AND u.nombre_usuario = 'Admin27';

INSERT INTO cliente_sucursal (id_cliente, id_sucursal, es_principal, id_usuario)
SELECT c.id_cliente, s.id_sucursal, TRUE, u.id_usuario
FROM cliente c
CROSS JOIN sucursal s
CROSS JOIN usuarios u
WHERE c.codigo = 'DEMO-CLI-002' AND s.codigo = 'DEMO-CENTRAL' AND u.nombre_usuario = 'Admin27';

-- Vendedor y preventista sobre el mismo cliente: representan relaciones
-- distintas y coexisten.
INSERT INTO cliente_vendedor (id_cliente, id_usuario, vigencia, id_usuario_asigna)
SELECT c.id_cliente, vendedor.id_usuario,
       tstzrange(NOW() - INTERVAL '60 days', 'infinity', '[)'), admin.id_usuario
FROM cliente c
CROSS JOIN usuarios vendedor
CROSS JOIN usuarios admin
WHERE c.codigo = 'DEMO-CLI-001'
  AND vendedor.nombre_usuario = 'Vendedor27'
  AND admin.nombre_usuario = 'Admin27';

INSERT INTO cliente_preventista (id_cliente, id_usuario, vigencia, id_usuario_asigna)
SELECT c.id_cliente, preventista.id_usuario,
       tstzrange(NOW() - INTERVAL '30 days', 'infinity', '[)'), admin.id_usuario
FROM cliente c
CROSS JOIN usuarios preventista
CROSS JOIN usuarios admin
WHERE c.codigo IN ('DEMO-CLI-001', 'DEMO-CLI-002')
  AND preventista.nombre_usuario = 'Preventista27'
  AND admin.nombre_usuario = 'Admin27';

COMMIT;

-- =========================================================
-- Advertencia sobre credenciales
-- =========================================================
--
-- Password de testing: Preventista27 / PassPreventista27
--
-- Vale la misma advertencia que D001: el password esta publicado en el
-- repositorio, se derivo con el pepper `mi_password_super_secreto` y esta cuenta
-- no debe existir en QA ni en produccion. Un ambiente compartido crea sus
-- usuarios con la administracion de US020, no con este script.
