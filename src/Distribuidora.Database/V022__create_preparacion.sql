-- V022: Que se separo realmente al preparar un pedido (US017)
-- Base de datos: PostgreSQL
--
-- El renglon del pedido dice que se pidio. Esta tabla dice que se entrego, que
-- no siempre es lo mismo: un pack solicitado puede cumplirse con unidades
-- sueltas cuando no queda ningun pack cerrado y la modalidad admite la
-- equivalencia.
--
-- Las dos cosas conviven lado a lado a proposito. Con solo la entregada, el
-- comprobante futuro no podria explicar por que el cliente pidio un pack y
-- recibio seis unidades; con solo la pedida, el deposito no podria justificar de
-- donde salio la mercaderia. La historia pide conservar las dos.
--
-- El precio no vive aca. Lo conserva el renglon del pedido y no se recalcula: la
-- sustitucion por equivalencia entrega otra forma de la misma mercaderia, no otra
-- mercaderia, asi que cobrar distinto seria cambiar el trato.

CREATE TABLE IF NOT EXISTS preparacion_renglon (
    id_preparacion              SERIAL          PRIMARY KEY,
    id_pedido                   INTEGER         NOT NULL,
    id_renglon                  INTEGER         NOT NULL,
    id_producto                 INTEGER         NOT NULL,
    id_deposito                 INTEGER         NOT NULL,

    -- Lo solicitado, copiado del renglon. Nulo es granel.
    id_presentacion_pedida      INTEGER         NULL,
    cantidad_pedida             NUMERIC(18,3)   NOT NULL,

    -- Lo realmente separado. Nulo es granel o un producto simple, que no tienen
    -- forma fisica que declarar mas alla de la cantidad base.
    id_presentacion_entregada   INTEGER         NULL,
    cantidad_entregada          NUMERIC(18,3)   NOT NULL,

    -- Lo que el despacho va a egresar. Siempre en unidad base, como los
    -- movimientos de US012: es el unico numero que el deposito entiende igual
    -- para un pack, una unidad suelta y un kilo a granel.
    cantidad_base               NUMERIC(18,3)   NOT NULL,

    -- Se entrego una forma distinta de la pedida. Va explicito y no se deduce
    -- comparando las dos presentaciones: el dia que la equivalencia admita mas
    -- casos, la comparacion dejaria de alcanzar y esta columna seguiria diciendo
    -- la verdad.
    es_sustitucion              BOOLEAN         NOT NULL DEFAULT FALSE,

    id_usuario                  INTEGER         NOT NULL,
    fecha                       TIMESTAMPTZ     NOT NULL DEFAULT NOW(),

    CONSTRAINT fk_preparacion_pedido
        FOREIGN KEY (id_pedido) REFERENCES pedido (id_pedido)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_preparacion_renglon
        FOREIGN KEY (id_renglon) REFERENCES pedido_renglon (id_renglon)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_preparacion_producto
        FOREIGN KEY (id_producto) REFERENCES producto (id_producto)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_preparacion_deposito
        FOREIGN KEY (id_deposito) REFERENCES deposito (id_deposito)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_preparacion_pedida
        FOREIGN KEY (id_presentacion_pedida) REFERENCES presentacion (id_presentacion)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_preparacion_entregada
        FOREIGN KEY (id_presentacion_entregada) REFERENCES presentacion (id_presentacion)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_preparacion_usuario
        FOREIGN KEY (id_usuario) REFERENCES usuarios (id_usuario)
        ON UPDATE RESTRICT ON DELETE RESTRICT,

    CONSTRAINT ck_preparacion_cantidades
        CHECK (cantidad_pedida > 0 AND cantidad_entregada > 0 AND cantidad_base > 0),

    -- Una sustitucion entrega otra presentacion; entregar la misma y marcarlo
    -- como sustitucion seria mentir en la unica columna que el comprobante va a
    -- leer para explicarse.
    CONSTRAINT ck_preparacion_sustitucion
        CHECK (
            NOT es_sustitucion
            OR id_presentacion_entregada IS DISTINCT FROM id_presentacion_pedida)
);

-- Sin unica por renglon a proposito. Hoy la separacion resuelve cada renglon con
-- una sola toma, pero servir un renglon desde dos formas fisicas distintas -- la
-- mitad en packs cerrados y el resto suelto -- es una extension natural, y con
-- una restriccion de unicidad haria falta migrar la tabla para admitirla.
CREATE INDEX IF NOT EXISTS idx_preparacion_pedido
    ON preparacion_renglon (id_pedido);

CREATE INDEX IF NOT EXISTS idx_preparacion_renglon
    ON preparacion_renglon (id_renglon);
