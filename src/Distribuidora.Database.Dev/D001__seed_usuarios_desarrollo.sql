-- =========================================================
-- Script: D001__seed_usuarios_desarrollo.sql
-- Motor: PostgreSQL
-- Ambito: SOLO DESARROLLO. No forma parte de la cadena versionada y no debe
--         ejecutarse en QA ni en produccion.
-- Descripcion: Usuarios de prueba por rol para validar login y flujos por perfil.
-- Historia: este script fue V004__seed_default_usuarios.sql hasta que se separo
--         el seed de desarrollo de las migraciones de esquema.
-- =========================================================
--
-- Requisito previo: la cadena versionada de src/Distribuidora.Database debe
-- estar aplicada (V003 crea roles y usuarios). Este script no crea tablas ni
-- roles: si falta algo, falla con un mensaje explicito en lugar de recrear
-- estructuras y ocultar una instalacion incompleta.
--
-- Ejecucion: ver src/Distribuidora.Database.Dev/README.md
-- Es idempotente y puede repetirse cuantas veces haga falta.

BEGIN;

DO $$
BEGIN
    IF to_regclass('public.roles') IS NULL OR to_regclass('public.usuarios') IS NULL THEN
        RAISE EXCEPTION
            'Faltan las tablas roles y/o usuarios. Aplicar primero la cadena versionada con Distribuidora.DatabaseMigrator.';
    END IF;
END$$;

DO $$
DECLARE
    roles_faltantes TEXT;
BEGIN
    SELECT string_agg(requerido.codigo, ', ' ORDER BY requerido.codigo)
    INTO roles_faltantes
    FROM (VALUES
        ('ADMINISTRADOR'),
        ('DIRECTIVO'),
        ('ADMINISTRACION'),
        ('VENDEDOR'),
        ('REPARTIDOR'),
        ('CLIENTE')
    ) AS requerido(codigo)
    WHERE NOT EXISTS (
        SELECT 1
        FROM roles r
        WHERE r.codigo = requerido.codigo
    );

    IF roles_faltantes IS NOT NULL THEN
        RAISE EXCEPTION
            'Faltan roles requeridos en la tabla roles: %. Aplicar primero V003__create_roles_and_usuarios.sql.',
            roles_faltantes;
    END IF;
END$$;

-- Usuarios por defecto para pruebas funcionales.
-- Passwords originales de testing:
-- Admin27 / PassAdmin27
-- Directivo27 / PassDirectivo27
-- Administrador27 / PassAdministrador27
-- Vendedor27 / PassVendedor27
-- Repartidor27 / PassRepartidor27
-- Cliente27 / PassCliente27
--
-- Los password_hash se derivan exactamente como los valida
-- Distribuidora.Backend.Identity.PasswordHashVerifier:
--
--   Rfc2898DeriveBytes.Pbkdf2(
--       UTF8(password + pepper),   -- el pepper se concatena al password
--       salt,                      -- 16 bytes
--       100000,                    -- iteraciones
--       HashAlgorithmName.SHA256,
--       32)                        -- longitud del hash
--
-- Formato persistido: PBKDF2-SHA256$iteraciones$salt_base64$hash_base64
-- Pepper usado para estos hashes: mi_password_super_secreto
--
-- El backend valida contra Authentication:PasswordHashing:Pepper. Si ese valor
-- no coincide con el pepper de arriba, estos usuarios no podran iniciar sesion.
-- DevelopmentSeedPasswordTests verifica esta correspondencia en cada build.

WITH seed_usuarios AS (
    SELECT *
    FROM (VALUES
        ('ADMINISTRADOR',  'admin27@distribuidora.local',         'Admin27',         'PBKDF2-SHA256$100000$Fe1A5itd4yP9mdCkOtySmA==$R/Wus9kKMutcMlxR/+O15IoeHdVGwrQ60YpxCv3swi8=',        'Usuario', 'Administrador'),
        ('DIRECTIVO',      'directivo27@distribuidora.local',     'Directivo27',     'PBKDF2-SHA256$100000$pj+x9ctxhkRom/UNSc0tZA==$ErEuzoNpyGDmoL6tev0o4f41kcsU+O+u8C/P0ti3y+4=',        'Usuario', 'Directivo'),
        ('ADMINISTRACION', 'administrador27@distribuidora.local', 'Administrador27', 'PBKDF2-SHA256$100000$YAm8YYbh4RfWgIMVOYBzzQ==$oFjk+oGyDDIfPxworn8FqOmbQK3ZwPVvvEy959X6gmo=',        'Usuario', 'Administración'),
        ('VENDEDOR',       'vendedor27@distribuidora.local',      'Vendedor27',      'PBKDF2-SHA256$100000$Nf2IbEPOZY45+ssyY6Gggw==$/4eovG0yLx4DoTPJXsxOX27p9y4DevrBwDlVtn/Jo9I=',        'Usuario', 'Vendedor'),
        ('REPARTIDOR',     'repartidor27@distribuidora.local',    'Repartidor27',    'PBKDF2-SHA256$100000$tqHh/hmeWyII4tESVvhC2g==$Cf3BH/SQn7ksQ7JulKgqO+SDthlo5qcn664LhPqHiXI=',        'Usuario', 'Repartidor'),
        ('CLIENTE',        'cliente27@distribuidora.local',       'Cliente27',       'PBKDF2-SHA256$100000$S+TpwDRrpD4GA6JvrqHzIQ==$xPX49l+eSocXZqV9F29S7Ds6IQyMAPgBwkXH38m8CmA=',        'Usuario', 'Cliente')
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
