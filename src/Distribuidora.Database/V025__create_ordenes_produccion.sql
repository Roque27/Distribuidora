-- V025: Ordenes de produccion (US018)
-- Base de datos: PostgreSQL
--
-- Una orden toma una version de receta, la escala a la cantidad que se quiere
-- fabricar y se convierte en trabajo: aprobarla reserva los insumos,
-- completarla los consume e ingresa el producto terminado.
--
-- La orden referencia la version de receta en lugar de copiarla. La version es
-- inmutable una vez activa -- modificarla crea otra --, asi que la clave foranea
-- ya garantiza que la orden siga diciendo con que se fabrico.
--
-- Lo que si se congela son las cantidades escaladas, en orden_produccion_insumo.
-- Se calculan al crear la orden y no se recalculan: si se recalcularan, cambiar
-- la cantidad planificada moveria en silencio lo que ya se reservo.
--
-- Un solo deposito para todo: de ahi salen los insumos y ahi entra lo producido.
-- Si hace falta mover mercaderia entre depositos, se transfiere antes o despues
-- con US012, que es una operacion con su propio registro.

CREATE SEQUENCE IF NOT EXISTS seq_orden_produccion;

CREATE TABLE IF NOT EXISTS orden_produccion (
    id_orden                SERIAL          PRIMARY KEY,

    -- Se asigna al crear, segun D006. Se admiten huecos: una transaccion
    -- abortada consume un numero y no se serializa la creacion para evitarlos.
    numero                  VARCHAR(20)     NOT NULL,

    id_receta_version       INTEGER         NOT NULL,
    id_producto             INTEGER         NOT NULL,
    id_sucursal             INTEGER         NOT NULL,
    id_deposito             INTEGER         NOT NULL,

    -- En la unidad base del producto terminado. Respeta el minimo y el
    -- incremento de la version, comprobados por la aplicacion.
    cantidad_planificada    NUMERIC(18,3)   NOT NULL,

    -- Lo realmente producido. Nulo hasta completar; cero es una perdida total,
    -- que es distinto de "todavia no se sabe".
    cantidad_producida      NUMERIC(18,3)   NULL,

    estado                  VARCHAR(12)     NOT NULL DEFAULT 'BORRADOR',

    -- Motivo de la cancelacion o de la perdida total. Los dos casos exigen que
    -- alguien explique por que.
    motivo                  VARCHAR(300)    NULL,

    id_usuario_crea         INTEGER         NOT NULL,
    fecha_alta              TIMESTAMPTZ     NOT NULL DEFAULT NOW(),
    id_usuario_aprueba      INTEGER         NULL,
    fecha_aprobacion        TIMESTAMPTZ     NULL,
    id_usuario_completa     INTEGER         NULL,
    fecha_completada        TIMESTAMPTZ     NULL,
    id_usuario_cancela      INTEGER         NULL,
    fecha_cancelacion       TIMESTAMPTZ     NULL,

    CONSTRAINT fk_orden_produccion_version
        FOREIGN KEY (id_receta_version) REFERENCES receta_version (id_receta_version)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_orden_produccion_producto
        FOREIGN KEY (id_producto) REFERENCES producto (id_producto)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_orden_produccion_sucursal
        FOREIGN KEY (id_sucursal) REFERENCES sucursal (id_sucursal)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_orden_produccion_deposito
        FOREIGN KEY (id_deposito) REFERENCES deposito (id_deposito)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_orden_produccion_crea
        FOREIGN KEY (id_usuario_crea) REFERENCES usuarios (id_usuario)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_orden_produccion_aprueba
        FOREIGN KEY (id_usuario_aprueba) REFERENCES usuarios (id_usuario)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_orden_produccion_completa
        FOREIGN KEY (id_usuario_completa) REFERENCES usuarios (id_usuario)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_orden_produccion_cancela
        FOREIGN KEY (id_usuario_cancela) REFERENCES usuarios (id_usuario)
        ON UPDATE RESTRICT ON DELETE RESTRICT,

    CONSTRAINT uq_orden_produccion_numero UNIQUE (numero),

    CONSTRAINT ck_orden_produccion_estado
        CHECK (estado IN ('BORRADOR', 'APROBADA', 'COMPLETADA', 'CANCELADA')),
    CONSTRAINT ck_orden_produccion_planificada CHECK (cantidad_planificada > 0),

    -- Cero es valido y negativo no: una produccion no puede quitar producto
    -- terminado del deposito.
    CONSTRAINT ck_orden_produccion_producida
        CHECK (cantidad_producida IS NULL OR cantidad_producida >= 0),

    -- Una orden aprobada dice quien la aprobo y cuando; los estados que le siguen
    -- conservan ese dato. Sin la condicion sobre los tres, una completada sin
    -- decir quien la aprobo no se podria auditar.
    CONSTRAINT ck_orden_produccion_aprobacion CHECK (
        estado NOT IN ('APROBADA', 'COMPLETADA')
        OR (id_usuario_aprueba IS NOT NULL AND fecha_aprobacion IS NOT NULL)),

    CONSTRAINT ck_orden_produccion_completada CHECK (
        estado <> 'COMPLETADA'
        OR (id_usuario_completa IS NOT NULL
            AND fecha_completada IS NOT NULL
            AND cantidad_producida IS NOT NULL)),

    CONSTRAINT ck_orden_produccion_cancelacion CHECK (
        (estado = 'CANCELADA')
        = (id_usuario_cancela IS NOT NULL
           AND fecha_cancelacion IS NOT NULL
           AND motivo IS NOT NULL)),

    -- Una perdida total exige explicarse. Es el unico caso en que la orden
    -- consume todo y no entrega nada, y sin motivo seria indistinguible de un
    -- error de carga.
    CONSTRAINT ck_orden_produccion_perdida_total CHECK (
        cantidad_producida IS NULL OR cantidad_producida > 0 OR motivo IS NOT NULL)
);

