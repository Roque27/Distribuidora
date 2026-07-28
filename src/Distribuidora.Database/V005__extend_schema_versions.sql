-- V005: Metadatos de trazabilidad para el ejecutor de migraciones

ALTER TABLE schema_versions
    ADD COLUMN IF NOT EXISTS checksum_sha256 VARCHAR(64) NULL,
    ADD COLUMN IF NOT EXISTS execution_ms BIGINT NULL,
    ADD COLUMN IF NOT EXISTS success BOOLEAN NOT NULL DEFAULT TRUE;