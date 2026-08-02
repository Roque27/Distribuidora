-- V010: Empresa, sucursales, depositos, existencias y movimientos (US012)
-- Base de datos: PostgreSQL
--
-- Tipos numericos segun la decision D001: cantidades NUMERIC(18,3) y factores
-- NUMERIC(18,6).
--
-- Las reglas que cruzan tablas se validan en el servicio de dominio: que el
-- deposito de destino pertenezca a la misma sucursal, que la presentacion sea
-- del producto movido y que la composicion fisica concilie con la cantidad
-- base. Un CHECK no admite joins.

-- Una sola empresa por instalacion. El CHECK sobre la clave primaria lo
-- garantiza sin trigger: no hay forma de insertar una segunda fila.
CREATE TABLE IF NOT EXISTS empresa (
    id_empresa              INTEGER         PRIMARY KEY,
    razon_social            VARCHAR(200)    NOT NULL,
    identificacion_fiscal   VARCHAR(50)     NULL,
    domicilio               VARCHAR(300)    NULL,
    moneda                  VARCHAR(3)      NOT NULL,
    zona_horaria            VARCHAR(60)     NOT NULL,
    fecha_alta              TIMESTAMPTZ     NOT NULL DEFAULT NOW(),
    fecha_modificacion      TIMESTAMPTZ     NULL,

    CONSTRAINT ck_empresa_unica CHECK (id_empresa = 1)
);

CREATE TABLE IF NOT EXISTS sucursal (
    id_sucursal         SERIAL          PRIMARY KEY,
    codigo              VARCHAR(50)     NOT NULL,
    nombre              VARCHAR(150)    NOT NULL,
    activo              BOOLEAN         NOT NULL DEFAULT TRUE,
    fecha_alta          TIMESTAMPTZ     NOT NULL DEFAULT NOW(),
    fecha_modificacion  TIMESTAMPTZ     NULL
);

CREATE UNIQUE INDEX IF NOT EXISTS idx_sucursal_codigo
    ON sucursal (UPPER(TRIM(codigo)));

-- Alcance operativo de los usuarios internos (decision D002). Se define aqui y
-- no en US015 porque las transferencias de esta historia y las ordenes de
-- compra de US013 ya lo necesitan.
CREATE TABLE IF NOT EXISTS usuario_sucursal (
    id_usuario          INTEGER         NOT NULL,
    id_sucursal         INTEGER         NOT NULL,
    es_predeterminada   BOOLEAN         NOT NULL DEFAULT FALSE,
    fecha_alta          TIMESTAMPTZ     NOT NULL DEFAULT NOW(),

    CONSTRAINT pk_usuario_sucursal PRIMARY KEY (id_usuario, id_sucursal),
    CONSTRAINT fk_usuario_sucursal_usuario
        FOREIGN KEY (id_usuario) REFERENCES usuarios (id_usuario)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_usuario_sucursal_sucursal
        FOREIGN KEY (id_sucursal) REFERENCES sucursal (id_sucursal)
        ON UPDATE RESTRICT ON DELETE RESTRICT
);

CREATE UNIQUE INDEX IF NOT EXISTS idx_usuario_sucursal_predeterminada
    ON usuario_sucursal (id_usuario)
    WHERE es_predeterminada;

CREATE TABLE IF NOT EXISTS deposito (
    id_deposito         SERIAL          PRIMARY KEY,
    id_sucursal         INTEGER         NOT NULL,
    codigo              VARCHAR(50)     NOT NULL,
    nombre              VARCHAR(150)    NOT NULL,
    es_predeterminado   BOOLEAN         NOT NULL DEFAULT FALSE,
    activo              BOOLEAN         NOT NULL DEFAULT TRUE,
    fecha_alta          TIMESTAMPTZ     NOT NULL DEFAULT NOW(),
    fecha_modificacion  TIMESTAMPTZ     NULL,

    CONSTRAINT fk_deposito_sucursal
        FOREIGN KEY (id_sucursal) REFERENCES sucursal (id_sucursal)
        ON UPDATE RESTRICT ON DELETE RESTRICT
);

-- El codigo de deposito es unico en toda la empresa, no por sucursal.
CREATE UNIQUE INDEX IF NOT EXISTS idx_deposito_codigo
    ON deposito (UPPER(TRIM(codigo)));

CREATE UNIQUE INDEX IF NOT EXISTS idx_deposito_predeterminado
    ON deposito (id_sucursal)
    WHERE es_predeterminado;

CREATE INDEX IF NOT EXISTS idx_deposito_sucursal
    ON deposito (id_sucursal);

