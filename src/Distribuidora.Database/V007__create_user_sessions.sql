-- V007: Sesiones renovables y refresh tokens rotativos

CREATE TABLE IF NOT EXISTS sesiones_usuario (
    id_sesion                       UUID            PRIMARY KEY,
    id_usuario                      INTEGER         NOT NULL,
    familia_token                   UUID            NOT NULL,
    refresh_token_hash              BYTEA           NOT NULL UNIQUE,
    fecha_creacion                  TIMESTAMPTZ     NOT NULL,
    fecha_expiracion_inactividad    TIMESTAMPTZ     NOT NULL,
    fecha_expiracion_absoluta       TIMESTAMPTZ     NOT NULL,
    fecha_uso                       TIMESTAMPTZ     NULL,
    fecha_revocacion                TIMESTAMPTZ     NULL,
    motivo_revocacion               VARCHAR(50)     NULL,
    reemplazada_por                 UUID            NULL,

    CONSTRAINT fk_sesiones_usuario
        FOREIGN KEY (id_usuario)
        REFERENCES usuarios (id_usuario)
        ON UPDATE RESTRICT
        ON DELETE RESTRICT,
    CONSTRAINT fk_sesiones_reemplazo
        FOREIGN KEY (reemplazada_por)
        REFERENCES sesiones_usuario (id_sesion)
        ON UPDATE RESTRICT
        ON DELETE RESTRICT,
    CONSTRAINT ck_sesiones_expiracion
        CHECK (fecha_expiracion_inactividad <= fecha_expiracion_absoluta),
    CONSTRAINT ck_sesiones_revocacion
        CHECK (fecha_revocacion IS NULL OR motivo_revocacion IS NOT NULL)
);

CREATE INDEX IF NOT EXISTS idx_sesiones_usuario_activas
    ON sesiones_usuario (id_usuario)
    WHERE fecha_revocacion IS NULL;

CREATE INDEX IF NOT EXISTS idx_sesiones_familia
    ON sesiones_usuario (familia_token);

CREATE INDEX IF NOT EXISTS idx_sesiones_expiracion
    ON sesiones_usuario (fecha_expiracion_inactividad, fecha_expiracion_absoluta);