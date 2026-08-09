-- V013: Listas de precios, override por sucursal y surtido (US014)
-- Base de datos: PostgreSQL
--
-- Importes segun la decision D001: NUMERIC(18,2), dos decimales para toda la
-- instalacion. El redondeo al par se aplica en el backend, una sola vez sobre
-- el subtotal; la columna solo almacena el resultado.
--
-- La modalidad de venta es una presentacion, o el granel por unidad base. La
-- clave comercial es (lista, producto, presentacion) con la presentacion en
-- NULL para el granel, y su unicidad se resuelve con COALESCE(id_presentacion,
-- 0) igual que en proveedor_producto de V012. Es lo que mantiene una bolsa
-- cerrada de 20 kg y 20 kg a granel como dos precios independientes.
--
-- La vigencia es un TSTZRANGE semiabierto [desde, hasta) y el solapamiento lo
-- prohibe el motor con EXCLUDE USING gist. Validarlo en el servicio no alcanza:
-- dos altas simultaneas validan contra el estado previo y ambas entran. Un
-- precio sin fin de vigencia guarda 'infinity' en el limite superior, no un
-- rango abierto, para que toda vigencia tenga los dos extremos definidos.
--
-- La extension btree_gist es la primera del proyecto y hace falta para combinar
-- la igualdad sobre columnas enteras con el solapamiento del rango. Existe
-- desde mucho antes de PostgreSQL 17, asi que el compromiso de D013 se mantiene.

CREATE EXTENSION IF NOT EXISTS btree_gist;

-- Habilita la clave foranea compuesta desde las tablas de precio: sin esto un
-- precio podria apuntar a la presentacion de otro producto y solo lo detectaria
-- la aplicacion. Un indice unico alcanza como destino de una clave foranea, y a
-- diferencia de ALTER TABLE ... ADD CONSTRAINT admite IF NOT EXISTS.
CREATE UNIQUE INDEX IF NOT EXISTS idx_presentacion_producto_unico
    ON presentacion (id_presentacion, id_producto);

CREATE TABLE IF NOT EXISTS lista_precios (
    id_lista            SERIAL          PRIMARY KEY,
    codigo              VARCHAR(50)     NOT NULL,
    nombre              VARCHAR(150)    NOT NULL,
    es_predeterminada   BOOLEAN         NOT NULL DEFAULT FALSE,
    activo              BOOLEAN         NOT NULL DEFAULT TRUE,
    fecha_alta          TIMESTAMPTZ     NOT NULL DEFAULT NOW(),
    fecha_modificacion  TIMESTAMPTZ     NULL
);

CREATE UNIQUE INDEX IF NOT EXISTS idx_lista_precios_codigo
    ON lista_precios (UPPER(TRIM(codigo)));

-- Solo una lista predeterminada activa en toda la instalacion. El indice
-- parcial alcanza unicamente a las filas que cumplen las dos condiciones, y
-- todas ellas comparten el mismo valor, de modo que la unicidad admite una sola.
CREATE UNIQUE INDEX IF NOT EXISTS idx_lista_precios_predeterminada
    ON lista_precios ((es_predeterminada))
    WHERE es_predeterminada AND activo;

-- Importe global de la lista. Rige en todas las sucursales que no lo
-- sobrescriban. El importe cero es valido: la ausencia de precio es la ausencia
-- de fila, no un NULL, para que ninguna consulta tenga que distinguir dos
-- formas de "no hay precio".
CREATE TABLE IF NOT EXISTS precio_lista (
    id_precio           BIGSERIAL       PRIMARY KEY,
    id_lista            INTEGER         NOT NULL,
    id_producto         INTEGER         NOT NULL,
    id_presentacion     INTEGER         NULL,
    importe             NUMERIC(18,2)   NOT NULL,
    vigencia            TSTZRANGE       NOT NULL,
    id_usuario          INTEGER         NOT NULL,
    fecha_alta          TIMESTAMPTZ     NOT NULL DEFAULT NOW(),

    CONSTRAINT fk_precio_lista_lista
        FOREIGN KEY (id_lista) REFERENCES lista_precios (id_lista)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_precio_lista_producto
        FOREIGN KEY (id_producto) REFERENCES producto (id_producto)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    -- MATCH SIMPLE: con id_presentacion en NULL la clave no se verifica, que es
    -- exactamente lo que necesita el granel.
    CONSTRAINT fk_precio_lista_presentacion
        FOREIGN KEY (id_presentacion, id_producto)
        REFERENCES presentacion (id_presentacion, id_producto)
        MATCH SIMPLE
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_precio_lista_usuario
        FOREIGN KEY (id_usuario) REFERENCES usuarios (id_usuario)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT ck_precio_lista_importe CHECK (importe >= 0),
    -- Vigencia semiabierta con los dos extremos definidos: un precio siempre
    -- empieza en un instante concreto y termina en uno concreto o en 'infinity'.
    CONSTRAINT ck_precio_lista_vigencia
        CHECK (
            NOT isempty(vigencia)
            AND lower(vigencia) IS NOT NULL
            AND upper(vigencia) IS NOT NULL
            AND lower_inc(vigencia)
            AND NOT upper_inc(vigencia)),
    CONSTRAINT ex_precio_lista_vigencia
        EXCLUDE USING gist (
            id_lista WITH =,
            id_producto WITH =,
            (COALESCE(id_presentacion, 0)) WITH =,
            vigencia WITH &&)
);

CREATE INDEX IF NOT EXISTS idx_precio_lista_clave
    ON precio_lista (id_lista, id_producto, COALESCE(id_presentacion, 0));

