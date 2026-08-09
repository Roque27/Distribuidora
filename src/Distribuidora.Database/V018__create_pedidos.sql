-- V018: Pedidos comerciales y sus renglones (US016)
-- Base de datos: PostgreSQL
--
-- Numeracion segun D006: una secuencia por tipo de documento, global para la
-- empresa, con huecos admitidos. El numero se asigna al confirmar y no al crear:
-- numerar borradores gastaria la secuencia con documentos que nunca existieron.
--
-- Importes segun D001: NUMERIC(18,2), y el redondeo al par lo aplica el backend
-- una sola vez sobre cada subtotal. Esta migracion solo guarda el resultado.
--
-- La instantanea comercial se escribe al confirmar y no al agregar el renglon.
-- Mientras el pedido es borrador se recotiza cada vez que se lo abre, que es lo
-- que el usuario espera ver; al confirmar se congela. Copiar antes obligaria a
-- decidir cuando refrescar la copia, y esa es exactamente la pregunta que la
-- instantanea existe para no tener.
--
-- Confirmar no reserva ni descuenta stock. Aprobar, reservar, preparar y
-- despachar son US017.

CREATE SEQUENCE IF NOT EXISTS seq_pedido;

CREATE TABLE IF NOT EXISTS pedido (
    id_pedido               SERIAL          PRIMARY KEY,
    numero                  VARCHAR(30)     NULL UNIQUE,
    id_cliente              INTEGER         NOT NULL,
    id_sucursal             INTEGER         NOT NULL,
    id_lista                INTEGER         NOT NULL,
    canal                   VARCHAR(15)     NOT NULL,
    estado                  VARCHAR(15)     NOT NULL DEFAULT 'BORRADOR',
    id_usuario_creador      INTEGER         NOT NULL,
    id_vendedor             INTEGER         NULL,
    id_preventista          INTEGER         NULL,
    id_domicilio_entrega    INTEGER         NULL,
    moneda                  VARCHAR(3)      NOT NULL,
    total                   NUMERIC(18,2)   NOT NULL DEFAULT 0,
    observacion             VARCHAR(500)    NULL,
    fecha_documento         TIMESTAMPTZ     NOT NULL DEFAULT NOW(),
    -- Solicitud del cliente, no compromiso: el compromiso logistico lo toma
    -- US017 al aprobar.
    fecha_prometida         DATE            NULL,
    fecha_confirmacion      TIMESTAMPTZ     NULL,
    fecha_cancelacion       TIMESTAMPTZ     NULL,
    id_usuario_cancela      INTEGER         NULL,
    motivo_cancelacion      VARCHAR(300)    NULL,

    -- Instantanea comercial. Se escribe al confirmar y no se vuelve a tocar: un
    -- cambio de razon social o de domicilio no reescribe lo que ya se pidio.
    razon_social_cliente    VARCHAR(200)    NULL,
    identificacion_cliente  VARCHAR(100)    NULL,
    domicilio_entrega       VARCHAR(500)    NULL,

    CONSTRAINT fk_pedido_cliente
        FOREIGN KEY (id_cliente) REFERENCES cliente (id_cliente)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_pedido_sucursal
        FOREIGN KEY (id_sucursal) REFERENCES sucursal (id_sucursal)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_pedido_lista
        FOREIGN KEY (id_lista) REFERENCES lista_precios (id_lista)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_pedido_creador
        FOREIGN KEY (id_usuario_creador) REFERENCES usuarios (id_usuario)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_pedido_vendedor
        FOREIGN KEY (id_vendedor) REFERENCES usuarios (id_usuario)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_pedido_preventista
        FOREIGN KEY (id_preventista) REFERENCES usuarios (id_usuario)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_pedido_cancela
        FOREIGN KEY (id_usuario_cancela) REFERENCES usuarios (id_usuario)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    -- El domicilio sigue enlazado ademas de copiado: la copia sirve para leer el
    -- pedido viejo y la clave foranea para las consultas de todos los dias.
    CONSTRAINT fk_pedido_domicilio
        FOREIGN KEY (id_domicilio_entrega) REFERENCES domicilio_cliente (id_domicilio)
        ON UPDATE RESTRICT ON DELETE RESTRICT,

    CONSTRAINT ck_pedido_estado
        CHECK (estado IN ('BORRADOR', 'INGRESADO', 'CANCELADO')),
    CONSTRAINT ck_pedido_canal
        CHECK (canal IN ('WEB_CORE', 'WEB_B2B', 'MOBILE')),
    CONSTRAINT ck_pedido_total CHECK (total >= 0),

    -- El numero y la instantanea aparecen juntos, al confirmar. La condicion no
    -- puede atarse al estado: un borrador cancelado queda CANCELADO y sin
    -- numero, porque nunca llego a confirmarse.
    CONSTRAINT ck_pedido_numeracion
        CHECK ((numero IS NULL) = (fecha_confirmacion IS NULL)),
    CONSTRAINT ck_pedido_borrador_sin_numero
        CHECK (estado <> 'BORRADOR' OR numero IS NULL),
    CONSTRAINT ck_pedido_ingresado_con_numero
        CHECK (estado <> 'INGRESADO' OR numero IS NOT NULL),
    -- Un pedido confirmado tiene que poder explicarse solo: sin la instantanea
    -- del cliente y del domicilio, leerlo dentro de un ano depende de que los
    -- maestros no hayan cambiado.
    CONSTRAINT ck_pedido_instantanea
        CHECK (
            fecha_confirmacion IS NULL
            OR (razon_social_cliente IS NOT NULL
                AND domicilio_entrega IS NOT NULL
                AND id_domicilio_entrega IS NOT NULL)),
    CONSTRAINT ck_pedido_cancelacion
        CHECK (
            (estado = 'CANCELADO')
            = (fecha_cancelacion IS NOT NULL AND id_usuario_cancela IS NOT NULL))
);

