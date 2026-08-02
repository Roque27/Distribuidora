-- V012: Proveedores, ordenes de compra y recepciones (US013)
-- Base de datos: PostgreSQL
--
-- Numeracion segun la decision D006: una secuencia por tipo de documento, con
-- huecos admitidos. No se serializa la creacion de documentos para evitar
-- saltos: una transaccion abortada consume un numero y eso es aceptable porque
-- no hay facturacion fiscal en el alcance.

CREATE SEQUENCE IF NOT EXISTS seq_orden_compra;
CREATE SEQUENCE IF NOT EXISTS seq_recepcion;

CREATE TABLE IF NOT EXISTS proveedor (
    id_proveedor            SERIAL          PRIMARY KEY,
    codigo                  VARCHAR(50)     NOT NULL,
    razon_social            VARCHAR(200)    NOT NULL,
    identificacion_fiscal   VARCHAR(50)     NULL,
    contacto_nombre         VARCHAR(150)    NULL,
    contacto_telefono       VARCHAR(50)     NULL,
    contacto_email          VARCHAR(255)    NULL,
    activo                  BOOLEAN         NOT NULL DEFAULT TRUE,
    fecha_alta              TIMESTAMPTZ     NOT NULL DEFAULT NOW(),
    fecha_modificacion      TIMESTAMPTZ     NULL
);

CREATE UNIQUE INDEX IF NOT EXISTS idx_proveedor_codigo
    ON proveedor (UPPER(TRIM(codigo)));

-- Una identificacion fiscal no puede pertenecer a dos proveedores activos. El
-- indice parcial permite que un proveedor inactivo conserve la suya, que es lo
-- que hace falta para no perder el historial.
CREATE UNIQUE INDEX IF NOT EXISTS idx_proveedor_identificacion_activa
    ON proveedor (UPPER(TRIM(identificacion_fiscal)))
    WHERE activo AND identificacion_fiscal IS NOT NULL;

-- Codigo con el que el proveedor identifica un producto o una presentacion.
CREATE TABLE IF NOT EXISTS proveedor_producto (
    id_proveedor        INTEGER         NOT NULL,
    id_producto         INTEGER         NOT NULL,
    id_presentacion     INTEGER         NULL,
    codigo_proveedor    VARCHAR(100)    NOT NULL,
    fecha_alta          TIMESTAMPTZ     NOT NULL DEFAULT NOW(),

    CONSTRAINT fk_proveedor_producto_proveedor
        FOREIGN KEY (id_proveedor) REFERENCES proveedor (id_proveedor)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_proveedor_producto_producto
        FOREIGN KEY (id_producto) REFERENCES producto (id_producto)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_proveedor_producto_presentacion
        FOREIGN KEY (id_presentacion) REFERENCES presentacion (id_presentacion)
        ON UPDATE RESTRICT ON DELETE RESTRICT
);

CREATE UNIQUE INDEX IF NOT EXISTS idx_proveedor_producto
    ON proveedor_producto (id_proveedor, id_producto, COALESCE(id_presentacion, 0));

CREATE TABLE IF NOT EXISTS orden_compra (
    id_orden            SERIAL          PRIMARY KEY,
    numero              VARCHAR(30)     NOT NULL UNIQUE,
    id_proveedor        INTEGER         NOT NULL,
    id_sucursal         INTEGER         NOT NULL,
    estado              VARCHAR(20)     NOT NULL DEFAULT 'BORRADOR',
    total               NUMERIC(18,2)   NOT NULL DEFAULT 0,
    observacion         VARCHAR(500)    NULL,
    fecha_documento     TIMESTAMPTZ     NOT NULL DEFAULT NOW(),
    fecha_emision       TIMESTAMPTZ     NULL,
    fecha_cierre        TIMESTAMPTZ     NULL,
    id_usuario          INTEGER         NOT NULL,

    CONSTRAINT fk_orden_proveedor
        FOREIGN KEY (id_proveedor) REFERENCES proveedor (id_proveedor)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_orden_sucursal
        FOREIGN KEY (id_sucursal) REFERENCES sucursal (id_sucursal)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_orden_usuario
        FOREIGN KEY (id_usuario) REFERENCES usuarios (id_usuario)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT ck_orden_estado
        CHECK (estado IN ('BORRADOR', 'EMITIDA', 'RECIBIDA_PARCIAL', 'RECIBIDA', 'CANCELADA')),
    CONSTRAINT ck_orden_total CHECK (total >= 0),
    -- Una orden emitida siempre tiene fecha de emision, y un borrador nunca.
    CONSTRAINT ck_orden_emision
        CHECK ((estado = 'BORRADOR') = (fecha_emision IS NULL))
);

CREATE INDEX IF NOT EXISTS idx_orden_proveedor ON orden_compra (id_proveedor);
CREATE INDEX IF NOT EXISTS idx_orden_sucursal_estado ON orden_compra (id_sucursal, estado);

