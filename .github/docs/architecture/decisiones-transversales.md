# Decisiones transversales

> Documento vivo. Ultima revision: 2026-07-30.

Decisiones que atraviesan varias historias y que ninguna de ellas fijaba por si
sola. Los planes de implementacion de US011 en adelante deben respetarlas sin
volver a discutirlas. Cambiarlas requiere actualizar este documento y las
historias afectadas.

## D001 - Tipos numericos

| Concepto | Tipo PostgreSQL | Motivo |
| --- | --- | --- |
| Cantidad en unidad base | `NUMERIC(18,3)` | US011 y US012 admiten hasta tres decimales para masa y volumen |
| Factor de conversion | `NUMERIC(18,6)` | Convertir gramos a kilogramos o mililitros a litros sin perdida |
| Importe monetario | `NUMERIC(18,2)` | US014 fija dos decimales para toda la instalacion |

Reglas asociadas:

- Ningun importe ni cantidad usa punto flotante binario en base de datos, en el
  backend ni en el contrato de la API.
- `NUMERIC` mapea a `System.Decimal` sin conversion intermedia.
- La dimension `CANTIDAD` exige cantidades base enteras; la validacion es de
  aplicacion, no de columna.
- Cada unidad de medida declara su propia precision. La columna admite el maximo
  y la validacion aplica la precision de la unidad.
- El redondeo monetario es al par y se aplica una sola vez sobre el subtotal.

## D002 - Alcance de sucursal de usuarios internos

`usuario_sucursal` se crea en **US012**, junto con empresa, sucursales y
depositos, no en US015.

Motivo: US012 introduce transferencias entre depositos y US013 crea ordenes de
compra por sucursal. Ambas necesitan saber en que sucursales puede operar un
usuario interno. Definirlo en US015 obligaria a reescribir despues la
autorizacion de compras, precios e inventario.

- Un usuario interno tiene una o mas sucursales asignadas y una predeterminada.
- La API rechaza toda operacion sobre documentos de una sucursal fuera del
  alcance del usuario.
- US015 extiende el modelo con `cliente_sucursal` y `cliente_preventista`, y con
  la interseccion entre el alcance del usuario y las sucursales habilitadas al
  cliente.

## D003 - Precios globales con override por sucursal

Corrige lo que US014 y la arquitectura describian como importes por sucursal.

- Una lista de precios define un **importe global** por producto y modalidad de
  venta, con vigencia.
- Una sucursal puede **sobrescribir** ese importe. Si no lo hace, se aplica el
  global.
- La resolucion ocurre siempre en el backend: override vigente de la sucursal
  si existe, si no el global vigente, si no el producto no se cotiza.
- Las reglas de vigencia, prohibicion de solapamientos y conservacion del
  historico valen en ambos niveles.

```text
precio_lista(tipo_lista, producto, modalidad, importe, vigencia)
precio_lista_sucursal(tipo_lista, sucursal, producto, modalidad, importe, vigencia)
```

## D004 - Surtido por exclusion

- Por defecto, una sucursal ofrece todo producto vendible con precio global
  vigente en la lista del cliente.
- Una sucursal puede **excluir** productos o modalidades que no comercializa.
- Un alta de producto no obliga a habilitarlo sucursal por sucursal.

```text
exclusion_surtido_sucursal(sucursal, producto, modalidad)
```

Catalogo de una sucursal = productos con precio global vigente, menos las
exclusiones de esa sucursal, con el importe sobrescrito cuando exista.

## D005 - Idempotencia

Mecanismo unico para US012, US013, US016, US017 y US018.

- El cliente envia el encabezado `Idempotency-Key` con un identificador que
  genera el mismo.
- El servidor persiste clave, usuario, operacion, hash del cuerpo, respuesta y
  estado.
- Repetir la misma clave con el mismo cuerpo devuelve la respuesta original sin
  reejecutar la operacion.
- La misma clave con un cuerpo distinto responde `409`.
- Retencion inicial de 7 dias, purgada por un servicio en segundo plano con
  advisory lock, igual que la limpieza de sesiones de US010.