-- La bandeja de produccion filtra por deposito y estado.
CREATE INDEX IF NOT EXISTS idx_orden_produccion_bandeja
    ON orden_produccion (id_deposito, estado);

CREATE INDEX IF NOT EXISTS idx_orden_produccion_producto
    ON orden_produccion (id_producto);

CREATE TABLE IF NOT EXISTS orden_produccion_insumo (
    id_orden_insumo     BIGSERIAL       PRIMARY KEY,
    id_orden            INTEGER         NOT NULL,
    id_producto         INTEGER         NOT NULL,

    -- Congelada al crear la orden: la receta escalada a la cantidad pedida.
    cantidad_planificada NUMERIC(18,3)  NOT NULL,

    -- Lo realmente consumido. Nulo hasta completar. No puede superar lo
    -- planificado, porque es lo que se reservo: el excedente no esta prometido a
    -- esta orden y se lo podria estar llevando otra.
    cantidad_consumida  NUMERIC(18,3)   NULL,

    CONSTRAINT fk_orden_insumo_orden
        FOREIGN KEY (id_orden) REFERENCES orden_produccion (id_orden)
        ON UPDATE RESTRICT ON DELETE CASCADE,
    CONSTRAINT fk_orden_insumo_producto
        FOREIGN KEY (id_producto) REFERENCES producto (id_producto)
        ON UPDATE RESTRICT ON DELETE RESTRICT,

    CONSTRAINT ck_orden_insumo_planificada CHECK (cantidad_planificada > 0),
    CONSTRAINT ck_orden_insumo_consumida CHECK (
        cantidad_consumida IS NULL
        OR (cantidad_consumida >= 0 AND cantidad_consumida <= cantidad_planificada)),

    CONSTRAINT uq_orden_insumo UNIQUE (id_orden, id_producto)
);

CREATE INDEX IF NOT EXISTS idx_orden_insumo_orden
    ON orden_produccion_insumo (id_orden);
