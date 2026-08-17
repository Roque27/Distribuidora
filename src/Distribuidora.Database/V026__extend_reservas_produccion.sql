-- V026: La reserva tambien puede venir de una orden de produccion (US018)
-- Base de datos: PostgreSQL
--
-- V020 hizo la reserva de un pedido: id_pedido e id_renglon NOT NULL con clave
-- foranea. Una orden de produccion no tiene ninguno de los dos, asi que hoy no
-- puede reservar nada.
--
-- La reserva de produccion entra en ESTA tabla y no en una propia. Una tabla
-- aparte obligaria a que la formula de disponibilidad sumara desde dos lados, y
-- esa duplicacion es justo la que V020 evito al meter la reserva temporal y la
-- definitiva en la misma tabla: el dia que la formula cambie, una de las dos
-- copias queda vieja y el desacuerdo se manifiesta como stock prometido dos
-- veces.
--
-- El beneficio se cobra solo. Disponibilidad.ReservadoSql no mira de donde viene
-- la reserva, asi que el egreso, la transferencia y el ajuste de US012 empiezan
-- a respetar el insumo reservado por produccion sin que haya que tocarlos.

ALTER TABLE reserva
    ALTER COLUMN id_pedido DROP NOT NULL,
    ALTER COLUMN id_renglon DROP NOT NULL;

ALTER TABLE reserva
    ADD COLUMN IF NOT EXISTS id_orden_produccion INTEGER NULL;

ALTER TABLE reserva
    DROP CONSTRAINT IF EXISTS fk_reserva_orden_produccion;

ALTER TABLE reserva
    ADD CONSTRAINT fk_reserva_orden_produccion
        FOREIGN KEY (id_orden_produccion) REFERENCES orden_produccion (id_orden)
        ON UPDATE RESTRICT ON DELETE RESTRICT;

-- Exactamente una procedencia: o un renglon de pedido, o una orden de
-- produccion. Ninguna dejaria una reserva que no se puede liberar porque nadie
-- sabe a quien pertenece; las dos, mercaderia prometida a dos destinos a la vez.
--
-- El pedido y el renglon van juntos: un pedido sin renglon no dice que se
-- reservo, y un renglon sin pedido no se puede buscar por documento.
ALTER TABLE reserva
    DROP CONSTRAINT IF EXISTS ck_reserva_procedencia;

ALTER TABLE reserva
    ADD CONSTRAINT ck_reserva_procedencia CHECK (
        (id_pedido IS NOT NULL AND id_renglon IS NOT NULL AND id_orden_produccion IS NULL)
        OR (id_pedido IS NULL AND id_renglon IS NULL AND id_orden_produccion IS NOT NULL));

-- La unica parcial de V020 cubria un renglon por deposito. Con la procedencia
-- nueva hace falta la equivalente del otro lado: una orden no reserva dos veces
-- el mismo insumo en el mismo deposito.
--
-- No alcanza con la de renglon aunque id_renglon sea nulo: en PostgreSQL dos
-- nulos no son iguales, asi que un indice sobre columnas nulas deja pasar todas
-- las filas de produccion.
CREATE UNIQUE INDEX IF NOT EXISTS idx_reserva_orden_activa
    ON reserva (id_orden_produccion, id_producto, id_deposito)
    WHERE estado = 'ACTIVA' AND id_orden_produccion IS NOT NULL;

CREATE INDEX IF NOT EXISTS idx_reserva_orden
    ON reserva (id_orden_produccion)
    WHERE id_orden_produccion IS NOT NULL;