```text
idempotencia(clave, id_usuario, operacion, hash_cuerpo, respuesta, estado, fecha_creacion)
```

## D006 - Numeracion de documentos

- Una secuencia PostgreSQL por tipo de documento, global para la empresa.
- **Se admiten huecos.** Una transaccion abortada consume un numero.
- No se serializa la creacion de documentos para evitar saltos.

Aplica a pedidos, ordenes de compra, recepciones, ordenes de produccion y
despachos. No existe facturacion fiscal en el alcance actual, por lo que no hay
requisito de correlatividad estricta. Si aparece, requiere una decision nueva y
un mecanismo distinto para el documento fiscal, no para estos.

## D007 - Avisos al usuario

No se implementa un subsistema de notificaciones.

- El estado del documento es la fuente de verdad. Un pedido en
  `AJUSTE_PENDIENTE` aparece en la bandeja de pendientes de su creador.
- Cada cliente consulta su bandeja y muestra el vencimiento de la propuesta.
- No hay tabla de notificaciones, correo ni push. Si el negocio los necesita,
  requieren una historia propia.

## D008 - Administracion de usuarios

Se incorpora **US020 - Administracion de usuarios y credenciales**, planificada
antes de US015.

Motivo: US015 asigna carteras y sucursales a usuarios `VENDEDOR` y
`PREVENTISTA` que ninguna historia crea. Hoy los unicos usuarios existentes
provienen del seed de desarrollo, y US010 dejo preparada la revocacion de
sesiones para un cambio de password que no existe.

Nuevo orden del backlog: US011, US012, US013, US014, US020, US015, US016,
US017, US018, US019.

## D009 - Tipos de medicion y unidades

El tipo de medicion es un catalogo propio; cada unidad pertenece a un tipo y
declara su factor respecto de la unidad de referencia de ese tipo.

```text
tipo_medicion(codigo, nombre, codigo_unidad_referencia)
unidad_medida(codigo, id_tipo_medicion, nombre, simbolo, factor, decimales, activo)
```

Seed inicial:

| Tipo | Unidad | Simbolo | Factor | Decimales |
| --- | --- | --- | ---: | ---: |
| `CANTIDAD` | `UNIDAD` (referencia) | u | 1 | 0 |
| `MASA` | `KILOGRAMO` (referencia) | kg | 1 | 3 |
| `MASA` | `GRAMO` | g | 0,001 | 3 |
| `VOLUMEN` | `LITRO` (referencia) | L | 1 | 3 |
| `VOLUMEN` | `MILILITRO` | ml | 0,001 | 3 |

Reglas:

- Solo se convierte entre unidades del mismo tipo. Masa y volumen no se
  relacionan por densidad en este alcance.
- No se siembran `DOCENA`, `PACK` ni similares: son presentaciones, no unidades.
  US011 lo establece expresamente.
- Agregar un tipo nuevo, por ejemplo `LONGITUD`, requiere una migracion
  incremental con su unidad de referencia; no se contempla en el alcance actual.
- Una unidad usada por un producto o presentacion no cambia de tipo ni de
  factor; solo puede inactivarse.

## D010 - Trabajos programados con Hangfire

Los procesos diferidos y recurrentes usan Hangfire con almacenamiento
PostgreSQL.

Primer uso: vencimiento de propuestas de US017. Un job recurrente **horario**
marca `PROPUESTA_VENCIDA` las propuestas con mas de 24 horas y libera sus
reservas temporales.

La frecuencia horaria es deliberada. Un barrido diario dejaria el vencimiento
real entre 24 y 48 horas segun la hora en que se genero la propuesta, y el
stock reservado durante todo ese lapso. Con barrido horario el desvio maximo es
de una hora y US017 puede sostener su promesa de 24 horas.

Reglas:

- La expiracion tambien se valida al aceptar una propuesta. El job es el
  mecanismo de barrido, no la unica defensa: una propuesta vencida no puede
  aceptarse aunque el job todavia no la haya procesado.
