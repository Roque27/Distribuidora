-- =========================================================
-- Script: D002__datos_demo.sql
-- Motor: PostgreSQL
-- Ambito: SOLO DESARROLLO. Datos de ejemplo para recorrer la aplicacion.
-- =========================================================
--
-- Requisito previo: la cadena versionada aplicada (V001-V011) y los usuarios de
-- D001 cargados.
--
-- Es repetible: borra sus propios datos y los vuelve a crear. Todo lo que
-- inserta usa el prefijo DEMO- salvo la empresa, que es unica por instalacion.
--
-- Cubre los tres tipos fisicos de producto para poder ver las tres formas de
-- composicion: simple, unitario empaquetado y granel.

BEGIN;

DO $$
BEGIN
    IF to_regclass('public.existencia') IS NULL THEN
        RAISE EXCEPTION
            'Falta el esquema de inventario. Aplicar antes la cadena versionada con Distribuidora.DatabaseMigrator.';
    END IF;

    IF NOT EXISTS (SELECT 1 FROM usuarios WHERE nombre_usuario = 'Admin27') THEN
        RAISE EXCEPTION
            'Faltan los usuarios de desarrollo. Aplicar antes D001__seed_usuarios_desarrollo.sql.';
    END IF;
END$$;

-- Limpieza de una corrida anterior, en orden de dependencias.
DELETE FROM movimiento_inventario WHERE id_producto IN (SELECT id_producto FROM producto WHERE codigo LIKE 'DEMO-%');
DELETE FROM contenedor_granel     WHERE id_producto IN (SELECT id_producto FROM producto WHERE codigo LIKE 'DEMO-%');
DELETE FROM existencia_empaque    WHERE id_producto IN (SELECT id_producto FROM producto WHERE codigo LIKE 'DEMO-%');
DELETE FROM existencia            WHERE id_producto IN (SELECT id_producto FROM producto WHERE codigo LIKE 'DEMO-%');
DELETE FROM codigo_barras         WHERE id_presentacion IN (SELECT id_presentacion FROM presentacion WHERE sku LIKE 'DEMO-%');
DELETE FROM composicion_presentacion WHERE id_presentacion_padre IN (SELECT id_presentacion FROM presentacion WHERE sku LIKE 'DEMO-%');
DELETE FROM presentacion          WHERE sku LIKE 'DEMO-%';
DELETE FROM producto              WHERE codigo LIKE 'DEMO-%';
DELETE FROM categoria             WHERE codigo LIKE 'DEMO-%';
DELETE FROM marca                 WHERE codigo LIKE 'DEMO-%';
DELETE FROM usuario_sucursal      WHERE id_sucursal IN (SELECT id_sucursal FROM sucursal WHERE codigo LIKE 'DEMO-%');
DELETE FROM deposito              WHERE codigo LIKE 'DEMO-%';
DELETE FROM sucursal              WHERE codigo LIKE 'DEMO-%';

-- ---------------------------------------------------------
-- Empresa, sucursales y depositos
-- ---------------------------------------------------------

INSERT INTO empresa (id_empresa, razon_social, identificacion_fiscal, domicilio, moneda, zona_horaria)
VALUES (1, 'Distribuidora del Sur', '30-12345678-9', 'Av. Siempreviva 742', 'ARS', 'America/Argentina/Buenos_Aires')
ON CONFLICT (id_empresa) DO UPDATE SET
    razon_social = EXCLUDED.razon_social,
    identificacion_fiscal = EXCLUDED.identificacion_fiscal,
    domicilio = EXCLUDED.domicilio,
    moneda = EXCLUDED.moneda,
    zona_horaria = EXCLUDED.zona_horaria,
    fecha_modificacion = NOW();

INSERT INTO sucursal (codigo, nombre) VALUES
    ('DEMO-CENTRAL', 'Casa central'),
    ('DEMO-NORTE',   'Sucursal norte');

INSERT INTO deposito (id_sucursal, codigo, nombre, es_predeterminado)
SELECT id_sucursal, 'DEMO-DEP-PRINCIPAL', 'Deposito principal', TRUE FROM sucursal WHERE codigo = 'DEMO-CENTRAL';
INSERT INTO deposito (id_sucursal, codigo, nombre)
SELECT id_sucursal, 'DEMO-DEP-TRANSITO', 'Deposito de transito' FROM sucursal WHERE codigo = 'DEMO-CENTRAL';
INSERT INTO deposito (id_sucursal, codigo, nombre, es_predeterminado)
SELECT id_sucursal, 'DEMO-DEP-NORTE', 'Deposito norte', TRUE FROM sucursal WHERE codigo = 'DEMO-NORTE';

