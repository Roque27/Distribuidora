-- V008: Catalogo maestro de productos (US011)
-- Base de datos: PostgreSQL
--
-- Tipos numericos segun la decision D001:
--   cantidades NUMERIC(18,3), factores de conversion NUMERIC(18,6).
--
-- Los codigos y SKU escritos por el usuario se normalizan en la aplicacion
-- (recorte y colapso de espacios internos) y su unicidad se garantiza aqui
-- mediante indices funcionales que ademas ignoran mayusculas.
--
-- Las reglas que cruzan tablas no se expresan como CHECK porque no admiten
-- joins: compatibilidad entre tipo fisico y tipo de medicion de la unidad base,
-- profundidad maxima de tres niveles y ausencia de ciclos en categorias se
-- validan en el servicio de dominio.

CREATE TABLE IF NOT EXISTS tipo_medicion (
    id_tipo_medicion    SERIAL          PRIMARY KEY,
    codigo              VARCHAR(20)     NOT NULL UNIQUE,
    nombre              VARCHAR(50)     NOT NULL,
    activo              BOOLEAN         NOT NULL DEFAULT TRUE,
    fecha_alta          TIMESTAMPTZ     NOT NULL DEFAULT NOW(),
    fecha_modificacion  TIMESTAMPTZ     NULL
);

CREATE TABLE IF NOT EXISTS unidad_medida (
    id_unidad           SERIAL          PRIMARY KEY,
    id_tipo_medicion    INTEGER         NOT NULL,
    codigo              VARCHAR(20)     NOT NULL UNIQUE,
    nombre              VARCHAR(50)     NOT NULL,
    simbolo             VARCHAR(10)     NOT NULL,
    factor              NUMERIC(18,6)   NOT NULL,
    decimales           SMALLINT        NOT NULL,
    es_referencia       BOOLEAN         NOT NULL DEFAULT FALSE,
    activo              BOOLEAN         NOT NULL DEFAULT TRUE,
    fecha_alta          TIMESTAMPTZ     NOT NULL DEFAULT NOW(),
    fecha_modificacion  TIMESTAMPTZ     NULL,

    CONSTRAINT fk_unidad_medida_tipo
        FOREIGN KEY (id_tipo_medicion)
        REFERENCES tipo_medicion (id_tipo_medicion)
        ON UPDATE RESTRICT
        ON DELETE RESTRICT,
    CONSTRAINT ck_unidad_medida_factor
        CHECK (factor > 0),
    CONSTRAINT ck_unidad_medida_decimales
        CHECK (decimales BETWEEN 0 AND 3),
    CONSTRAINT ck_unidad_medida_referencia
        CHECK (NOT es_referencia OR factor = 1)
);

-- Cada tipo de medicion tiene exactamente una unidad de referencia. Marcarla
-- aqui evita una clave foranea circular entre tipo_medicion y unidad_medida.
CREATE UNIQUE INDEX IF NOT EXISTS idx_unidad_medida_referencia
    ON unidad_medida (id_tipo_medicion)
    WHERE es_referencia;

CREATE TABLE IF NOT EXISTS categoria (
    id_categoria        SERIAL          PRIMARY KEY,
    codigo              VARCHAR(50)     NOT NULL,
    nombre              VARCHAR(100)    NOT NULL,
    id_categoria_padre  INTEGER         NULL,
    activo              BOOLEAN         NOT NULL DEFAULT TRUE,
    fecha_alta          TIMESTAMPTZ     NOT NULL DEFAULT NOW(),
    fecha_modificacion  TIMESTAMPTZ     NULL,

    CONSTRAINT fk_categoria_padre
        FOREIGN KEY (id_categoria_padre)
        REFERENCES categoria (id_categoria)
        ON UPDATE RESTRICT
        ON DELETE RESTRICT,
    CONSTRAINT ck_categoria_sin_autorreferencia
        CHECK (id_categoria_padre IS NULL OR id_categoria_padre <> id_categoria)
);

CREATE UNIQUE INDEX IF NOT EXISTS idx_categoria_codigo
    ON categoria (UPPER(TRIM(codigo)));

CREATE INDEX IF NOT EXISTS idx_categoria_padre
    ON categoria (id_categoria_padre);

CREATE TABLE IF NOT EXISTS marca (
    id_marca            SERIAL          PRIMARY KEY,
    codigo              VARCHAR(50)     NOT NULL,
    nombre              VARCHAR(100)    NOT NULL,
    activo              BOOLEAN         NOT NULL DEFAULT TRUE,
    fecha_alta          TIMESTAMPTZ     NOT NULL DEFAULT NOW(),
    fecha_modificacion  TIMESTAMPTZ     NULL
);