CREATE TABLE IF NOT EXISTS motivo_ajuste (
    id_motivo           SERIAL          PRIMARY KEY,
    codigo              VARCHAR(50)     NOT NULL UNIQUE,
    nombre              VARCHAR(150)    NOT NULL,
    activo              BOOLEAN         NOT NULL DEFAULT TRUE,
    fecha_alta          TIMESTAMPTZ     NOT NULL DEFAULT NOW(),
    fecha_modificacion  TIMESTAMPTZ     NULL
);

-- Saldo por producto y deposito. No se edita: solo cambia como consecuencia de
-- un movimiento confirmado.
CREATE TABLE IF NOT EXISTS existencia (
    id_producto         INTEGER         NOT NULL,
    id_deposito         INTEGER         NOT NULL,
    cantidad            NUMERIC(18,3)   NOT NULL DEFAULT 0,
    fecha_modificacion  TIMESTAMPTZ     NOT NULL DEFAULT NOW(),

    CONSTRAINT pk_existencia PRIMARY KEY (id_producto, id_deposito),
    CONSTRAINT fk_existencia_producto
        FOREIGN KEY (id_producto) REFERENCES producto (id_producto)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_existencia_deposito
        FOREIGN KEY (id_deposito) REFERENCES deposito (id_deposito)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT ck_existencia_no_negativa CHECK (cantidad >= 0)
);

CREATE INDEX IF NOT EXISTS idx_existencia_deposito
    ON existencia (id_deposito);

-- Registro inmutable de cada variacion. Conserva la cantidad y la presentacion
-- originales junto al factor aplicado, para que un cambio posterior en el
-- catalogo no altere el historial.
CREATE TABLE IF NOT EXISTS movimiento_inventario (
    id_movimiento       BIGSERIAL       PRIMARY KEY,
    id_producto         INTEGER         NOT NULL,
    id_deposito         INTEGER         NOT NULL,
    id_sucursal         INTEGER         NOT NULL,
    tipo                VARCHAR(25)     NOT NULL,
    cantidad_base       NUMERIC(18,3)   NOT NULL,
    saldo_resultante    NUMERIC(18,3)   NOT NULL,
    id_presentacion     INTEGER         NULL,
    cantidad_original   NUMERIC(18,6)   NULL,
    factor_aplicado     NUMERIC(18,6)   NULL,
    id_motivo_ajuste    INTEGER         NULL,
    observacion         VARCHAR(500)    NULL,
    tipo_referencia     VARCHAR(30)     NULL,
    id_referencia       VARCHAR(64)     NULL,
    fecha_documento     TIMESTAMPTZ     NOT NULL,
    fecha_confirmacion  TIMESTAMPTZ     NOT NULL DEFAULT NOW(),
    id_usuario          INTEGER         NOT NULL,

    CONSTRAINT fk_movimiento_producto
        FOREIGN KEY (id_producto) REFERENCES producto (id_producto)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_movimiento_deposito
        FOREIGN KEY (id_deposito) REFERENCES deposito (id_deposito)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_movimiento_sucursal
        FOREIGN KEY (id_sucursal) REFERENCES sucursal (id_sucursal)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_movimiento_presentacion
        FOREIGN KEY (id_presentacion) REFERENCES presentacion (id_presentacion)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_movimiento_motivo
        FOREIGN KEY (id_motivo_ajuste) REFERENCES motivo_ajuste (id_motivo)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_movimiento_usuario
        FOREIGN KEY (id_usuario) REFERENCES usuarios (id_usuario)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT ck_movimiento_tipo
        CHECK (tipo IN (
            'INGRESO',
            'EGRESO',
            'AJUSTE',
            'TRANSFERENCIA_SALIDA',
            'TRANSFERENCIA_ENTRADA',
            'APERTURA')),
    -- Un ajuste puede sumar o restar; el resto siempre mueve una cantidad
    -- positiva y el tipo determina el signo.
    CONSTRAINT ck_movimiento_cantidad
        CHECK (tipo = 'AJUSTE' OR cantidad_base > 0),
    CONSTRAINT ck_movimiento_ajuste_no_nulo
        CHECK (tipo <> 'AJUSTE' OR cantidad_base <> 0),
    CONSTRAINT ck_movimiento_saldo
        CHECK (saldo_resultante >= 0),
    CONSTRAINT ck_movimiento_motivo_ajuste
        CHECK (tipo <> 'AJUSTE' OR id_motivo_ajuste IS NOT NULL),
    CONSTRAINT ck_movimiento_presentacion_completa
        CHECK (
            id_presentacion IS NULL
            OR (cantidad_original IS NOT NULL AND factor_aplicado IS NOT NULL))
);