-- Alcance operativo. Administracion opera las dos sucursales; el vendedor solo
-- la central, para poder ver la restriccion en accion.
INSERT INTO usuario_sucursal (id_usuario, id_sucursal, es_predeterminada)
SELECT u.id_usuario, s.id_sucursal, s.codigo = 'DEMO-CENTRAL'
FROM usuarios u
CROSS JOIN sucursal s
WHERE u.nombre_usuario IN ('Admin27', 'Administrador27', 'Directivo27')
  AND s.codigo LIKE 'DEMO-%';

INSERT INTO usuario_sucursal (id_usuario, id_sucursal, es_predeterminada)
SELECT u.id_usuario, s.id_sucursal, TRUE
FROM usuarios u, sucursal s
WHERE u.nombre_usuario = 'Vendedor27' AND s.codigo = 'DEMO-CENTRAL';

-- ---------------------------------------------------------
-- Catalogo
-- ---------------------------------------------------------

INSERT INTO categoria (codigo, nombre) VALUES
    ('DEMO-BEBIDAS', 'Bebidas'),
    ('DEMO-ALMACEN', 'Almacen');

INSERT INTO categoria (codigo, nombre, id_categoria_padre)
SELECT 'DEMO-GASEOSAS', 'Gaseosas', id_categoria FROM categoria WHERE codigo = 'DEMO-BEBIDAS';
INSERT INTO categoria (codigo, nombre, id_categoria_padre)
SELECT 'DEMO-SECOS', 'Frutos secos', id_categoria FROM categoria WHERE codigo = 'DEMO-ALMACEN';

INSERT INTO marca (codigo, nombre) VALUES
    ('DEMO-REFRES', 'Refrescos del Valle'),
    ('DEMO-CAMPO',  'Del Campo');

-- Producto SIMPLE: se opera por unidad, pack o cajon.
INSERT INTO producto (codigo, nombre, id_categoria, id_marca, id_unidad_base, tipo_fisico,
                      comprable, vendible, estado)
SELECT 'DEMO-GAS500', 'Gaseosa cola 500 ml', c.id_categoria, m.id_marca, u.id_unidad, 'SIMPLE',
       TRUE, TRUE, 'ACTIVO'
FROM categoria c, marca m, unidad_medida u
WHERE c.codigo = 'DEMO-GASEOSAS' AND m.codigo = 'DEMO-REFRES' AND u.codigo = 'UNIDAD';

-- Producto UNITARIO_EMPAQUETADO: caja de blisteres de unidades.
INSERT INTO producto (codigo, nombre, id_categoria, id_marca, id_unidad_base, tipo_fisico,
                      comprable, vendible, estado)
SELECT 'DEMO-CHIC', 'Chicles sabor menta', c.id_categoria, m.id_marca, u.id_unidad, 'UNITARIO_EMPAQUETADO',
       TRUE, TRUE, 'ACTIVO'
FROM categoria c, marca m, unidad_medida u
WHERE c.codigo = 'DEMO-ALMACEN' AND m.codigo = 'DEMO-REFRES' AND u.codigo = 'UNIDAD';

-- Producto GRANEL: se repone en bolsas cerradas y se vende fraccionado.
INSERT INTO producto (codigo, nombre, id_categoria, id_marca, id_unidad_base, tipo_fisico,
                      comprable, vendible, estado, venta_granel, cantidad_minima_venta, incremento_venta)
SELECT 'DEMO-ALME', 'Almendras', c.id_categoria, m.id_marca, u.id_unidad, 'GRANEL',
       TRUE, TRUE, 'ACTIVO', TRUE, 0.100, 0.050
FROM categoria c, marca m, unidad_medida u
WHERE c.codigo = 'DEMO-SECOS' AND m.codigo = 'DEMO-CAMPO' AND u.codigo = 'KILOGRAMO';

-- Presentaciones de la gaseosa
INSERT INTO presentacion (id_producto, sku, nombre, cantidad_contenida, id_unidad_contenida,
                          factor_base, habilitada_compra, habilitada_venta, es_base)
SELECT p.id_producto, 'DEMO-GAS500-U', 'Unidad', 1, u.id_unidad, 1, TRUE, TRUE, TRUE
FROM producto p, unidad_medida u WHERE p.codigo = 'DEMO-GAS500' AND u.codigo = 'UNIDAD';