CREATE INDEX IF NOT EXISTS idx_precio_lista_producto
    ON precio_lista (id_producto);

-- Override de una sucursal sobre el importe global. Retirarlo devuelve la
-- cotizacion al global, y su ausencia no es un faltante.
CREATE TABLE IF NOT EXISTS precio_lista_sucursal (
    id_precio_sucursal  BIGSERIAL       PRIMARY KEY,
    id_lista            INTEGER         NOT NULL,
    id_sucursal         INTEGER         NOT NULL,
    id_producto         INTEGER         NOT NULL,
    id_presentacion     INTEGER         NULL,
    importe             NUMERIC(18,2)   NOT NULL,
    vigencia            TSTZRANGE       NOT NULL,
    id_usuario          INTEGER         NOT NULL,
    fecha_alta          TIMESTAMPTZ     NOT NULL DEFAULT NOW(),

    CONSTRAINT fk_precio_sucursal_lista
        FOREIGN KEY (id_lista) REFERENCES lista_precios (id_lista)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_precio_sucursal_sucursal
        FOREIGN KEY (id_sucursal) REFERENCES sucursal (id_sucursal)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_precio_sucursal_producto
        FOREIGN KEY (id_producto) REFERENCES producto (id_producto)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_precio_sucursal_presentacion
        FOREIGN KEY (id_presentacion, id_producto)
        REFERENCES presentacion (id_presentacion, id_producto)
        MATCH SIMPLE
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_precio_sucursal_usuario
        FOREIGN KEY (id_usuario) REFERENCES usuarios (id_usuario)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT ck_precio_sucursal_importe CHECK (importe >= 0),
    CONSTRAINT ck_precio_sucursal_vigencia
        CHECK (
            NOT isempty(vigencia)
            AND lower(vigencia) IS NOT NULL
            AND upper(vigencia) IS NOT NULL
            AND lower_inc(vigencia)
            AND NOT upper_inc(vigencia)),
    CONSTRAINT ex_precio_sucursal_vigencia
        EXCLUDE USING gist (
            id_lista WITH =,
            id_sucursal WITH =,
            id_producto WITH =,
            (COALESCE(id_presentacion, 0)) WITH =,
            vigencia WITH &&)
);

CREATE INDEX IF NOT EXISTS idx_precio_sucursal_clave
    ON precio_lista_sucursal (
        id_lista, id_sucursal, id_producto, COALESCE(id_presentacion, 0));

-- Surtido por exclusion (decision D004): una sucursal ofrece todo producto con
-- precio global vigente salvo lo que excluya explicitamente. La exclusion gana
-- sobre el override, de modo que un producto excluido no se ofrece alli aunque
-- tenga precio propio.
CREATE TABLE IF NOT EXISTS exclusion_surtido_sucursal (
    id_sucursal         INTEGER         NOT NULL,
    id_producto         INTEGER         NOT NULL,
    id_presentacion     INTEGER         NULL,
    motivo              VARCHAR(300)    NULL,
    id_usuario          INTEGER         NOT NULL,
    fecha_alta          TIMESTAMPTZ     NOT NULL DEFAULT NOW(),

    CONSTRAINT fk_exclusion_sucursal
        FOREIGN KEY (id_sucursal) REFERENCES sucursal (id_sucursal)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_exclusion_producto
        FOREIGN KEY (id_producto) REFERENCES producto (id_producto)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_exclusion_presentacion
        FOREIGN KEY (id_presentacion, id_producto)
        REFERENCES presentacion (id_presentacion, id_producto)
        MATCH SIMPLE
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_exclusion_usuario
        FOREIGN KEY (id_usuario) REFERENCES usuarios (id_usuario)
        ON UPDATE RESTRICT ON DELETE RESTRICT
);

CREATE UNIQUE INDEX IF NOT EXISTS idx_exclusion_surtido
    ON exclusion_surtido_sucursal (
        id_sucursal, id_producto, COALESCE(id_presentacion, 0));

CREATE INDEX IF NOT EXISTS idx_exclusion_sucursal
    ON exclusion_surtido_sucursal (id_sucursal);

-- Auditoria de la actualizacion masiva. La operacion no edita importes: cierra
-- la vigencia de cada precio afectado y abre una fila nueva, de modo que el
-- historico queda intacto porque nunca se lo toca.
CREATE TABLE IF NOT EXISTS actualizacion_masiva (
    id_actualizacion    SERIAL          PRIMARY KEY,
    id_lista            INTEGER         NOT NULL,
    porcentaje          NUMERIC(9,4)    NOT NULL,
    precios_afectados   INTEGER         NOT NULL,
    id_usuario          INTEGER         NOT NULL,
    fecha               TIMESTAMPTZ     NOT NULL DEFAULT NOW(),

    CONSTRAINT fk_actualizacion_lista
        FOREIGN KEY (id_lista) REFERENCES lista_precios (id_lista)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_actualizacion_usuario
        FOREIGN KEY (id_usuario) REFERENCES usuarios (id_usuario)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    -- Un -100 % deja todos los importes en cero, que es valido; por debajo de
    -- eso el resultado seria negativo.
    CONSTRAINT ck_actualizacion_porcentaje CHECK (porcentaje >= -100),
    CONSTRAINT ck_actualizacion_afectados CHECK (precios_afectados >= 0)
);

CREATE INDEX IF NOT EXISTS idx_actualizacion_lista
    ON actualizacion_masiva (id_lista, fecha DESC);