CREATE UNIQUE INDEX IF NOT EXISTS idx_marca_codigo
    ON marca (UPPER(TRIM(codigo)));

CREATE TABLE IF NOT EXISTS producto (
    id_producto             SERIAL          PRIMARY KEY,
    codigo                  VARCHAR(50)     NOT NULL,
    nombre                  VARCHAR(200)    NOT NULL,
    id_categoria            INTEGER         NOT NULL,
    id_marca                INTEGER         NULL,
    id_unidad_base          INTEGER         NOT NULL,
    tipo_fisico             VARCHAR(25)     NOT NULL,
    comprable               BOOLEAN         NOT NULL DEFAULT FALSE,
    vendible                BOOLEAN         NOT NULL DEFAULT FALSE,
    elaborable              BOOLEAN         NOT NULL DEFAULT FALSE,
    estado                  VARCHAR(10)     NOT NULL DEFAULT 'BORRADOR',
    venta_granel            BOOLEAN         NOT NULL DEFAULT FALSE,
    cantidad_minima_venta   NUMERIC(18,3)   NULL,
    incremento_venta        NUMERIC(18,3)   NULL,
    fecha_alta              TIMESTAMPTZ     NOT NULL DEFAULT NOW(),
    fecha_modificacion      TIMESTAMPTZ     NULL,
    fecha_baja              TIMESTAMPTZ     NULL,

    CONSTRAINT fk_producto_categoria
        FOREIGN KEY (id_categoria)
        REFERENCES categoria (id_categoria)
        ON UPDATE RESTRICT
        ON DELETE RESTRICT,
    CONSTRAINT fk_producto_marca
        FOREIGN KEY (id_marca)
        REFERENCES marca (id_marca)
        ON UPDATE RESTRICT
        ON DELETE RESTRICT,
    CONSTRAINT fk_producto_unidad_base
        FOREIGN KEY (id_unidad_base)
        REFERENCES unidad_medida (id_unidad)
        ON UPDATE RESTRICT
        ON DELETE RESTRICT,
    CONSTRAINT ck_producto_tipo_fisico
        CHECK (tipo_fisico IN ('SIMPLE', 'UNITARIO_EMPAQUETADO', 'GRANEL')),
    CONSTRAINT ck_producto_estado
        CHECK (estado IN ('BORRADOR', 'ACTIVO', 'INACTIVO')),
    -- Un borrador puede estar incompleto; un producto activo no.
    CONSTRAINT ck_producto_capacidad_activa
        CHECK (estado <> 'ACTIVO' OR comprable OR vendible OR elaborable),
    CONSTRAINT ck_producto_venta_granel
        CHECK (
            NOT venta_granel
            OR (
                cantidad_minima_venta IS NOT NULL
                AND cantidad_minima_venta > 0
                AND incremento_venta IS NOT NULL
                AND incremento_venta > 0
            )
        )
);

CREATE UNIQUE INDEX IF NOT EXISTS idx_producto_codigo
    ON producto (UPPER(TRIM(codigo)));

CREATE INDEX IF NOT EXISTS idx_producto_nombre
    ON producto (LOWER(nombre));

CREATE INDEX IF NOT EXISTS idx_producto_categoria
    ON producto (id_categoria);

CREATE INDEX IF NOT EXISTS idx_producto_marca
    ON producto (id_marca);

CREATE INDEX IF NOT EXISTS idx_producto_estado
    ON producto (estado);