-- Un borrador abierto por cliente, sucursal y usuario. Pedir "nuevo pedido"
-- para un comercio que ya tiene uno empezado devuelve ese, en lugar de dejar
-- tres carritos a medias sin que nadie sepa cual era el bueno.
CREATE UNIQUE INDEX IF NOT EXISTS idx_pedido_borrador_abierto
    ON pedido (id_cliente, id_sucursal, id_usuario_creador)
    WHERE estado = 'BORRADOR';

CREATE INDEX IF NOT EXISTS idx_pedido_cliente ON pedido (id_cliente, estado);
CREATE INDEX IF NOT EXISTS idx_pedido_sucursal ON pedido (id_sucursal, estado);
CREATE INDEX IF NOT EXISTS idx_pedido_vendedor ON pedido (id_vendedor);
CREATE INDEX IF NOT EXISTS idx_pedido_preventista ON pedido (id_preventista);
CREATE INDEX IF NOT EXISTS idx_pedido_fecha ON pedido (fecha_documento DESC);

CREATE TABLE IF NOT EXISTS pedido_renglon (
    id_renglon              SERIAL          PRIMARY KEY,
    id_pedido               INTEGER         NOT NULL,
    id_producto             INTEGER         NOT NULL,
    -- Nulo es la venta a granel por unidad base, igual que en los precios de
    -- V013. Es lo que permite que un mismo producto entre dos veces en el
    -- pedido con modalidades distintas.
    id_presentacion         INTEGER         NULL,
    cantidad                NUMERIC(18,3)   NOT NULL,
    precio_unitario         NUMERIC(18,2)   NOT NULL,
    subtotal                NUMERIC(18,2)   NOT NULL,

    -- Instantanea del renglon, escrita al confirmar.
    codigo_producto         VARCHAR(50)     NULL,
    nombre_producto         VARCHAR(200)    NULL,
    sku_presentacion        VARCHAR(50)     NULL,
    nombre_presentacion     VARCHAR(200)    NULL,
    unidad                  VARCHAR(20)     NULL,
    factor_aplicado         NUMERIC(18,6)   NULL,
    -- De donde salio el importe: el global de la lista o el override de la
    -- sucursal. Sin esto, la auditoria de un pedido viejo no puede explicar el
    -- numero.
    origen_precio           VARCHAR(10)     NULL,

    CONSTRAINT fk_renglon_pedido
        FOREIGN KEY (id_pedido) REFERENCES pedido (id_pedido)
        ON UPDATE RESTRICT ON DELETE CASCADE,
    CONSTRAINT fk_renglon_producto
        FOREIGN KEY (id_producto) REFERENCES producto (id_producto)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    -- MATCH SIMPLE: con id_presentacion en NULL la clave no se verifica, que es
    -- lo que necesita el granel. Con presentacion, el motor garantiza que
    -- pertenece a ese producto.
    CONSTRAINT fk_renglon_presentacion
        FOREIGN KEY (id_presentacion, id_producto)
        REFERENCES presentacion (id_presentacion, id_producto)
        MATCH SIMPLE
        ON UPDATE RESTRICT ON DELETE RESTRICT,

    CONSTRAINT ck_renglon_cantidad CHECK (cantidad > 0),
    CONSTRAINT ck_renglon_precio CHECK (precio_unitario >= 0),
    CONSTRAINT ck_renglon_subtotal CHECK (subtotal >= 0),
    CONSTRAINT ck_renglon_origen
        CHECK (origen_precio IS NULL OR origen_precio IN ('GLOBAL', 'SUCURSAL'))
);

-- Un renglon por modalidad dentro del pedido. Dos renglones de la misma
-- modalidad son una cantidad mal sumada, no dos lineas.
CREATE UNIQUE INDEX IF NOT EXISTS idx_renglon_modalidad
    ON pedido_renglon (id_pedido, id_producto, COALESCE(id_presentacion, 0));

CREATE INDEX IF NOT EXISTS idx_renglon_pedido ON pedido_renglon (id_pedido);
CREATE INDEX IF NOT EXISTS idx_renglon_producto ON pedido_renglon (id_producto);
