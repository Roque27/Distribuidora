-- V021: Ciclo logistico del pedido (US017)
-- Base de datos: PostgreSQL
--
-- US016 dejo el pedido con tres estados: BORRADOR, INGRESADO y CANCELADO.
-- Confirmar no tocaba inventario. Esta migracion abre el resto del ciclo:
-- aprobar reservando, negociar una propuesta cuando falta stock, preparar y
-- despachar.
--
-- La columna se ensancha porque los nombres nuevos no entran: estado era
-- VARCHAR(15) y CANCELADO_POR_AJUSTE tiene veinte caracteres. Truncar el nombre
-- para que entrara seria elegir la abreviatura por el tipo de dato en lugar de
-- por lo que el estado significa.
--
-- Los estados de la propuesta se agregan ahora aunque su flujo llegue despues.
-- La restriccion es una sola sentencia que enumera valores: partirla en dos
-- migraciones obligaria a reescribir la misma restriccion dos veces sin que nada
-- lo pida.

ALTER TABLE pedido
    ALTER COLUMN estado TYPE VARCHAR(25);

ALTER TABLE pedido
    DROP CONSTRAINT IF EXISTS ck_pedido_estado;

ALTER TABLE pedido
    ADD CONSTRAINT ck_pedido_estado CHECK (estado IN (
        'BORRADOR',
        'INGRESADO',
        'APROBADO',
        'AJUSTE_PENDIENTE',
        'PROPUESTA_VENCIDA',
        'EN_PREPARACION',
        'PREPARADO',
        'DESPACHADO',
        'CANCELADO',
        'CANCELADO_POR_AJUSTE',
        'CANCELADO_SIN_STOCK'));

-- Los tres finales de cancelacion exigen fecha y usuario, igual que el original.
-- La restriccion de V018 nombraba solo a CANCELADO, asi que sin esto un pedido
-- cancelado por ajuste o por falta de stock podria quedar sin decir quien ni
-- cuando, que es justo lo que la auditoria de la historia pide.
ALTER TABLE pedido
    DROP CONSTRAINT IF EXISTS ck_pedido_cancelacion;

ALTER TABLE pedido
    ADD CONSTRAINT ck_pedido_cancelacion CHECK (
        (estado IN ('CANCELADO', 'CANCELADO_POR_AJUSTE', 'CANCELADO_SIN_STOCK'))
        = (fecha_cancelacion IS NOT NULL AND id_usuario_cancela IS NOT NULL));

-- La reserva definitiva pertenece a un solo deposito. Si el stock esta repartido
-- hay que consolidarlo con transferencias internas antes de aprobar: elegir el
-- deposito al aprobar es lo que hace que la reserva sea de un lugar concreto y no
-- de una suma abstracta de la sucursal.
ALTER TABLE pedido
    ADD COLUMN IF NOT EXISTS id_deposito_preparacion INTEGER NULL,
    ADD COLUMN IF NOT EXISTS fecha_aprobacion        TIMESTAMPTZ NULL,
    ADD COLUMN IF NOT EXISTS id_usuario_aprueba      INTEGER NULL,
    ADD COLUMN IF NOT EXISTS fecha_preparacion       TIMESTAMPTZ NULL,
    ADD COLUMN IF NOT EXISTS id_usuario_prepara      INTEGER NULL,
    ADD COLUMN IF NOT EXISTS fecha_despacho          TIMESTAMPTZ NULL,
    ADD COLUMN IF NOT EXISTS id_usuario_despacha     INTEGER NULL;

ALTER TABLE pedido
    DROP CONSTRAINT IF EXISTS fk_pedido_deposito_preparacion;

ALTER TABLE pedido
    ADD CONSTRAINT fk_pedido_deposito_preparacion
        FOREIGN KEY (id_deposito_preparacion) REFERENCES deposito (id_deposito)
        ON UPDATE RESTRICT ON DELETE RESTRICT;

ALTER TABLE pedido
    DROP CONSTRAINT IF EXISTS fk_pedido_aprueba;

ALTER TABLE pedido
    ADD CONSTRAINT fk_pedido_aprueba
        FOREIGN KEY (id_usuario_aprueba) REFERENCES usuarios (id_usuario)
        ON UPDATE RESTRICT ON DELETE RESTRICT;

ALTER TABLE pedido
    DROP CONSTRAINT IF EXISTS fk_pedido_prepara;

ALTER TABLE pedido
    ADD CONSTRAINT fk_pedido_prepara
        FOREIGN KEY (id_usuario_prepara) REFERENCES usuarios (id_usuario)
        ON UPDATE RESTRICT ON DELETE RESTRICT;

ALTER TABLE pedido
    DROP CONSTRAINT IF EXISTS fk_pedido_despacha;

ALTER TABLE pedido
    ADD CONSTRAINT fk_pedido_despacha
        FOREIGN KEY (id_usuario_despacha) REFERENCES usuarios (id_usuario)
        ON UPDATE RESTRICT ON DELETE RESTRICT;

-- Un pedido que llego a aprobarse tiene deposito, fecha y usuario. La condicion
-- no puede atarse solo a APROBADO: los estados que le siguen conservan esos
-- datos, y un despachado sin decir quien lo aprobo no se puede auditar.
ALTER TABLE pedido
    DROP CONSTRAINT IF EXISTS ck_pedido_aprobacion;

ALTER TABLE pedido
    ADD CONSTRAINT ck_pedido_aprobacion CHECK (
        estado NOT IN ('APROBADO', 'EN_PREPARACION', 'PREPARADO', 'DESPACHADO')
        OR (id_deposito_preparacion IS NOT NULL
            AND fecha_aprobacion IS NOT NULL
            AND id_usuario_aprueba IS NOT NULL));

ALTER TABLE pedido
    DROP CONSTRAINT IF EXISTS ck_pedido_despacho;

ALTER TABLE pedido
    ADD CONSTRAINT ck_pedido_despacho CHECK (
        estado <> 'DESPACHADO'
        OR (fecha_despacho IS NOT NULL AND id_usuario_despacha IS NOT NULL));

-- La bandeja logistica filtra por deposito y estado.
CREATE INDEX IF NOT EXISTS idx_pedido_preparacion
    ON pedido (id_deposito_preparacion, estado)
    WHERE id_deposito_preparacion IS NOT NULL;
