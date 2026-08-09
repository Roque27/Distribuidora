-- V016: Padron de clientes comerciales y su configuracion comercial (US015)
-- Base de datos: PostgreSQL
--
-- Un cliente comercial es el comercio o la persona que compra mercaderia. No es
-- un usuario del sistema: las cuentas de portal que lo representan son otra
-- cosa y llegan en la segunda entrega de esta historia.
--
-- La identificacion fiscal se guarda dos veces: como la escribio el usuario, en
-- numero_identificacion, y normalizada para comparar. La normalizada es una
-- columna generada y no una que escriba la aplicacion: asi no puede quedar
-- desalineada de su origen, que es la unica forma en que una deteccion de
-- duplicados falla en silencio.
--
-- La estructura no depende de reglas tributarias de ningun pais: el tipo de
-- identificacion es texto libre y no un catalogo, porque acotarlo obligaria a
-- decidir hoy que paises existen.

CREATE TABLE IF NOT EXISTS cliente (
    id_cliente              SERIAL          PRIMARY KEY,
    codigo                  VARCHAR(50)     NOT NULL,
    razon_social            VARCHAR(200)    NOT NULL,
    nombre_comercial        VARCHAR(200)    NULL,
    tipo_identificacion     VARCHAR(20)     NULL,
    numero_identificacion   VARCHAR(50)     NULL,
    -- Sin COALESCE: un cliente sin identificacion no tiene numero normalizado,
    -- y eso se dice con NULL. Con cadena vacia, todos los que no la declaran
    -- compartirian un valor que parece un dato.
    numero_normalizado      VARCHAR(50)     GENERATED ALWAYS AS (
                                UPPER(REGEXP_REPLACE(
                                    numero_identificacion, '[^a-zA-Z0-9]', '', 'g'))
                            ) STORED,
    id_lista                INTEGER         NOT NULL,
    activo                  BOOLEAN         NOT NULL DEFAULT TRUE,
    fecha_alta              TIMESTAMPTZ     NOT NULL DEFAULT NOW(),
    fecha_modificacion      TIMESTAMPTZ     NULL,

    CONSTRAINT fk_cliente_lista
        FOREIGN KEY (id_lista) REFERENCES lista_precios (id_lista)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    -- Tipo y numero viajan juntos: un numero sin tipo no se puede comparar con
    -- otro, y un tipo sin numero no identifica nada.
    CONSTRAINT ck_cliente_identificacion
        CHECK ((tipo_identificacion IS NULL) = (numero_identificacion IS NULL))
);

CREATE UNIQUE INDEX IF NOT EXISTS idx_cliente_codigo
    ON cliente (UPPER(TRIM(codigo)));

-- Una identificacion fiscal no puede pertenecer a dos clientes activos. El
-- indice parcial deja que un cliente inactivo conserve la suya, igual que en
-- proveedor: es lo que hace falta para no perder el historial.
CREATE UNIQUE INDEX IF NOT EXISTS idx_cliente_identificacion_activa
    ON cliente (tipo_identificacion, numero_normalizado)
    WHERE activo AND numero_identificacion IS NOT NULL;

CREATE INDEX IF NOT EXISTS idx_cliente_razon_social ON cliente (LOWER(razon_social));
CREATE INDEX IF NOT EXISTS idx_cliente_normalizado ON cliente (numero_normalizado);
CREATE INDEX IF NOT EXISTS idx_cliente_lista ON cliente (id_lista);

CREATE TABLE IF NOT EXISTS contacto_cliente (
    id_contacto         SERIAL          PRIMARY KEY,
    id_cliente          INTEGER         NOT NULL,
    nombre              VARCHAR(150)    NOT NULL,
    funcion             VARCHAR(100)    NULL,
    telefono            VARCHAR(50)     NULL,
    email               VARCHAR(255)    NULL,
    es_predeterminado   BOOLEAN         NOT NULL DEFAULT FALSE,
    activo              BOOLEAN         NOT NULL DEFAULT TRUE,
    fecha_alta          TIMESTAMPTZ     NOT NULL DEFAULT NOW(),
    fecha_modificacion  TIMESTAMPTZ     NULL,

    CONSTRAINT fk_contacto_cliente
        FOREIGN KEY (id_cliente) REFERENCES cliente (id_cliente)
        ON UPDATE RESTRICT ON DELETE RESTRICT
);