CREATE TABLE IF NOT EXISTS presentacion (
    id_presentacion         SERIAL          PRIMARY KEY,
    id_producto             INTEGER         NOT NULL,
    sku                     VARCHAR(50)     NOT NULL,
    nombre                  VARCHAR(200)    NOT NULL,
    nivel                   VARCHAR(15)     NULL,
    cantidad_contenida      NUMERIC(18,6)   NOT NULL,
    id_unidad_contenida     INTEGER         NOT NULL,
    factor_base             NUMERIC(18,6)   NOT NULL,
    habilitada_compra       BOOLEAN         NOT NULL DEFAULT FALSE,
    habilitada_venta        BOOLEAN         NOT NULL DEFAULT FALSE,
    es_base                 BOOLEAN         NOT NULL DEFAULT FALSE,
    contenedor_reposicion   BOOLEAN         NOT NULL DEFAULT FALSE,
    controla_cerrada        BOOLEAN         NOT NULL DEFAULT FALSE,
    permite_apertura        BOOLEAN         NOT NULL DEFAULT FALSE,
    activo                  BOOLEAN         NOT NULL DEFAULT TRUE,
    fecha_alta              TIMESTAMPTZ     NOT NULL DEFAULT NOW(),
    fecha_modificacion      TIMESTAMPTZ     NULL,
    fecha_baja              TIMESTAMPTZ     NULL,

    CONSTRAINT fk_presentacion_producto
        FOREIGN KEY (id_producto)
        REFERENCES producto (id_producto)
        ON UPDATE RESTRICT
        ON DELETE RESTRICT,
    CONSTRAINT fk_presentacion_unidad_contenida
        FOREIGN KEY (id_unidad_contenida)
        REFERENCES unidad_medida (id_unidad)
        ON UPDATE RESTRICT
        ON DELETE RESTRICT,
    CONSTRAINT ck_presentacion_cantidad
        CHECK (cantidad_contenida > 0),
    CONSTRAINT ck_presentacion_factor
        CHECK (factor_base > 0),
    CONSTRAINT ck_presentacion_nivel
        CHECK (nivel IS NULL OR nivel IN ('CAJA', 'BLISTER', 'UNIDAD')),
    -- La presentacion base representa exactamente una unidad base comercial.
    CONSTRAINT ck_presentacion_base_factor
        CHECK (NOT es_base OR factor_base = 1)
);

CREATE UNIQUE INDEX IF NOT EXISTS idx_presentacion_sku
    ON presentacion (UPPER(TRIM(sku)));

CREATE UNIQUE INDEX IF NOT EXISTS idx_presentacion_base_por_producto
    ON presentacion (id_producto)
    WHERE es_base;

CREATE INDEX IF NOT EXISTS idx_presentacion_producto
    ON presentacion (id_producto);

CREATE INDEX IF NOT EXISTS idx_presentacion_venta
    ON presentacion (id_producto)
    WHERE habilitada_venta;

CREATE INDEX IF NOT EXISTS idx_presentacion_compra
    ON presentacion (id_producto)
    WHERE habilitada_compra;

-- La clave primaria sobre el padre limita cada presentacion a un unico tipo de
-- contenido. Es lo que impide modelar kits de productos diferentes.
CREATE TABLE IF NOT EXISTS composicion_presentacion (
    id_presentacion_padre   INTEGER         PRIMARY KEY,
    id_presentacion_hija    INTEGER         NOT NULL,
    cantidad                NUMERIC(18,6)   NOT NULL,
    fecha_alta              TIMESTAMPTZ     NOT NULL DEFAULT NOW(),
    fecha_modificacion      TIMESTAMPTZ     NULL,

    CONSTRAINT fk_composicion_padre
        FOREIGN KEY (id_presentacion_padre)
        REFERENCES presentacion (id_presentacion)
        ON UPDATE RESTRICT
        ON DELETE RESTRICT,
    CONSTRAINT fk_composicion_hija
        FOREIGN KEY (id_presentacion_hija)
        REFERENCES presentacion (id_presentacion)
        ON UPDATE RESTRICT
        ON DELETE RESTRICT,
    CONSTRAINT ck_composicion_cantidad
        CHECK (cantidad > 0),
    CONSTRAINT ck_composicion_sin_autorreferencia
        CHECK (id_presentacion_padre <> id_presentacion_hija)
);

CREATE INDEX IF NOT EXISTS idx_composicion_hija
    ON composicion_presentacion (id_presentacion_hija);

-- Un codigo de barras identifica una sola presentacion y no se reutiliza, ni
-- siquiera despues de inactivarlo: el indice unico alcanza a las filas activas
-- e inactivas.
CREATE TABLE IF NOT EXISTS codigo_barras (
    id_codigo_barras    SERIAL          PRIMARY KEY,
    id_presentacion     INTEGER         NOT NULL,
    codigo              VARCHAR(64)     NOT NULL,
    activo              BOOLEAN         NOT NULL DEFAULT TRUE,
    fecha_alta          TIMESTAMPTZ     NOT NULL DEFAULT NOW(),
    fecha_baja          TIMESTAMPTZ     NULL,

    CONSTRAINT fk_codigo_barras_presentacion
        FOREIGN KEY (id_presentacion)
        REFERENCES presentacion (id_presentacion)
        ON UPDATE RESTRICT
        ON DELETE RESTRICT
);

CREATE UNIQUE INDEX IF NOT EXISTS idx_codigo_barras_codigo
    ON codigo_barras (UPPER(TRIM(codigo)));

CREATE INDEX IF NOT EXISTS idx_codigo_barras_presentacion
    ON codigo_barras (id_presentacion);