INSERT INTO presentacion (id_producto, sku, nombre, cantidad_contenida, id_unidad_contenida,
                          factor_base, habilitada_compra, habilitada_venta)
SELECT p.id_producto, 'DEMO-GAS500-P6', 'Pack x6', 6, u.id_unidad, 6, TRUE, TRUE
FROM producto p, unidad_medida u WHERE p.codigo = 'DEMO-GAS500' AND u.codigo = 'UNIDAD';

INSERT INTO presentacion (id_producto, sku, nombre, cantidad_contenida, id_unidad_contenida,
                          factor_base, habilitada_compra)
SELECT p.id_producto, 'DEMO-GAS500-C24', 'Cajon x24', 24, u.id_unidad, 24, TRUE
FROM producto p, unidad_medida u WHERE p.codigo = 'DEMO-GAS500' AND u.codigo = 'UNIDAD';

INSERT INTO codigo_barras (id_presentacion, codigo)
SELECT id_presentacion, '7791234500017' FROM presentacion WHERE sku = 'DEMO-GAS500-U';
INSERT INTO codigo_barras (id_presentacion, codigo)
SELECT id_presentacion, '7791234500062' FROM presentacion WHERE sku = 'DEMO-GAS500-P6';

-- Presentaciones de los chicles, con su jerarquia de tres niveles
INSERT INTO presentacion (id_producto, sku, nombre, nivel, cantidad_contenida, id_unidad_contenida,
                          factor_base, habilitada_venta, es_base)
SELECT p.id_producto, 'DEMO-CHIC-U', 'Unidad', 'UNIDAD', 1, u.id_unidad, 1, TRUE, TRUE
FROM producto p, unidad_medida u WHERE p.codigo = 'DEMO-CHIC' AND u.codigo = 'UNIDAD';

INSERT INTO presentacion (id_producto, sku, nombre, nivel, cantidad_contenida, id_unidad_contenida,
                          factor_base, habilitada_venta, controla_cerrada, permite_apertura)
SELECT p.id_producto, 'DEMO-CHIC-B10', 'Blister x10', 'BLISTER', 10, u.id_unidad, 10, TRUE, TRUE, TRUE
FROM producto p, unidad_medida u WHERE p.codigo = 'DEMO-CHIC' AND u.codigo = 'UNIDAD';

INSERT INTO presentacion (id_producto, sku, nombre, nivel, cantidad_contenida, id_unidad_contenida,
                          factor_base, habilitada_compra, controla_cerrada, permite_apertura)
SELECT p.id_producto, 'DEMO-CHIC-C200', 'Caja x20 blisteres', 'CAJA', 200, u.id_unidad, 200, TRUE, TRUE, TRUE
FROM producto p, unidad_medida u WHERE p.codigo = 'DEMO-CHIC' AND u.codigo = 'UNIDAD';

INSERT INTO composicion_presentacion (id_presentacion_padre, id_presentacion_hija, cantidad)
SELECT caja.id_presentacion, blister.id_presentacion, 20
FROM presentacion caja, presentacion blister
WHERE caja.sku = 'DEMO-CHIC-C200' AND blister.sku = 'DEMO-CHIC-B10';

INSERT INTO composicion_presentacion (id_presentacion_padre, id_presentacion_hija, cantidad)
SELECT blister.id_presentacion, unidad.id_presentacion, 10
FROM presentacion blister, presentacion unidad
WHERE blister.sku = 'DEMO-CHIC-B10' AND unidad.sku = 'DEMO-CHIC-U';

-- Presentacion de reposicion de las almendras
INSERT INTO presentacion (id_producto, sku, nombre, cantidad_contenida, id_unidad_contenida,
                          factor_base, habilitada_compra, contenedor_reposicion,
                          controla_cerrada, permite_apertura)
SELECT p.id_producto, 'DEMO-ALME-B25', 'Bolsa 25 kg', 25, u.id_unidad, 25, TRUE, TRUE, TRUE, TRUE
FROM producto p, unidad_medida u WHERE p.codigo = 'DEMO-ALME' AND u.codigo = 'KILOGRAMO';

-- ---------------------------------------------------------
-- Existencias iniciales
--
-- La composicion fisica concilia con la cantidad base en los tres casos: es la
-- invariante del modulo de inventario.
-- ---------------------------------------------------------

-- Gaseosa: 240 unidades en el deposito principal. Producto simple, sin desglose.
INSERT INTO existencia (id_producto, id_deposito, cantidad)
SELECT p.id_producto, d.id_deposito, 240
FROM producto p, deposito d
WHERE p.codigo = 'DEMO-GAS500' AND d.codigo = 'DEMO-DEP-PRINCIPAL';