-- Un contacto predeterminado por funcion. Los que no declaran funcion comparten
-- el grupo vacio, asi que entre ellos tambien hay uno solo.
CREATE UNIQUE INDEX IF NOT EXISTS idx_contacto_predeterminado
    ON contacto_cliente (id_cliente, COALESCE(UPPER(TRIM(funcion)), ''))
    WHERE es_predeterminado AND activo;

CREATE INDEX IF NOT EXISTS idx_contacto_por_cliente ON contacto_cliente (id_cliente);
CREATE INDEX IF NOT EXISTS idx_contacto_email ON contacto_cliente (LOWER(email));

CREATE TABLE IF NOT EXISTS domicilio_cliente (
    id_domicilio                SERIAL          PRIMARY KEY,
    id_cliente                  INTEGER         NOT NULL,
    calle                       VARCHAR(200)    NOT NULL,
    numero                      VARCHAR(20)     NULL,
    piso                        VARCHAR(20)     NULL,
    departamento                VARCHAR(20)     NULL,
    localidad                   VARCHAR(150)    NOT NULL,
    provincia                   VARCHAR(150)    NULL,
    codigo_postal               VARCHAR(20)     NULL,
    referencia                  VARCHAR(300)    NULL,
    es_comercial                BOOLEAN         NOT NULL DEFAULT FALSE,
    es_facturacion              BOOLEAN         NOT NULL DEFAULT FALSE,
    es_entrega                  BOOLEAN         NOT NULL DEFAULT FALSE,
    es_entrega_predeterminado   BOOLEAN         NOT NULL DEFAULT FALSE,
    activo                      BOOLEAN         NOT NULL DEFAULT TRUE,
    fecha_alta                  TIMESTAMPTZ     NOT NULL DEFAULT NOW(),
    fecha_modificacion          TIMESTAMPTZ     NULL,

    CONSTRAINT fk_domicilio_cliente
        FOREIGN KEY (id_cliente) REFERENCES cliente (id_cliente)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    -- Un domicilio sin clasificacion no se usaria en ningun lado: la carga
    -- quedaria hecha y el usuario no entenderia por que no aparece.
    CONSTRAINT ck_domicilio_clasificacion
        CHECK (es_comercial OR es_facturacion OR es_entrega),
    -- El predeterminado de entrega tiene que ser, antes que nada, de entrega.
    CONSTRAINT ck_domicilio_entrega_predeterminado
        CHECK (NOT es_entrega_predeterminado OR es_entrega)
);

CREATE UNIQUE INDEX IF NOT EXISTS idx_domicilio_entrega_predeterminado
    ON domicilio_cliente (id_cliente)
    WHERE es_entrega_predeterminado AND activo;

CREATE INDEX IF NOT EXISTS idx_domicilio_por_cliente ON domicilio_cliente (id_cliente);

-- Sucursales donde el cliente puede comprar. La principal es una fila marcada y
-- no una columna de cliente: guardarla en los dos lados crea dos lugares que
-- pueden decir cosas distintas, y alguna operacion va a actualizar uno solo.
CREATE TABLE IF NOT EXISTS cliente_sucursal (
    id_cliente      INTEGER         NOT NULL,
    id_sucursal     INTEGER         NOT NULL,
    es_principal    BOOLEAN         NOT NULL DEFAULT FALSE,
    activo          BOOLEAN         NOT NULL DEFAULT TRUE,
    id_usuario      INTEGER         NOT NULL,
    fecha_alta      TIMESTAMPTZ     NOT NULL DEFAULT NOW(),

    CONSTRAINT pk_cliente_sucursal PRIMARY KEY (id_cliente, id_sucursal),
    CONSTRAINT fk_cliente_sucursal_cliente
        FOREIGN KEY (id_cliente) REFERENCES cliente (id_cliente)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_cliente_sucursal_sucursal
        FOREIGN KEY (id_sucursal) REFERENCES sucursal (id_sucursal)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_cliente_sucursal_usuario
        FOREIGN KEY (id_usuario) REFERENCES usuarios (id_usuario)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    -- La sucursal principal queda habilitada por definicion: es la misma fila.
    CONSTRAINT ck_cliente_sucursal_principal
        CHECK (NOT es_principal OR activo)
);

