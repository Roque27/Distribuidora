-- V014: Administracion de usuarios internos y credenciales (US020)
-- Base de datos: PostgreSQL
--
-- El alta de un usuario no define password: la cuenta existe y todavia no tiene
-- credencial. Eso obliga a que password_hash admita NULL. La alternativa
-- —guardar un valor que nunca pueda coincidir— es una mentira que alguna
-- consulta futura va a creer, y obliga a inventar un centinela que nadie
-- recuerda por que existe. PasswordHashVerifier ya rechaza un hash vacio, asi
-- que una cuenta sin credencial no autentica sin tocar el verificador.
--
-- Lo temporal de un password temporal no esta en como se guarda: se hashea con
-- el mismo algoritmo, iteraciones y pepper que cualquier otro. Esta en las dos
-- columnas de abajo. El password en claro se muestra una sola vez a quien lo
-- genero y el servidor no vuelve a poder leerlo.
--
-- Las columnas de fecha nuevas son TIMESTAMPTZ aunque usuarios traiga TIMESTAMP
-- desde V003. Un vencimiento se compara contra NOW() y sin zona depende de la
-- del servidor; corregir V003 reescribiria una migracion ya aplicada.

ALTER TABLE usuarios
    ALTER COLUMN password_hash DROP NOT NULL;

ALTER TABLE usuarios
    ADD COLUMN IF NOT EXISTS password_temporal BOOLEAN NOT NULL DEFAULT FALSE,
    ADD COLUMN IF NOT EXISTS password_expira TIMESTAMPTZ NULL;

-- PostgreSQL no admite IF NOT EXISTS al agregar una restriccion. No hace falta:
-- el migrador aplica cada script una sola vez y valida su checksum contra
-- schema_versions antes de correrlo.
ALTER TABLE usuarios
    ADD CONSTRAINT ck_usuarios_password_expira
    CHECK (password_temporal OR password_expira IS NULL);

-- Una cuenta sin credencial no puede estar marcada como temporal: no hay nada
-- que vencer ni que obligar a cambiar.
ALTER TABLE usuarios
    ADD CONSTRAINT ck_usuarios_password_temporal
    CHECK (password_hash IS NOT NULL OR NOT password_temporal);

-- Historial del padron. Alta, cambio de rol, baja, reactivacion, credencial
-- inicial, reseteo y cambio propio son todas cosas que le pasaron a la misma
-- cuenta, y quien audita pregunta "que paso con este usuario", no "que paso con
-- su password". Por eso es una sola tabla y no una de credenciales aparte.
--
-- valor_anterior y valor_nuevo NUNCA contienen el password ni su hash. Para
-- CAMBIO_ROL guardan codigos de rol; para MODIFICACION, el email anterior y el
-- nuevo. Un evento de credencial no necesita valores: alcanza con el tipo.
CREATE TABLE IF NOT EXISTS evento_usuario (
    id_evento           BIGSERIAL       PRIMARY KEY,
    id_usuario          INTEGER         NOT NULL,
    tipo                VARCHAR(20)     NOT NULL,
    id_usuario_ejecutor INTEGER         NOT NULL,
    valor_anterior      VARCHAR(200)    NULL,
    valor_nuevo         VARCHAR(200)    NULL,
    motivo              VARCHAR(300)    NULL,
    fecha               TIMESTAMPTZ     NOT NULL DEFAULT NOW(),

    CONSTRAINT fk_evento_usuario_usuario
        FOREIGN KEY (id_usuario) REFERENCES usuarios (id_usuario)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_evento_usuario_ejecutor
        FOREIGN KEY (id_usuario_ejecutor) REFERENCES usuarios (id_usuario)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT ck_evento_usuario_tipo
        CHECK (tipo IN (
            'ALTA',
            'MODIFICACION',
            'CAMBIO_ROL',
            'INACTIVACION',
            'REACTIVACION',
            'CREDENCIAL_INICIAL',
            'RESETEO',
            'CAMBIO_PROPIO'))
);

-- La consulta natural es el historial de una cuenta, de lo mas nuevo a lo mas
-- viejo.
CREATE INDEX IF NOT EXISTS idx_evento_usuario_cuenta
    ON evento_usuario (id_usuario, fecha DESC);

CREATE INDEX IF NOT EXISTS idx_evento_usuario_ejecutor
    ON evento_usuario (id_usuario_ejecutor, fecha DESC);