- Cada job es idempotente y seguro ante ejecuciones superpuestas.
- Hangfire administra su propio esquema. Queda fuera del alcance del migrador
  de US007, que solo gobierna el esquema de negocio. La cuenta de aplicacion
  necesita permisos para ese esquema separado.
- El dashboard de Hangfire no se expone sin autenticacion. Si se habilita,
  requiere la politica de administracion interna.
- `SessionCleanupBackgroundService` de US010 sigue como esta. Su migracion a
  Hangfire puede evaluarse despues; no se hace junto con esta incorporacion.

## D011 - Material de empaque diferido

US017 preveia consumir un material de empaque generico como insumo al fraccionar
granel. Queda **fuera de este MVP**: el modelo de embalaje y su reposicion
necesitan definirse antes.

Consecuencia: al fraccionar granel se registra el consumo del producto, el
remanente del contenedor y los ajustes por rotura o faltante, pero no se
descuenta ningun material de empaque.

## D014 - React Router y el aviso de seguridad que queda abierto

Web Core usa `react-router-dom` en su ultima version publicada. `npm audit`
reporta un aviso alto que **no tiene correccion disponible** y se acepta a
conciencia.

El cuadro completo, verificado el 2026-08-01:

- Hasta 7.17.0 hay catorce avisos, varios relevantes para una SPA: open redirect
  en `<Link>` y `useNavigate`, XSS por redireccion abierta y otros. Se corrigen
  en 7.18.0.
- De 7.12.0 a 8.2.0 hay un aviso por CSRF en **modo RSC**
  (GHSA-qwww-vcr4-c8h2), sin version corregida publicada.

No existe ninguna version que evite ambos conjuntos. Se elige la ultima, 7.18.2:
corrige los catorce avisos que si aplican a una aplicacion de cliente y conserva
solo el de RSC.

Ese aviso no aplica a esta instalacion: Web Core es una SPA servida por Vite
que consume una API ASP.NET separada. No hay React Server Components, ni
servidor de React Router, ni server actions, que es la superficie que el aviso
describe. Si en el futuro se adopta el modo framework o RSC, esta decision debe
revisarse antes.

Queda ademas `brace-expansion` por debajo de 1.1.17, que llega por
`eslint > minimatch`. Es una dependencia de desarrollo, no viaja al navegador y
su impacto es una denegacion de servicio en tiempo de lint.

## D013 - Version de PostgreSQL

La version de referencia es **PostgreSQL 17**. El desarrollo local usa
`postgres:17-alpine` en Docker, publicado en el puerto 5433.

- Nada de lo escrito depende de caracteristicas exclusivas de la 17; los
  scripts funcionan desde la 13 en adelante, que es el minimo de Npgsql 9.
- US014 introduce la extension `btree_gist`, la primera del proyecto, para
  prohibir vigencias solapadas con `EXCLUDE USING gist`. Existe desde mucho
  antes de la 13, asi que el compromiso anterior se mantiene, pero **el usuario
  del migrador necesita permiso para `CREATE EXTENSION`**. En el Docker local es
  `postgres` y funciona; en un ambiente donde no sea superusuario hay que
  instalarla aparte antes de correr la cadena.
- El puerto 5433 evita el conflicto con una instalacion nativa en el 5432.
- El migrador necesita `DOTNET_ENVIRONMENT=Development` para leer User Secrets.
  Es un CLI: sin esa variable arranca en `Production`, donde el proveedor de
  User Secrets no se registra.

## D015 - Checksum de scripts independiente del fin de linea

`schema_versions` guarda el SHA-256 de cada script y el migrador rechaza la
cadena si difiere. Calculado sobre los bytes crudos, ese hash depende de
`core.autocrlf` y del editor: el mismo script sacado en una maquina con CRLF y
en otra con LF daba dos hashes distintos y bloqueaba la cadena entera sin que
hubiera cambiado una sola sentencia. Fue exactamente lo que paso al retomar
US014, con la base de desarrollo trabada en V008.