INSERT INTO movimiento_inventario (id_producto, id_deposito, id_sucursal, tipo, cantidad_base,
    saldo_resultante, id_presentacion, cantidad_original, factor_aplicado, observacion,
    fecha_documento, id_usuario)
SELECT p.id_producto, d.id_deposito, d.id_sucursal, 'INGRESO', 240, 240,
       pr.id_presentacion, 10, 24, 'Carga inicial de demostracion', NOW(), u.id_usuario
FROM producto p, deposito d, presentacion pr, usuarios u
WHERE p.codigo = 'DEMO-GAS500' AND d.codigo = 'DEMO-DEP-PRINCIPAL'
  AND pr.sku = 'DEMO-GAS500-C24' AND u.nombre_usuario = 'Admin27';

-- Chicles: 2 cajas cerradas = 400 unidades.
INSERT INTO existencia (id_producto, id_deposito, cantidad)
SELECT p.id_producto, d.id_deposito, 400
FROM producto p, deposito d
WHERE p.codigo = 'DEMO-CHIC' AND d.codigo = 'DEMO-DEP-PRINCIPAL';

INSERT INTO existencia_empaque (id_producto, id_deposito, id_presentacion, estado, cantidad)
SELECT p.id_producto, d.id_deposito, pr.id_presentacion, 'CERRADO', 2
FROM producto p, deposito d, presentacion pr
WHERE p.codigo = 'DEMO-CHIC' AND d.codigo = 'DEMO-DEP-PRINCIPAL' AND pr.sku = 'DEMO-CHIC-C200';

INSERT INTO movimiento_inventario (id_producto, id_deposito, id_sucursal, tipo, cantidad_base,
    saldo_resultante, id_presentacion, cantidad_original, factor_aplicado, observacion,
    fecha_documento, id_usuario)
SELECT p.id_producto, d.id_deposito, d.id_sucursal, 'INGRESO', 400, 400,
       pr.id_presentacion, 2, 200, 'Carga inicial de demostracion', NOW(), u.id_usuario
FROM producto p, deposito d, presentacion pr, usuarios u
WHERE p.codigo = 'DEMO-CHIC' AND d.codigo = 'DEMO-DEP-PRINCIPAL'
  AND pr.sku = 'DEMO-CHIC-C200' AND u.nombre_usuario = 'Admin27';

-- Almendras: 3 bolsas de 25 kg = 75 kg. Una ya abierta, para ver el remanente.
INSERT INTO existencia (id_producto, id_deposito, cantidad)
SELECT p.id_producto, d.id_deposito, 75
FROM producto p, deposito d
WHERE p.codigo = 'DEMO-ALME' AND d.codigo = 'DEMO-DEP-PRINCIPAL';

INSERT INTO contenedor_granel (id_producto, id_deposito, id_presentacion, contenido_inicial, remanente, estado)
SELECT p.id_producto, d.id_deposito, pr.id_presentacion, 25, 25, 'CERRADO'
FROM producto p, deposito d, presentacion pr, generate_series(1, 2)
WHERE p.codigo = 'DEMO-ALME' AND d.codigo = 'DEMO-DEP-PRINCIPAL' AND pr.sku = 'DEMO-ALME-B25';

INSERT INTO contenedor_granel (id_producto, id_deposito, id_presentacion, contenido_inicial, remanente, estado)
SELECT p.id_producto, d.id_deposito, pr.id_presentacion, 25, 25, 'ABIERTO'
FROM producto p, deposito d, presentacion pr
WHERE p.codigo = 'DEMO-ALME' AND d.codigo = 'DEMO-DEP-PRINCIPAL' AND pr.sku = 'DEMO-ALME-B25';

INSERT INTO movimiento_inventario (id_producto, id_deposito, id_sucursal, tipo, cantidad_base,
    saldo_resultante, id_presentacion, cantidad_original, factor_aplicado, observacion,
    fecha_documento, id_usuario)
SELECT p.id_producto, d.id_deposito, d.id_sucursal, 'INGRESO', 75, 75,
       pr.id_presentacion, 3, 25, 'Carga inicial de demostracion', NOW(), u.id_usuario
FROM producto p, deposito d, presentacion pr, usuarios u
WHERE p.codigo = 'DEMO-ALME' AND d.codigo = 'DEMO-DEP-PRINCIPAL'
  AND pr.sku = 'DEMO-ALME-B25' AND u.nombre_usuario = 'Admin27';

COMMIT;
