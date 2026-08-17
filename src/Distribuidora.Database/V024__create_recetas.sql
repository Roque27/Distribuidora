-- V024: Recetas versionadas de productos elaborables (US018)
-- Base de datos: PostgreSQL
--
-- Hasta hoy el stock solo entraba por compra. Un producto que la casa fabrica
-- no tenia forma de existir: la receta es lo que dice con que se hace y cuanto
-- rinde, y la orden de produccion de V025 es lo que lo fabrica.
--
-- La receta se versiona y no se edita. Una orden guarda la version que uso, y
-- si la version pudiera cambiar despues, esa orden pasaria a decir que consumio
-- algo distinto de lo que consumio. Modificar una receta activa crea otra
-- version; la anterior queda inactiva con su vigencia cerrada.
--
-- La cantidad esperada de salida va en la unidad base del producto terminado.
-- Con eso, la regla de negocio que pide que una receta de unidades declare su
-- rendimiento en unidades y una de kilogramos en masa no es una validacion que
-- haya que escribir: es una consecuencia de donde vive el dato. Esta historia no
-- convierte entre unidades y peso en ningun punto.

-- La receta es la identidad: un producto elaborable tiene una, y su historia son
-- las versiones. No lleva estado propio a proposito -- "esta activa" es tener una
-- version activa, y guardarlo dos veces obliga a mantenerlos de acuerdo.
CREATE TABLE IF NOT EXISTS receta (
    id_receta       SERIAL          PRIMARY KEY,
    id_producto     INTEGER         NOT NULL,
    id_usuario      INTEGER         NOT NULL,
    fecha_alta      TIMESTAMPTZ     NOT NULL DEFAULT NOW(),

    CONSTRAINT fk_receta_producto
        FOREIGN KEY (id_producto) REFERENCES producto (id_producto)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_receta_usuario
        FOREIGN KEY (id_usuario) REFERENCES usuarios (id_usuario)
        ON UPDATE RESTRICT ON DELETE RESTRICT,

    -- Un producto tiene una sola receta. Dos formulas distintas para el mismo
    -- producto serian dos productos, o una version de la otra.
    CONSTRAINT uq_receta_producto UNIQUE (id_producto)
);

CREATE TABLE IF NOT EXISTS receta_version (
    id_receta_version   SERIAL          PRIMARY KEY,
    id_receta           INTEGER         NOT NULL,

    -- Arranca en uno y sube con cada version nueva de la misma receta.
    version             INTEGER         NOT NULL,

    estado              VARCHAR(10)     NOT NULL DEFAULT 'BORRADOR',

    -- Cuanto rinde un lote, en la unidad base del producto terminado.
    cantidad_salida     NUMERIC(18,3)   NOT NULL,

    -- Minimo e incremento de fabricacion. Una orden solo puede pedir cantidades
    -- que respeten los dos: escalar a la mitad de lo que la mezcla permite no es
    -- una decision de software.
    cantidad_minima     NUMERIC(18,3)   NOT NULL,
    incremento          NUMERIC(18,3)   NOT NULL,

    -- La vigencia se abre al activar y se cierra al desactivar. Una version en
    -- borrador todavia no rige nada, asi que no tiene ninguna de las dos.
    vigencia_desde      TIMESTAMPTZ     NULL,
    vigencia_hasta      TIMESTAMPTZ     NULL,

    id_usuario          INTEGER         NOT NULL,
    fecha_alta          TIMESTAMPTZ     NOT NULL DEFAULT NOW(),
    fecha_estado        TIMESTAMPTZ     NULL,

    CONSTRAINT fk_receta_version_receta
        FOREIGN KEY (id_receta) REFERENCES receta (id_receta)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_receta_version_usuario
        FOREIGN KEY (id_usuario) REFERENCES usuarios (id_usuario)
        ON UPDATE RESTRICT ON DELETE RESTRICT,

    CONSTRAINT ck_receta_version_estado
        CHECK (estado IN ('BORRADOR', 'ACTIVA', 'INACTIVA')),
    CONSTRAINT ck_receta_version_numero CHECK (version > 0),
    CONSTRAINT ck_receta_version_salida CHECK (cantidad_salida > 0),

    -- El minimo tiene que ser fabricable y el incremento tiene que avanzar. Un
    -- incremento cero dejaria una sola cantidad posible y lo diria de la forma
    -- mas confusa disponible.
    CONSTRAINT ck_receta_version_minimo CHECK (cantidad_minima > 0),
    CONSTRAINT ck_receta_version_incremento CHECK (incremento > 0),

    -- Una version activa rige desde algun momento; una inactiva dejo de regir en
    -- alguno. Sin esto, una receta retirada seria indistinguible de una que nunca
    -- se uso.
    CONSTRAINT ck_receta_version_vigencia CHECK (
        (estado = 'BORRADOR' AND vigencia_desde IS NULL AND vigencia_hasta IS NULL)
        OR (estado = 'ACTIVA' AND vigencia_desde IS NOT NULL AND vigencia_hasta IS NULL)
        OR (estado = 'INACTIVA' AND vigencia_desde IS NOT NULL AND vigencia_hasta IS NOT NULL))
);

-- Una sola version activa por receta. Dos activas dejarian a quien crea una
-- orden eligiendo entre dos formulas del mismo producto sin ningun criterio para
-- decidir, que es justo lo que el versionado evita.
CREATE UNIQUE INDEX IF NOT EXISTS idx_receta_version_activa
    ON receta_version (id_receta)
    WHERE estado = 'ACTIVA';

CREATE UNIQUE INDEX IF NOT EXISTS idx_receta_version_numero
    ON receta_version (id_receta, version);

CREATE TABLE IF NOT EXISTS receta_insumo (
    id_receta_insumo    SERIAL          PRIMARY KEY,
    id_receta_version   INTEGER         NOT NULL,
    id_producto         INTEGER         NOT NULL,

    -- En la unidad base del insumo, como los movimientos de US012. Es la
    -- cantidad para un lote entero: la orden la escala.
    cantidad_base       NUMERIC(18,3)   NOT NULL,

    CONSTRAINT fk_receta_insumo_version
        FOREIGN KEY (id_receta_version) REFERENCES receta_version (id_receta_version)
        ON UPDATE RESTRICT ON DELETE CASCADE,
    CONSTRAINT fk_receta_insumo_producto
        FOREIGN KEY (id_producto) REFERENCES producto (id_producto)
        ON UPDATE RESTRICT ON DELETE RESTRICT,

    CONSTRAINT ck_receta_insumo_cantidad CHECK (cantidad_base > 0),

    -- Un insumo se declara una vez con su cantidad total. Dos renglones del
    -- mismo producto obligarian a sumar antes de poder reservar, y el dia que
    -- alguien lea uno solo reservara de menos.
    CONSTRAINT uq_receta_insumo UNIQUE (id_receta_version, id_producto)
);

CREATE INDEX IF NOT EXISTS idx_receta_insumo_version
    ON receta_insumo (id_receta_version);

-- El acceso de la deteccion de ciclos: desde un insumo, que recetas lo usan.
CREATE INDEX IF NOT EXISTS idx_receta_insumo_producto
    ON receta_insumo (id_producto);

-- Que el insumo no sea el producto terminado de su propia receta, y que sea un
-- producto elaborable el que tenga receta, se comprueban en la aplicacion: las
-- dos necesitan mirar otra tabla y una restriccion de tabla no puede. El ciclo
-- indirecto -- A usa B, B usa A -- se comprueba al activar, que es cuando la
-- version pasa a poder usarse.