- El checksum se calcula sobre el contenido con CRLF llevado a LF. Un retorno
  de carro suelto no se toca: si el script cambia, el hash cambia.
- El script se ejecuta siempre con sus bytes originales. Solo el hash se
  normaliza.
- `.gitattributes` fija ademas `*.sql text eol=lf`, de modo que un clon nuevo
  saca los scripts en LF en cualquier sistema. Es defensa en profundidad, no la
  garantia: la garantia es la normalizacion del hash.
- Un ambiente cuya base ya tenga checksums calculados sobre bytes CRLF necesita
  recrearse o corregir el diario. No hay migracion automatica y no hace falta:
  la cadena versionada reconstruye el esquema desde cero.

## D012 - Politicas de autorizacion

Las cinco politicas de US009 se conservan. Las historias US011 a US020 agregan
dieciocho politicas por capacidad. Ningun endpoint declara listas de roles en
linea.

Roles: **A** administrador, **D** directivo, **ADM** administracion,
**V** vendedor, **R** repartidor, **C** cliente, **P** preventista.

| Politica | A | D | ADM | V | R | C | P | Origen |
| --- | :-: | :-: | :-: | :-: | :-: | :-: | :-: | --- |
| `AdministracionInterna` | x | | x | | | | | US009 |
| `ConsultaDirectiva` | x | x | | | | | | US009 |
| `OperacionComercial` | x | | x | x | | | | US009 |
| `OperacionReparto` | x | | | | x | | | US009 |
| `PortalCliente` | | | | | | x | | US009 |
| `PortalPreventista` | | | | | | | x | US015 |
| `CatalogoAdministrar` | x | | x | | | | | US011 |
| `CatalogoConsultar` | x | x | x | x | | | | US011 |
| `InventarioConsultar` | x | x | x | | | | | US012 |
| `InventarioOperar` | x | | x | | | | | US012 |
| `InventarioAjustar` | x | | x | | | | | US012 |
| `ComprasOperar` | x | | x | | | | | US013 |
| `ComprasExcepcion` | x | | x | | | | | US013 |
| `PreciosAdministrar` | x | | x | | | | | US014 |
| `ClientesAdministrar` | x | | x | | | | | US015 |
| `PedidosTomar` | x | | x | x | | | | US016 |
| `PedidosAprobar` | x | | x | | | | | US017 |
| `PedidosPreparar` | x | | x | | | | | US017 |
| `PedidosDespachar` | x | | x | | | | | US017 |
| `ProduccionOperar` | x | | x | | | | | US018 |
| `ProduccionAprobar` | x | | x | | | | | US018 |
| `TrazabilidadConsultar` | x | x | x | | | | | US019 |
| `UsuariosAdministrar` | x | | x | | | | | US020 |

Criterios:

- La politica nombra la capacidad, no el rol. Hoy la mayoria resuelve a
  `ADMINISTRADOR` y `ADMINISTRACION`; cuando exista un rol de deposito o de
  compras se le asignan las politicas correspondientes sin tocar endpoints.
- `ComprasExcepcion`, `PedidosAprobar` y `ProduccionAprobar` estan separadas
  porque US013, US017 y US018 exigen autorizacion especifica para recepcion
  directa, costo real divergente y aprobacion.
- El acceso de `ADMINISTRADOR` a los portales no se presume, igual que en US009.
  Actuar como cliente requeriria una funcion explicita de impersonacion.
- `REPARTIDOR` no recibe capacidades nuevas. Conserva `OperacionReparto` y queda
  sin operaciones reales hasta que exista la historia de reparto y entregas.
  Despachar mercaderia no se asigna a quien la transporta.
- `UsuariosAdministrar` alcanza a `ADMINISTRACION`, pero **asignar o quitar el
  rol `ADMINISTRADOR` exige ser `ADMINISTRADOR`**. Impide que una cuenta de
  backoffice se autoeleve creando un administrador y entrando con el.
- La matriz de pruebas de US009 se amplia con cada politica nueva: cada
  combinacion rol/politica necesita su caso.
