-- =========================================================
-- Script: V004__seed_default_usuarios.sql
-- Motor: PostgreSQL
-- Descripción: Crea/asegura roles requeridos y usuarios por defecto para testing.
-- =========================================================

BEGIN;

-- Seguridad defensiva: si V003 no fue ejecutado, este script crea las tablas mínimas
-- necesarias con la misma estructura esperada.
CREATE TABLE IF NOT EXISTS roles (
    id_rol              SERIAL          PRIMARY KEY,
    codigo              VARCHAR(50)     NOT NULL UNIQUE,
    nombre              VARCHAR(100)    NOT NULL,
    descripcion         VARCHAR(255)    NULL,
    activo              BOOLEAN         NOT NULL DEFAULT TRUE,
    fecha_alta          TIMESTAMP       NOT NULL DEFAULT NOW(),
    fecha_modificacion  TIMESTAMP       NULL
);

CREATE TABLE IF NOT EXISTS usuarios (
    id_usuario          SERIAL          PRIMARY KEY,
    id_rol              INTEGER         NOT NULL,
    email               VARCHAR(255)    NOT NULL UNIQUE,
    nombre_usuario      VARCHAR(100)    NOT NULL UNIQUE,
    password_hash       VARCHAR(500)    NOT NULL,
    nombre              VARCHAR(100)    NULL,
    apellido            VARCHAR(100)    NULL,
    activo              BOOLEAN         NOT NULL DEFAULT TRUE,
    fecha_alta          TIMESTAMP       NOT NULL DEFAULT NOW(),
    fecha_modificacion  TIMESTAMP       NULL,
    fecha_baja          TIMESTAMP       NULL,

    CONSTRAINT fk_usuarios_roles
        FOREIGN KEY (id_rol)
        REFERENCES roles (id_rol)
        ON UPDATE RESTRICT
        ON DELETE RESTRICT
);

CREATE INDEX IF NOT EXISTS idx_usuarios_id_rol
    ON usuarios (id_rol);

CREATE INDEX IF NOT EXISTS idx_usuarios_activo
    ON usuarios (activo);

-- Roles base requeridos por los usuarios de prueba.
-- DIRECTIVO y ADMINISTRACION ya fueron agregados en V003. Este bloque es defensivo:
-- si V003 no fue ejecutado, inserta todos los roles necesarios; si ya existen, los actualiza.
INSERT INTO roles (codigo, nombre, descripcion, activo)
VALUES
    ('ADMINISTRADOR',  'Administrador',  'Usuario con acceso administrativo general a la instancia del sistema.', TRUE),
    ('DIRECTIVO',      'Directivo',      'Usuario de perfil gerencial/directivo con foco en consultas, indicadores y supervisión.', TRUE),
    ('ADMINISTRACION', 'Administración', 'Usuario administrativo para tareas operativas internas del negocio.', TRUE),
    ('VENDEDOR',       'Vendedor',       'Usuario responsable de la toma de pedidos y atención comercial.', TRUE),
    ('REPARTIDOR',     'Repartidor',     'Usuario responsable de la entrega y seguimiento de repartos.', TRUE),
    ('CLIENTE',        'Cliente',        'Usuario cliente con acceso a funcionalidades de consulta y compra.', TRUE)
ON CONFLICT (codigo) DO UPDATE SET
    nombre = EXCLUDED.nombre,
    descripcion = EXCLUDED.descripcion,
    activo = EXCLUDED.activo,
    fecha_modificacion = NOW();

-- Usuarios por defecto para pruebas funcionales.
-- Passwords originales de testing:
-- Admin27 / PassAdmin27
-- Directivo27 / PassDirectivo27
-- Administrador27 / PassAdministrador27
-- Vendedor27 / PassVendedor27
-- Repartidor27 / PassRepartidor27
-- Cliente27 / PassCliente27
--
-- Los password_hash fueron generados con:
-- Algoritmo: PBKDF2-HMAC-SHA256
-- Iteraciones: 100000
-- Formato: PBKDF2-SHA256$iteraciones$salt_base64$hash_base64
-- Pepper/secret usado para estos hashes: mi_password_super_secreto

WITH seed_usuarios AS (
    SELECT *
    FROM (VALUES
        ('ADMINISTRADOR',  'admin27@distribuidora.local',         'Admin27',         'PBKDF2-SHA256$100000$Fe1A5itd4yP9mdCkOtySmA==$pyK51g8GM8I77lkQ9oTDl1h/DOsSzFtoyICex1vPMxo=',        'Usuario', 'Administrador'),
        ('DIRECTIVO',      'directivo27@distribuidora.local',     'Directivo27',     'PBKDF2-SHA256$100000$pj+x9ctxhkRom/UNSc0tZA==$xGlTShrN2L3/fR1l/ZjcZzuQyl3Hx2cF4Lfb0yozY3U=',        'Usuario', 'Directivo'),
        ('ADMINISTRACION', 'administrador27@distribuidora.local', 'Administrador27', 'PBKDF2-SHA256$100000$YAm8YYbh4RfWgIMVOYBzzQ==$0CSiAoah44BQH4wP663+WnnQwogptazkG4xy6uo3QM8=',        'Usuario', 'Administración'),
        ('VENDEDOR',       'vendedor27@distribuidora.local',      'Vendedor27',      'PBKDF2-SHA256$100000$Nf2IbEPOZY45+ssyY6Gggw==$xdwqYx6unA0pNVjd7vePc/RPuvp+cUzOnbFzLAUO5lM=',        'Usuario', 'Vendedor'),
        ('REPARTIDOR',     'repartidor27@distribuidora.local',    'Repartidor27',    'PBKDF2-SHA256$100000$tqHh/hmeWyII4tESVvhC2g==$J2flUPcxTk/jvfG3aUroczIdossNBSuaXfnRkLWAblA=',        'Usuario', 'Repartidor'),
        ('CLIENTE',        'cliente27@distribuidora.local',       'Cliente27',       'PBKDF2-SHA256$100000$S+TpwDRrpD4GA6JvrqHzIQ==$jVCrDGVGb0MoEg7sPBjSgOV45/s0aYXClgIqZo2ttXo=',        'Usuario', 'Cliente')
    ) AS u(codigo_rol, email, nombre_usuario, password_hash, nombre, apellido)
)
INSERT INTO usuarios (
    id_rol,
    email,
    nombre_usuario,
    password_hash,
    nombre,
    apellido,
    activo
)
SELECT
    r.id_rol,
    su.email,
    su.nombre_usuario,
    su.password_hash,
    su.nombre,
    su.apellido,
    TRUE
FROM seed_usuarios su
INNER JOIN roles r
    ON r.codigo = su.codigo_rol
ON CONFLICT (nombre_usuario) DO UPDATE SET
    id_rol = EXCLUDED.id_rol,
    email = EXCLUDED.email,
    password_hash = EXCLUDED.password_hash,
    nombre = EXCLUDED.nombre,
    apellido = EXCLUDED.apellido,
    activo = TRUE,
    fecha_baja = NULL,
    fecha_modificacion = NOW();

COMMIT;
