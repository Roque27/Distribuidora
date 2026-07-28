-- V006: Indices para busqueda de credenciales sin distinguir mayusculas

CREATE UNIQUE INDEX IF NOT EXISTS idx_usuarios_email_lower
    ON usuarios (LOWER(email));

CREATE UNIQUE INDEX IF NOT EXISTS idx_usuarios_nombre_usuario_lower
    ON usuarios (LOWER(nombre_usuario));