CREATE UNIQUE INDEX IF NOT EXISTS idx_cliente_sucursal_principal
    ON cliente_sucursal (id_cliente)
    WHERE es_principal AND activo;

CREATE INDEX IF NOT EXISTS idx_cliente_sucursal_sucursal ON cliente_sucursal (id_sucursal);

-- Asignacion comercial. Vendedor y preventista viven en tablas separadas aunque
-- hoy tengan la misma forma: son relaciones distintas y es previsible que una
-- gane atributos que la otra no necesita. Separar despues obliga a migrar datos
-- que ya estan cargados; duplicar la forma ahora es barato.
--
-- Que sean dos tablas es ademas lo que permite que un vendedor y un preventista
-- coexistan: con una sola, la restriccion de exclusion los veria como conflicto
-- salvo agregando el tipo a la clave.
CREATE TABLE IF NOT EXISTS cliente_vendedor (
    id_asignacion       BIGSERIAL       PRIMARY KEY,
    id_cliente          INTEGER         NOT NULL,
    id_usuario          INTEGER         NOT NULL,
    vigencia            TSTZRANGE       NOT NULL,
    id_usuario_asigna   INTEGER         NOT NULL,
    fecha_alta          TIMESTAMPTZ     NOT NULL DEFAULT NOW(),

    CONSTRAINT fk_cliente_vendedor_cliente
        FOREIGN KEY (id_cliente) REFERENCES cliente (id_cliente)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_cliente_vendedor_usuario
        FOREIGN KEY (id_usuario) REFERENCES usuarios (id_usuario)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_cliente_vendedor_asigna
        FOREIGN KEY (id_usuario_asigna) REFERENCES usuarios (id_usuario)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT ck_cliente_vendedor_vigencia
        CHECK (
            NOT isempty(vigencia)
            AND lower(vigencia) IS NOT NULL
            AND upper(vigencia) IS NOT NULL
            AND lower_inc(vigencia)
            AND NOT upper_inc(vigencia)),
    CONSTRAINT ex_cliente_vendedor_vigencia
        EXCLUDE USING gist (id_cliente WITH =, vigencia WITH &&)
);

CREATE INDEX IF NOT EXISTS idx_cliente_vendedor_usuario ON cliente_vendedor (id_usuario);

CREATE TABLE IF NOT EXISTS cliente_preventista (
    id_asignacion       BIGSERIAL       PRIMARY KEY,
    id_cliente          INTEGER         NOT NULL,
    id_usuario          INTEGER         NOT NULL,
    vigencia            TSTZRANGE       NOT NULL,
    id_usuario_asigna   INTEGER         NOT NULL,
    fecha_alta          TIMESTAMPTZ     NOT NULL DEFAULT NOW(),

    CONSTRAINT fk_cliente_preventista_cliente
        FOREIGN KEY (id_cliente) REFERENCES cliente (id_cliente)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_cliente_preventista_usuario
        FOREIGN KEY (id_usuario) REFERENCES usuarios (id_usuario)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT fk_cliente_preventista_asigna
        FOREIGN KEY (id_usuario_asigna) REFERENCES usuarios (id_usuario)
        ON UPDATE RESTRICT ON DELETE RESTRICT,
    CONSTRAINT ck_cliente_preventista_vigencia
        CHECK (
            NOT isempty(vigencia)
            AND lower(vigencia) IS NOT NULL
            AND upper(vigencia) IS NOT NULL
            AND lower_inc(vigencia)
            AND NOT upper_inc(vigencia)),
    CONSTRAINT ex_cliente_preventista_vigencia
        EXCLUDE USING gist (id_cliente WITH =, vigencia WITH &&)
);

CREATE INDEX IF NOT EXISTS idx_cliente_preventista_usuario ON cliente_preventista (id_usuario);
