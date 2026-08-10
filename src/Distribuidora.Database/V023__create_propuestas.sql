-- V023: Propuesta de ajuste por falta de stock (US017)
-- Base de datos: PostgreSQL
--
-- Cuando no alcanza la mercaderia, el pedido no se rechaza ni se recorta a
-- espaldas del cliente: se le propone una version reducida que su creador acepta
-- o rechaza.
--
-- La propuesta es una version del pedido y no una edicion del pedido. El pedido
-- queda intacto hasta que alguien acepta. Editarlo directamente perderia que se
-- pidio, que es lo que la historia manda conservar y lo que el futuro comprobante
-- necesita para explicar la diferencia.
--
-- Los precios viajan congelados desde el renglon y no se recalculan al aceptar.
-- Volver a cotizar convertiria una reduccion por falta de stock en un cambio de
-- precio que el cliente nunca acepto.
--
-- Las reservas temporales de la propuesta viven en la tabla reserva de V020, con
-- vence_en cargado. No hacen falta dos tablas: con dos, la formula de
-- disponibilidad tendria que sumar de dos lados y esa duplicacion es justo la que
-- V020 evita.

CREATE TABLE IF NOT EXISTS propuesta (
    id_propuesta        SERIAL          PRIMARY KEY,
    id_pedido           INTEGER         NOT NULL,

    -- Arranca en uno y sube con cada propuesta nueva del mismo pedido. La
    -- historia pide conservar el historial completo de versiones, asi que una
    -- propuesta vencida no se reescribe: se emite otra.
    version             INTEGER         NOT NULL,

    estado              VARCHAR(15)     NOT NULL DEFAULT 'VIGENTE',

    -- Veinticuatro horas desde que se emitio, segun D010. Pasado ese momento no
    -- se acepta, aunque el barrido horario todavia no la haya marcado.
    vence_en            TIMESTAMPTZ     NOT NULL,

    motivo              VARCHAR(300)    NULL,
    id_usuario_emite    INTEGER         NOT NULL,
    fecha_alta          TIMESTAMPTZ     NOT NULL DEFAULT NOW(),
    id_usuario_responde INTEGER         NULL,
    fecha_respuesta     TIMESTAMPTZ     NULL,

    CONSTRAINT fk_propuesta_pedido
        FOREIGN KEY (id_pedido) REFERENCES pedido (id_pedido)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_propuesta_emite
        FOREIGN KEY (id_usuario_emite) REFERENCES usuarios (id_usuario)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_propuesta_responde
        FOREIGN KEY (id_usuario_responde) REFERENCES usuarios (id_usuario)
        ON UPDATE RESTRICT ON DELETE RESTRICT,

    CONSTRAINT ck_propuesta_estado
        CHECK (estado IN ('VIGENTE', 'ACEPTADA', 'RECHAZADA', 'VENCIDA')),
    CONSTRAINT ck_propuesta_version CHECK (version > 0),

    -- Una propuesta que dejo de estar vigente tiene que decir quien la cerro y
    -- cuando. El vencimiento lo cierra el job, que tambien es un usuario del
    -- sistema; sin esta condicion, una propuesta cerrada sin rastro seria
    -- indistinguible de una que nunca se respondio.
    CONSTRAINT ck_propuesta_respuesta
        CHECK (
            estado = 'VIGENTE'
            OR (fecha_respuesta IS NOT NULL
                AND (estado = 'VENCIDA' OR id_usuario_responde IS NOT NULL)))
);

-- Una sola propuesta vigente por pedido. Dos abiertas dejarian al creador
-- eligiendo entre ofertas que reservan la misma mercaderia dos veces.
CREATE UNIQUE INDEX IF NOT EXISTS idx_propuesta_vigente
    ON propuesta (id_pedido)
    WHERE estado = 'VIGENTE';

CREATE UNIQUE INDEX IF NOT EXISTS idx_propuesta_version
    ON propuesta (id_pedido, version);

-- El acceso del barrido horario de D010.
CREATE INDEX IF NOT EXISTS idx_propuesta_vencimiento
    ON propuesta (vence_en)
    WHERE estado = 'VIGENTE';

CREATE TABLE IF NOT EXISTS propuesta_renglon (
    id_propuesta_renglon SERIAL         PRIMARY KEY,
    id_propuesta         INTEGER        NOT NULL,
    id_renglon           INTEGER        NOT NULL,

    -- Lo que el cliente pidio, copiado al emitir. No se lee del renglon: al
    -- aceptar, el renglon pasa a llevar la cantidad propuesta, y sin esta copia
    -- se perderia para siempre que se habia pedido mas.
    cantidad_solicitada  NUMERIC(18,3)  NOT NULL,
    cantidad_propuesta   NUMERIC(18,3)  NOT NULL,

    -- Congelado del renglon. Esta aca para que la propuesta se explique sola.
    precio_unitario      NUMERIC(18,2)  NOT NULL,
    motivo               VARCHAR(300)   NULL,

    CONSTRAINT fk_propuesta_renglon_propuesta
        FOREIGN KEY (id_propuesta) REFERENCES propuesta (id_propuesta)
        ON UPDATE RESTRICT ON DELETE CASCADE,
    CONSTRAINT fk_propuesta_renglon_renglon
        FOREIGN KEY (id_renglon) REFERENCES pedido_renglon (id_renglon)
        ON UPDATE RESTRICT ON DELETE RESTRICT,

    -- Una propuesta ofrece menos, nunca mas: proponer de mas seria venderle al
    -- cliente algo que no pidio.
    CONSTRAINT ck_propuesta_renglon_cantidades
        CHECK (cantidad_propuesta > 0 AND cantidad_propuesta <= cantidad_solicitada),

    CONSTRAINT uq_propuesta_renglon UNIQUE (id_propuesta, id_renglon)
);

CREATE INDEX IF NOT EXISTS idx_propuesta_renglon_propuesta
    ON propuesta_renglon (id_propuesta);
