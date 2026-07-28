-- =========================================================
-- Script: V003__create_roles_and_usuarios.sql
-- Motor: PostgreSQL
-- Descripción: Crea catálogo de roles, seed inicial y tabla de usuarios.
-- =========================================================

CREATE TABLE IF NOT EXISTS roles (
    id_rol              SERIAL          PRIMARY KEY,
    codigo              VARCHAR(50)     NOT NULL UNIQUE,
    nombre              VARCHAR(100)    NOT NULL,
    descripcion         VARCHAR(255)    NULL,
    activo              BOOLEAN         NOT NULL DEFAULT TRUE,
    fecha_alta          TIMESTAMP       NOT NULL DEFAULT NOW(),
    fecha_modificacion  TIMESTAMP       NULL
);

INSERT INTO roles (codigo, nombre, descripcion, activo)
VALUES
    ('ADMINISTRADOR',  'Administrador',  'Creador del sistema. Acceso total a configuración, instancias y operaciones técnicas.', TRUE),
    ('DIRECTIVO',      'Directivo',      'Usuario interno con acceso a reportes, indicadores y gestión estratégica desde Web Core.', TRUE),
    ('ADMINISTRACION', 'Administración', 'Usuario interno con acceso a operaciones administrativas y de backoffice desde Web Core.', TRUE),
    ('VENDEDOR',       'Vendedor',       'Usuario responsable de la toma de pedidos y atención comercial.', TRUE),
    ('REPARTIDOR',     'Repartidor',     'Usuario responsable de la entrega y seguimiento de repartos.', TRUE),
    ('CLIENTE',        'Cliente',        'Usuario cliente con acceso a funcionalidades de consulta y compra.', TRUE)
ON CONFLICT (codigo) DO UPDATE SET
    nombre = EXCLUDED.nombre,
    descripcion = EXCLUDED.descripcion,
    activo = EXCLUDED.activo,
    fecha_modificacion = NOW();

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