CREATE INDEX IF NOT EXISTS idx_movimiento_producto_deposito
    ON movimiento_inventario (id_producto, id_deposito, id_movimiento);

CREATE INDEX IF NOT EXISTS idx_movimiento_fecha
    ON movimiento_inventario (fecha_confirmacion);

CREATE INDEX IF NOT EXISTS idx_movimiento_referencia
    ON movimiento_inventario (tipo_referencia, id_referencia);

-- Composicion fisica de los productos UNITARIO_EMPAQUETADO. Los empaques
-- homogeneos se agrupan; su suma debe conciliar con la cantidad base y no es un
-- stock independiente.
CREATE TABLE IF NOT EXISTS existencia_empaque (
    id_producto         INTEGER         NOT NULL,
    id_deposito         INTEGER         NOT NULL,
    id_presentacion     INTEGER         NOT NULL,
    estado              VARCHAR(10)     NOT NULL,
    cantidad            NUMERIC(18,3)   NOT NULL DEFAULT 0,
    fecha_modificacion  TIMESTAMPTZ     NOT NULL DEFAULT NOW(),

    CONSTRAINT pk_existencia_empaque
        PRIMARY KEY (id_producto, id_deposito, id_presentacion, estado),
    CONSTRAINT fk_existencia_empaque_existencia
        FOREIGN KEY (id_producto, id_deposito)
        REFERENCES existencia (id_producto, id_deposito)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_existencia_empaque_presentacion
        FOREIGN KEY (id_presentacion) REFERENCES presentacion (id_presentacion)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT ck_existencia_empaque_estado
        CHECK (estado IN ('CERRADO', 'ABIERTO', 'SUELTO')),
    CONSTRAINT ck_existencia_empaque_cantidad CHECK (cantidad >= 0)
);

-- Los contenedores de granel se identifican individualmente porque cada uno
-- conserva su propio remanente.
CREATE TABLE IF NOT EXISTS contenedor_granel (
    id_contenedor       BIGSERIAL       PRIMARY KEY,
    id_producto         INTEGER         NOT NULL,
    id_deposito         INTEGER         NOT NULL,
    id_presentacion     INTEGER         NOT NULL,
    contenido_inicial   NUMERIC(18,3)   NOT NULL,
    remanente           NUMERIC(18,3)   NOT NULL,
    estado              VARCHAR(10)     NOT NULL,
    fecha_alta          TIMESTAMPTZ     NOT NULL DEFAULT NOW(),
    fecha_modificacion  TIMESTAMPTZ     NULL,

    CONSTRAINT fk_contenedor_existencia
        FOREIGN KEY (id_producto, id_deposito)
        REFERENCES existencia (id_producto, id_deposito)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_contenedor_presentacion
        FOREIGN KEY (id_presentacion) REFERENCES presentacion (id_presentacion)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT ck_contenedor_estado
        CHECK (estado IN ('CERRADO', 'ABIERTO', 'VACIO')),
    CONSTRAINT ck_contenedor_contenido CHECK (contenido_inicial > 0),
    CONSTRAINT ck_contenedor_remanente
        CHECK (remanente >= 0 AND remanente <= contenido_inicial),
    -- Un contenedor cerrado conserva intacto su contenido.
    CONSTRAINT ck_contenedor_cerrado
        CHECK (estado <> 'CERRADO' OR remanente = contenido_inicial)
);

CREATE INDEX IF NOT EXISTS idx_contenedor_producto_deposito
    ON contenedor_granel (id_producto, id_deposito)
    WHERE estado <> 'VACIO';

-- Idempotencia de operaciones (decision D005). La clave la genera el cliente y
-- se envia en el encabezado Idempotency-Key.
CREATE TABLE IF NOT EXISTS idempotencia (
    clave               VARCHAR(100)    NOT NULL,
    id_usuario          INTEGER         NOT NULL,
    operacion           VARCHAR(80)     NOT NULL,
    hash_cuerpo         VARCHAR(64)     NOT NULL,
    respuesta           TEXT            NULL,
    estado              INTEGER         NULL,
    fecha_creacion      TIMESTAMPTZ     NOT NULL DEFAULT NOW(),

    CONSTRAINT pk_idempotencia PRIMARY KEY (clave, id_usuario),
    CONSTRAINT fk_idempotencia_usuario
        FOREIGN KEY (id_usuario) REFERENCES usuarios (id_usuario)
        ON UPDATE RESTRICT ON DELETE RESTRICT
);

CREATE INDEX IF NOT EXISTS idx_idempotencia_fecha
    ON idempotencia (fecha_creacion);
