-- V017: Solicitudes de acceso y vinculo de cuentas de portal (US015)
-- Base de datos: PostgreSQL
--
-- Una solicitud de acceso no es un vinculo. Quien se autorregistra declara un
-- comercio que puede no existir en el padron, o existir con otro nombre, asi que
-- lo declarado se guarda como texto y es quien revisa el que busca y vincula.
-- Modelarlo como un cliente_usuario con id_cliente nulo obligaria a que toda
-- consulta del portal contemple una fila a medias.
--
-- Las cinco transiciones que pide la historia se reparten entre dos ciclos de
-- vida: una solicitud termina APROBADA o RECHAZADA, y suspender o revocar le
-- pasan al vinculo, que es lo que existe despues de aprobar. Con un solo estado,
-- REVOCADA significaria cosas distintas segun si hubo aprobacion previa.
--
-- Solo se autorregistran las cuentas CLIENTE: el preventista representa varios
-- comercios y su cuenta la crea la administracion de US020. Por eso no hay
-- columna de rol solicitado.

CREATE TABLE IF NOT EXISTS solicitud_acceso (
    id_solicitud                SERIAL          PRIMARY KEY,
    id_usuario                  INTEGER         NOT NULL,
    comercio_declarado          VARCHAR(200)    NOT NULL,
    identificacion_declarada    VARCHAR(100)    NULL,
    contacto_declarado          VARCHAR(200)    NULL,
    estado                      VARCHAR(15)     NOT NULL DEFAULT 'PENDIENTE',
    id_usuario_reviso           INTEGER         NULL,
    fecha_solicitud             TIMESTAMPTZ     NOT NULL DEFAULT NOW(),
    fecha_estado                TIMESTAMPTZ     NULL,
    motivo                      VARCHAR(300)    NULL,

    CONSTRAINT fk_solicitud_usuario
        FOREIGN KEY (id_usuario) REFERENCES usuarios (id_usuario)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_solicitud_reviso
        FOREIGN KEY (id_usuario_reviso) REFERENCES usuarios (id_usuario)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT ck_solicitud_estado
        CHECK (estado IN ('PENDIENTE', 'APROBADA', 'RECHAZADA')),
    -- Una solicitud revisada guarda quien y cuando; una pendiente, ninguno de
    -- los dos. Sin esto, un estado final sin revisor pasa desapercibido.
    CONSTRAINT ck_solicitud_revision
        CHECK (
            (estado = 'PENDIENTE' AND id_usuario_reviso IS NULL AND fecha_estado IS NULL)
            OR (estado <> 'PENDIENTE' AND id_usuario_reviso IS NOT NULL AND fecha_estado IS NOT NULL))
);

-- Una cuenta no puede tener dos solicitudes esperando: la segunda seria una
-- decision duplicada sobre la misma persona.
CREATE UNIQUE INDEX IF NOT EXISTS idx_solicitud_pendiente
    ON solicitud_acceso (id_usuario)
    WHERE estado = 'PENDIENTE';

CREATE INDEX IF NOT EXISTS idx_solicitud_estado
    ON solicitud_acceso (estado, fecha_solicitud DESC);

-- Vinculo entre una cuenta de portal y el comercio al que representa. Nace
-- aprobado porque antes de aprobar no existe.
CREATE TABLE IF NOT EXISTS cliente_usuario (
    id_cliente_usuario  SERIAL          PRIMARY KEY,
    id_cliente          INTEGER         NOT NULL,
    id_usuario          INTEGER         NOT NULL,
    estado              VARCHAR(15)     NOT NULL DEFAULT 'APROBADA',
    id_usuario_reviso   INTEGER         NOT NULL,
    fecha_estado        TIMESTAMPTZ     NOT NULL DEFAULT NOW(),
    motivo              VARCHAR(300)    NULL,

    CONSTRAINT fk_cliente_usuario_cliente
        FOREIGN KEY (id_cliente) REFERENCES cliente (id_cliente)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_cliente_usuario_usuario
        FOREIGN KEY (id_usuario) REFERENCES usuarios (id_usuario)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_cliente_usuario_reviso
        FOREIGN KEY (id_usuario_reviso) REFERENCES usuarios (id_usuario)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT ck_cliente_usuario_estado
        CHECK (estado IN ('APROBADA', 'SUSPENDIDA', 'REVOCADA'))
);

-- Una cuenta no puede estar vinculada con dos comercios a la vez. Validarlo en
-- el servicio dejaria pasar dos aprobaciones simultaneas, que es el mismo
-- problema que US013 y US014 ya encontraron: la garantia va en el motor.
CREATE UNIQUE INDEX IF NOT EXISTS idx_cliente_usuario_aprobado
    ON cliente_usuario (id_usuario)
    WHERE estado = 'APROBADA';

-- Un vinculo revocado no se borra: la misma cuenta puede volver a vincularse
-- despues, y el par cliente/usuario tiene que poder repetirse en el historial.
CREATE INDEX IF NOT EXISTS idx_cliente_usuario_cliente
    ON cliente_usuario (id_cliente, estado);

CREATE INDEX IF NOT EXISTS idx_cliente_usuario_usuario
    ON cliente_usuario (id_usuario, estado);
