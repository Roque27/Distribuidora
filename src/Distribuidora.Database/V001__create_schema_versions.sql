-- V001: Tabla de control de versiones de scripts aplicados
-- Base de datos: PostgreSQL

CREATE TABLE IF NOT EXISTS schema_versions (
    id          SERIAL          PRIMARY KEY,
    script_name VARCHAR(255)    NOT NULL UNIQUE,
    applied_on  TIMESTAMP       NOT NULL DEFAULT NOW()
);
