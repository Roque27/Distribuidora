-- V020: Reservas de stock sobre renglones de pedido (US017)
-- Base de datos: PostgreSQL
--
-- Una reserva promete mercaderia sin moverla. La existencia fisica no cambia:
-- lo que cambia es cuanto de esa existencia queda disponible para prometerle a
-- otro. De ahi la formula que usa el resto del sistema:
--
--     disponible = existencia.cantidad - SUM(reservas activas)
--
-- La disponibilidad se calcula y no se guarda. Una columna cantidad_reservada
-- mantenida por la aplicacion se lee mas rapido, pero se desincroniza en
-- silencio, y una existencia que no coincide con sus reservas es una sobreventa
-- que nadie ve hasta que falta mercaderia en el deposito.
--
-- La regla de negocio de la historia define ademas stock bloqueado y stock
-- vencido como terminos de esa resta. Ninguna historia los define todavia
-- -- vencido llega con US019, bloqueado no esta definido en ninguna -- asi que
-- hoy valen cero. La formula esta escrita para que sumarlos sea agregar un
-- termino y no rehacerla.
--
-- La reserva temporal y la definitiva son la misma tabla con distinto
-- vencimiento: vence_en nulo es definitiva. Dos tablas obligarian a duplicar la
-- formula de disponibilidad, que es justamente lo que se evita.
--
-- Los lotes de US019 entran como tabla hija reserva_lote y no como columna acá.
-- Con un id_lote nulo, un renglon servido desde dos lotes necesitaria dos filas
-- y habria que cambiar la clave unica de abajo: eso es reestructurar. Con una
-- hija, esta tabla queda como esta y US019 solo agrega el detalle.

CREATE TABLE IF NOT EXISTS reserva (
    id_reserva          SERIAL          PRIMARY KEY,
    id_pedido           INTEGER         NOT NULL,
    id_renglon          INTEGER         NOT NULL,
    id_producto         INTEGER         NOT NULL,
    id_deposito         INTEGER         NOT NULL,

    -- Siempre en unidad base, como los movimientos de US012. La modalidad
    -- comercial vive en el renglon; el deposito solo entiende de unidades base.
    cantidad_base       NUMERIC(18,3)   NOT NULL,

    estado              VARCHAR(15)     NOT NULL DEFAULT 'ACTIVA',

    -- Nulo es definitiva. Con fecha es la reserva temporal de una propuesta, que
    -- vence a las 24 horas segun D010.
    vence_en            TIMESTAMPTZ     NULL,

    id_usuario          INTEGER         NOT NULL,
    fecha_alta          TIMESTAMPTZ     NOT NULL DEFAULT NOW(),
    fecha_estado        TIMESTAMPTZ     NOT NULL DEFAULT NOW(),
    motivo_liberacion   VARCHAR(300)    NULL,

    CONSTRAINT fk_reserva_pedido
        FOREIGN KEY (id_pedido) REFERENCES pedido (id_pedido)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_reserva_renglon
        FOREIGN KEY (id_renglon) REFERENCES pedido_renglon (id_renglon)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_reserva_producto
        FOREIGN KEY (id_producto) REFERENCES producto (id_producto)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_reserva_deposito
        FOREIGN KEY (id_deposito) REFERENCES deposito (id_deposito)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_reserva_usuario
        FOREIGN KEY (id_usuario) REFERENCES usuarios (id_usuario)
        ON UPDATE RESTRICT ON DELETE RESTRICT,

    CONSTRAINT ck_reserva_estado
        CHECK (estado IN ('ACTIVA', 'LIBERADA', 'CONSUMIDA')),
    CONSTRAINT ck_reserva_cantidad CHECK (cantidad_base > 0),

    -- Una reserva que dejo de estar activa tiene que decir cuando dejo de
    -- estarlo. Sin esto, una liberacion sin rastro es indistinguible de una
    -- reserva que nunca existio.
    CONSTRAINT ck_reserva_liberada_con_motivo
        CHECK (estado <> 'LIBERADA' OR motivo_liberacion IS NOT NULL)
);

-- Un renglon no se reserva dos veces en el mismo deposito mientras la reserva
-- este activa. Las liberadas y consumidas quedan como historia y no compiten,
-- por eso el indice es parcial: un pedido cancelado y vuelto a aprobar tiene que
-- poder reservar de nuevo.
CREATE UNIQUE INDEX IF NOT EXISTS idx_reserva_renglon_activa
    ON reserva (id_renglon, id_deposito)
    WHERE estado = 'ACTIVA';

-- El acceso de la formula de disponibilidad. Incluye la cantidad para que la
-- suma se resuelva sin ir a la tabla.
CREATE INDEX IF NOT EXISTS idx_reserva_disponibilidad
    ON reserva (id_producto, id_deposito)
    INCLUDE (cantidad_base)
    WHERE estado = 'ACTIVA';

-- El acceso del job horario de D010: solo las temporales activas vencen.
CREATE INDEX IF NOT EXISTS idx_reserva_vencimiento
    ON reserva (vence_en)
    WHERE estado = 'ACTIVA' AND vence_en IS NOT NULL;

CREATE INDEX IF NOT EXISTS idx_reserva_pedido
    ON reserva (id_pedido);