-- El renglon conserva una instantanea de lo que se ordeno. Un cambio posterior
-- en el catalogo no reescribe lo que se pidio ni a que costo.
CREATE TABLE IF NOT EXISTS orden_compra_renglon (
    id_renglon              SERIAL          PRIMARY KEY,
    id_orden                INTEGER         NOT NULL,
    id_producto             INTEGER         NOT NULL,
    id_presentacion         INTEGER         NOT NULL,
    cantidad                NUMERIC(18,6)   NOT NULL,
    cantidad_recibida       NUMERIC(18,6)   NOT NULL DEFAULT 0,
    costo_unitario          NUMERIC(18,2)   NOT NULL,
    subtotal                NUMERIC(18,2)   NOT NULL,
    codigo_producto         VARCHAR(50)     NULL,
    nombre_producto         VARCHAR(200)    NULL,
    sku_presentacion        VARCHAR(50)     NULL,
    nombre_presentacion     VARCHAR(200)    NULL,
    factor_aplicado         NUMERIC(18,6)   NULL,

    CONSTRAINT fk_renglon_orden
        FOREIGN KEY (id_orden) REFERENCES orden_compra (id_orden)
        ON UPDATE RESTRICT ON DELETE CASCADE,
    CONSTRAINT fk_renglon_producto
        FOREIGN KEY (id_producto) REFERENCES producto (id_producto)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_renglon_presentacion
        FOREIGN KEY (id_presentacion) REFERENCES presentacion (id_presentacion)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT ck_renglon_cantidad CHECK (cantidad > 0),
    CONSTRAINT ck_renglon_costo CHECK (costo_unitario >= 0),
    CONSTRAINT ck_renglon_subtotal CHECK (subtotal >= 0),
    -- Nunca se recibe mas de lo solicitado: el excedente va por recepcion
    -- directa vinculada, para que las dos partes queden auditables aparte.
    CONSTRAINT ck_renglon_recibida
        CHECK (cantidad_recibida >= 0 AND cantidad_recibida <= cantidad)
);

CREATE INDEX IF NOT EXISTS idx_renglon_orden ON orden_compra_renglon (id_orden);

CREATE TABLE IF NOT EXISTS recepcion (
    id_recepcion        SERIAL          PRIMARY KEY,
    numero              VARCHAR(30)     NOT NULL UNIQUE,
    id_orden            INTEGER         NULL,
    id_proveedor        INTEGER         NOT NULL,
    id_sucursal         INTEGER         NOT NULL,
    id_deposito         INTEGER         NOT NULL,
    numero_remito       VARCHAR(50)     NULL,
    fecha_remito        DATE            NULL,
    es_directa          BOOLEAN         NOT NULL DEFAULT FALSE,
    motivo              VARCHAR(300)    NULL,
    observacion         VARCHAR(500)    NULL,
    id_recepcion_origen INTEGER         NULL,
    fecha_confirmacion  TIMESTAMPTZ     NOT NULL DEFAULT NOW(),
    id_usuario          INTEGER         NOT NULL,

    CONSTRAINT fk_recepcion_orden
        FOREIGN KEY (id_orden) REFERENCES orden_compra (id_orden)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_recepcion_proveedor
        FOREIGN KEY (id_proveedor) REFERENCES proveedor (id_proveedor)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_recepcion_sucursal
        FOREIGN KEY (id_sucursal) REFERENCES sucursal (id_sucursal)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_recepcion_deposito
        FOREIGN KEY (id_deposito) REFERENCES deposito (id_deposito)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_recepcion_origen
        FOREIGN KEY (id_recepcion_origen) REFERENCES recepcion (id_recepcion)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_recepcion_usuario
        FOREIGN KEY (id_usuario) REFERENCES usuarios (id_usuario)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    -- Una recepcion contra orden tiene orden; una directa no, y exige motivo.
    CONSTRAINT ck_recepcion_directa
        CHECK (
            (es_directa AND id_orden IS NULL AND motivo IS NOT NULL)
            OR (NOT es_directa AND id_orden IS NOT NULL))
);

CREATE INDEX IF NOT EXISTS idx_recepcion_orden ON recepcion (id_orden);
CREATE INDEX IF NOT EXISTS idx_recepcion_remito ON recepcion (id_proveedor, numero_remito);

CREATE TABLE IF NOT EXISTS recepcion_renglon (
    id_renglon_recepcion    SERIAL          PRIMARY KEY,
    id_recepcion            INTEGER         NOT NULL,
    id_orden_renglon        INTEGER         NULL,
    id_producto             INTEGER         NOT NULL,
    id_presentacion         INTEGER         NOT NULL,
    cantidad_recibida       NUMERIC(18,6)   NOT NULL,
    cantidad_rechazada      NUMERIC(18,6)   NOT NULL DEFAULT 0,
    costo_unitario_real     NUMERIC(18,2)   NULL,
    motivo_diferencia       VARCHAR(300)    NULL,
    id_movimiento           BIGINT          NULL,

    CONSTRAINT fk_recepcion_renglon_recepcion
        FOREIGN KEY (id_recepcion) REFERENCES recepcion (id_recepcion)
        ON UPDATE RESTRICT ON DELETE CASCADE,
    CONSTRAINT fk_recepcion_renglon_orden
        FOREIGN KEY (id_orden_renglon) REFERENCES orden_compra_renglon (id_renglon)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_recepcion_renglon_producto
        FOREIGN KEY (id_producto) REFERENCES producto (id_producto)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_recepcion_renglon_presentacion
        FOREIGN KEY (id_presentacion) REFERENCES presentacion (id_presentacion)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_recepcion_renglon_movimiento
        FOREIGN KEY (id_movimiento) REFERENCES movimiento_inventario (id_movimiento)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT ck_recepcion_renglon_cantidad CHECK (cantidad_recibida > 0),
    CONSTRAINT ck_recepcion_renglon_rechazada CHECK (cantidad_rechazada >= 0),
    -- Un costo distinto del ordenado no se acepta sin explicacion.
    CONSTRAINT ck_recepcion_renglon_motivo
        CHECK (costo_unitario_real IS NULL OR motivo_diferencia IS NOT NULL)
);

CREATE INDEX IF NOT EXISTS idx_recepcion_renglon_recepcion
    ON recepcion_renglon (id_recepcion);
