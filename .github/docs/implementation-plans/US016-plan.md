# Plan de implementación US016

Historia: `../user-stories/US016.md`
Plan anterior: `US015-plan.md`
Decisiones transversales: `../architecture/decisiones-transversales.md`

## Objetivo

Tomar y confirmar pedidos comerciales desde Web Core, Web B2B y Mobile: un
borrador con renglones cotizados por el servidor, y una confirmación idempotente
que numera el pedido, lo deja `INGRESADO` y congela una instantánea de todo lo
que después podría cambiar.

Confirmar no reserva ni descuenta stock. Aprobar, reservar, preparar y despachar
son US017.

## Estado de partida

- US011 dejó las presentaciones vendibles y las reglas de granel: mínimo,
  incremento y precisión por unidad.
- US014 dejó `CotizacionService`, que ya resuelve un precio y calcula un
  subtotal con el redondeo de D001 aplicado una sola vez. **Esta historia no
  vuelve a calcular precios: los pide.**
- US015 dejó el padrón, las sucursales habilitadas, los domicilios con su
  predeterminado de entrega, el contexto de portal bajo `/api/portal` y las
  carteras con su intersección de alcance.
- US013 dejó el precedente de instantánea en `orden_compra_renglon` y el uso de
  `IdempotenciaService`, que implementa D005 y ya está probado.
- D006 fija la numeración: una secuencia por tipo de documento, global para la
  empresa, con huecos admitidos.
- **El inventario existe pero esta historia no lo toca.** `existencia` sirve
  solo para responder `DISPONIBLE` o `SIN_STOCK`, y ese dato es informativo.
- Es la primera historia en la que **los tres frontends escriben**, y la primera
  en la que un cliente externo crea un documento.

## Decisiones

- **El borrador se persiste, no vive en el navegador.** La historia habla de
  modificarlo y de que su creador lo retome, y un carrito en memoria se pierde
  cuando el vendedor cambia de pantalla en la calle. El costo es que un borrador
  abandonado queda en la tabla; se acepta, porque un borrador no consume número
  ni stock.
- **El número se asigna al confirmar, no al crear.** `numero` es nulo mientras
  el pedido es borrador. Numerar borradores gastaría la secuencia con documentos
  que nunca existieron, y la historia pide numeración al confirmar.
- **El servidor recalcula todo al confirmar y el total que envía el cliente solo
  sirve para detectar que cambió.** El request de confirmación lleva el total
  que el usuario vio; si el recálculo da otro, la respuesta es `409` con el
  total nuevo y el detalle de qué renglón cambió. Una segunda confirmación con
  el total nuevo procede. **Ese número nunca se usa para cobrar**: se compara, no
  se guarda. Es lo que la historia pide con "se informa el nuevo total y se
  exige aceptación".
- **La instantánea se toma al confirmar y no al agregar el renglón.** Mientras
  es borrador, el pedido se recotiza cada vez que se lo abre, porque eso es lo
  que el usuario espera ver. Al confirmar se congela. Copiar antes obligaría a
  decidir cuándo refrescar la copia, y esa es exactamente la pregunta que la
  instantánea existe para no tener.
- **El renglón guarda la modalidad, no solo el producto.** `id_presentacion`
  nulo es el granel, igual que en los precios de V013. Un mismo producto puede
  aparecer dos veces en un pedido si cada renglón identifica su modalidad, que
  es lo que la historia pide.
- **El pedido pertenece a una sola sucursal y eso lo garantiza la cabecera**,
  no una validación por renglón: el surtido y el precio dependen de la sucursal,
  así que un pedido con dos sucursales sería dos pedidos.
- **El portal nunca recibe el identificador del cliente.** Se reutiliza el
  espacio `/api/portal` de US015: el cliente sale del vínculo de la sesión y el
  preventista lo elige de su cartera. El edge case "usuario B2B manipula el
  identificador" no se resuelve rechazándolo, sino no aceptándolo nunca.
- **La señal de stock es un booleano por modalidad y no una cantidad.** Se
  calcula sumando `existencia` de los depósitos de la sucursal y comparando
  contra lo pedido. La historia prohíbe exponer cantidades exactas al portal, y
  la forma más simple de no exponerlas es que el tipo que viaja no las tenga.
- **La confirmación es idempotente con el mecanismo de D005**, tal cual lo usa
  la recepción de US013. No se estrena nada.
- **Cancelar es un estado, no un borrado.** `CANCELADO` con motivo, fecha y
  usuario. Un pedido cancelado sigue consultable.
- **Un borrador abierto por cliente, sucursal y usuario.** Índice único parcial
  mientras el estado es `BORRADOR`. Pedir "nuevo pedido" para un comercio que ya
  tiene uno empezado devuelve ese, en lugar de dejar tres carritos a medias sin
  que nadie sepa cuál era el bueno.
- **El comercio puede cancelar su propio pedido mientras no esté aprobado.** El
  AC dice "su creador o un usuario interno autorizado", y si la cuenta lo cargó
  puede arrepentirse. Queda registrado igual que cualquier otra cancelación.
- **La cartera limita al vendedor, no a administración.** `ADMINISTRADOR` y
  `ADMINISTRACION` toman pedidos de cualquier cliente activo dentro de las
  sucursales de su propio alcance; `VENDEDOR` solo de su cartera asignada. La
  restricción sigue al rol y no a la pantalla: si siguiera a la pantalla, un
  vendedor saltearía su cartera entrando por Web Core.

## Modelo de datos

```text
pedido(id_pedido, numero, id_cliente, id_sucursal, id_lista, canal, estado,
       id_usuario_creador, id_vendedor, id_preventista,
       id_domicilio_entrega, moneda, total,
       fecha_documento, fecha_confirmacion, fecha_cancelacion,
       motivo_cancelacion, observacion,
       -- instantánea comercial, escrita al confirmar
       razon_social_cliente, identificacion_cliente, domicilio_entrega)

pedido_renglon(id_renglon, id_pedido, id_producto, id_presentacion,
       cantidad, precio_unitario, subtotal,
       -- instantánea, escrita al confirmar
       codigo_producto, nombre_producto, sku_presentacion, nombre_presentacion,
       unidad, factor_aplicado, origen_precio)
```

Restricciones locales:

- `CREATE SEQUENCE seq_pedido`, igual que `seq_orden_compra` de V012.
- `numero` único, y nulo solo mientras el estado es `BORRADOR`:
  `CHECK ((estado = 'BORRADOR') = (numero IS NULL))`.
- `estado IN ('BORRADOR', 'INGRESADO', 'CANCELADO')`.
- `canal IN ('WEB_CORE', 'WEB_B2B', 'MOBILE')`.
- `cantidad > 0`, `precio_unitario >= 0`, `subtotal >= 0`, `total >= 0`.
- Clave foránea compuesta a `presentacion (id_presentacion, id_producto)`, la
  misma que habilitó V013: un renglón no puede apuntar a la presentación de otro
  producto.
- Un renglón por modalidad dentro del pedido: índice único sobre
  `(id_pedido, id_producto, COALESCE(id_presentacion, 0))`. Dos renglones de la
  misma modalidad son una cantidad mal sumada, no dos líneas.
- `id_vendedor` e `id_preventista` son nulos según el canal, y ninguno de los
  dos es obligatorio: un pedido cargado desde Web Core por administración no
  tiene por qué tenerlos.
- Un solo borrador abierto por cliente, sucursal y usuario: índice único parcial
  `WHERE estado = 'BORRADOR'`.
- El número y la instantánea aparecen juntos, al confirmar:
  `CHECK ((numero IS NULL) = (fecha_confirmacion IS NULL))`. Un borrador
  cancelado queda `CANCELADO` **sin** número, así que la condición no puede
  atarse al estado.

`origen_precio` guarda si el importe salió del global o del override de la
sucursal. Es el mismo dato que `CotizacionService` ya devuelve, y sin él la
auditoría de un pedido viejo no puede explicar de dónde salió el número.

## Etapas

1. **Borrador.** Crear, agregar y quitar renglones, recotizar y editar el
   domicilio.
2. **Confirmación.** Revalidación, numeración, instantánea, idempotencia y
   aceptación del total cambiado.
3. **Consulta y cancelación.** Bandeja con filtros y cancelación con motivo.
4. **Catálogo cotizable.** La consulta por sucursal con precio vigente, surtido
   y señal de stock.
5. **Web Core.** Toma asistida y bandeja.
6. **Portales.** Catálogo, carrito e historial en Web B2B; toma en Mobile.

Se entrega en dos partes, cortando después de la etapa 3:

- **Primera entrega**: etapas 1, 2, 3 y 5. El pedido completo desde Web Core.
- **Segunda entrega**: etapas 4 y 6. El catálogo cotizable y los portales.

El corte deja el documento y sus reglas cerrados antes de construir tres
frontends encima. Si el modelo del pedido está mal, se descubre con una pantalla
hecha y no con cuatro.

## Secuencia

Primera entrega:

1. Escribir `V018` con la secuencia, las dos tablas y sus restricciones.
2. Registrar en la solución, validar y aplicar contra PostgreSQL.
3. Implementar el módulo `Pedidos`: repositorio y servicio del borrador,
   apoyado en `CotizacionService` para cada renglón.
4. Implementar la confirmación: revalidación, numeración, instantánea e
   idempotencia.
5. Implementar consulta y cancelación.
6. Registrar la política `PedidosTomar` de D012 y ampliar la matriz.
7. Exponer los endpoints de administración.
8. Construir la toma y la bandeja en Web Core.
9. Escribir las pruebas de cotización, instantánea, idempotencia y estados.

Segunda entrega:

10. Implementar el catálogo cotizable por sucursal con su señal de stock.
11. Exponer los endpoints del portal, sin identificador de cliente.
12. Construir catálogo, carrito e historial en Web B2B.
13. Construir la toma en Mobile.
14. Escribir las pruebas de aislamiento y de alcance sobre los pedidos.

## Validación

```powershell
dotnet build .\DistribuidoraMayorista.sln
dotnet test .\DistribuidoraMayorista.sln
.\scripts\validate-database-scripts.ps1
dotnet run --project .\src\Distribuidora.DatabaseMigrator -- run
npm run lint --prefix .\src\Distribuidora.Web.Core
npm run build --prefix .\src\Distribuidora.Web.Core
npm run lint --prefix .\src\Distribuidora.Web.B2B
npm run build --prefix .\src\Distribuidora.Web.B2B
npm run lint --prefix .\src\Distribuidora.Mobile
npm run build --prefix .\src\Distribuidora.Mobile
```

Casos obligatorios:

- Pedido por unidad, pack, blíster y granel, cada uno con su precio propio.
- Cantidad de granel fuera del incremento: se rechaza sin redondear.
- Cantidad fraccionada sobre una presentación: se rechaza.
- **Importe manipulado en el request: se ignora y el total lo pone el servidor.**
- Precio que cambia entre el borrador y la confirmación: `409` con el total
  nuevo, y la segunda confirmación con ese total procede.
- Producto o presentación inactivada antes de confirmar: el renglón se rechaza.
- Modalidad sin precio vigente: no se puede confirmar.
- Modalidad excluida del surtido de la sucursal: no se puede agregar.
- Confirmar dos veces con la misma clave de idempotencia: un solo pedido y un
  solo número.
- Confirmar con la misma clave y un cuerpo distinto: `409`.
- **Dos confirmaciones concurrentes del mismo borrador: un solo número.**
- Instantánea: cambiar precio, nombre de producto, razón social y domicilio
  después de confirmar no altera el pedido.
- Cancelar un ingresado: queda `CANCELADO` con motivo, y el inventario no se
  movió.
- Cancelar un borrador: no consumió número.
- Cuenta `CLIENTE`: crea y consulta solo pedidos de su comercio, y pedir uno
  ajeno responde `404`.
- Varias cuentas del mismo comercio comparten el historial.
- Preventista: solo clientes de su cartera y sucursales de la intersección.
- Vendedor: solo su cartera, y no puede reemplazar precios.
- El portal no recibe cantidades de stock en ninguna respuesta.
- Cada combinación de rol y política nueva.

## Riesgos

- **Es la primera vez que un usuario externo escribe en la base.** El aislamiento
  de US015 está probado para lectura; acá pasa a decidir sobre qué cliente se
  crea un documento. Las pruebas tienen que intentar crear un pedido para un
  comercio ajeno de frente, no comprobar que una lista salió filtrada.
- **La recotización del borrador y el recálculo de la confirmación tienen que
  dar lo mismo.** Si se implementan por caminos distintos, un pedido se confirma
  con un total que nadie vio. Las dos pasan por `CotizacionService`.
- El catálogo cotizable es la consulta más pesada del proyecto: cruza productos,
  presentaciones, precios con vigencia, exclusiones y existencias. Conviene
  medirla con los datos de demostración antes de construir el carrito encima.
- La señal de stock se calcula sin bloquear nada y puede quedar vieja entre que
  se muestra y se confirma. Es informativa por definición de la historia; el
  compromiso real lo toma US017.

## Condiciones de parada

- Se pide reservar o descontar stock al confirmar: es US017.
- Se piden descuentos, promociones o impuestos: fuera del alcance.
- Se pide facturación, cobranza o cuenta corriente: fuera del alcance.
- Se pide funcionamiento offline o resolución de conflictos de sincronización:
  la propia historia lo deja para una historia independiente.
- Se pide editar un pedido ya ingresado: la regla de negocio dice que se cancela
  y se crea otro.
- Se pide reemplazar un precio a mano: explícitamente fuera de esta etapa.

## Resultado esperado

Un vendedor en la calle, un comercio desde el portal y una persona de
administración cargan el mismo pedido con las mismas reglas, y ninguno de los
tres decide el precio. Confirmado, el pedido dice qué se pidió, a cuánto y a
quién, y sigue diciendo lo mismo dentro de un año aunque el producto haya
cambiado de nombre tres veces.

## Estado de implementación

Primera entrega:

- [x] `V018` con la secuencia, las dos tablas y sus restricciones, aplicado
  contra PostgreSQL 17.10. Verificado con doce casos contra el motor: un solo
  borrador abierto por cliente, sucursal y usuario; borrador con número
  rechazado; confirmación sin instantánea rechazada; cancelación sin motivo ni
  usuario rechazada; borrador cancelado que queda sin número; presentación y
  granel conviviendo; la misma modalidad dos veces rechazada; presentación de
  otro producto rechazada por la clave foránea compuesta; cantidad cero y origen
  de precio fuera del conjunto rechazados.
- [x] Borrador con recotización en el servidor. La recotización de lectura y el
  recálculo de la confirmación son el mismo código.
- [x] Confirmación idempotente, con numeración e instantánea.
- [x] Aceptación del total cambiado.
- [x] Consulta y cancelación.
- [x] Política `PedidosTomar` y matriz ampliada.
- [x] Endpoints de administración.
- [x] Pantallas de Web Core: bandeja con filtros y toma asistida con
  recotización, aceptación del total cambiado y cancelación con motivo.
- [x] Pruebas de cotización, instantánea, idempotencia y estados: 21 casos
  contra PostgreSQL, incluidas dos confirmaciones concurrentes del mismo
  borrador.

Segunda entrega:

- [x] Catálogo cotizable por sucursal con señal de stock, con `V019` para el
  índice de ordenamiento. Medido antes de construirlo (ver abajo).
- [x] Endpoints del portal, sin identificador de cliente: catálogo, carrito,
  historial, confirmación idempotente y cancelación en `/api/portal`.
- [x] Catálogo, carrito e historial en Web B2B.
- [x] Toma de pedidos en Mobile.
- [x] Pruebas de aislamiento y alcance sobre pedidos: 30 casos contra
  PostgreSQL, entre ellos que una cuenta de comercio no lee, no modifica y no
  lista el pedido de otro comercio, y que la bandeja de un vendedor no se
  ensancha filtrando por un cliente ajeno.
- [x] La toma de Web Core pasa a ofrecer el catálogo cotizable en lugar del
  catálogo de productos: antes listaba productos sin precio o fuera del surtido
  y el usuario se enteraba al fallar el alta.

## Ajustes al plan durante la ejecución

- **La instantánea del renglón se arma con subconsultas correlacionadas**, no con
  un `LEFT JOIN` en el `FROM`: PostgreSQL no deja referenciar la tabla que se
  está actualizando dentro de una condición de join. Lo encontraron las pruebas
  de integración; el código compilaba.
- **La respuesta de una operación idempotente se serializaba en PascalCase.** Se
  escribe a mano y las opciones por omisión no son las de ASP.NET, así que el
  mismo objeto salía en dos formas distintas según se mandara o no la clave. El
  defecto estaba también en las recepciones de US013 y en los movimientos de
  US012, de antes de esta historia; se corrigió en los tres con una opción
  compartida en `IdempotenciaService`.
- **`fecha_prometida` e `id_usuario_cancela`** no estaban en el modelo del plan y
  la historia los pide: la primera como solicitud del cliente, el segundo para
  registrar quién canceló.
- **La condición del número no puede atarse al estado.** Un borrador cancelado
  queda `CANCELADO` y sin número, así que son tres reglas separadas en lugar de
  una equivalencia.
- **El catálogo se pagina por producto y no por modalidad.** Medido contra 5.000
  productos y 15.000 presentaciones: armar el catálogo entero y recortarlo con
  `LIMIT` tarda 54 ms y la página 2 cuesta igual que la 1, porque el `ORDER BY`
  obliga a materializar las 15.355 filas antes de quedarse con 50. Recortando
  primero la ventana de productos y expandiendo después solo esos, la misma
  página baja a 0,5 ms. La medición aportó tres cosas más:
  - **Las dos fuentes de precio van en un `UNION ALL` dentro de un solo `EXISTS`,
    no en un `OR` de dos.** Dan el mismo conjunto —se comprobó sobre los 3.750
    productos de la medición, sin una diferencia— pero el `OR` impide
    correlacionar y PostgreSQL lee las tablas de precios enteras: 5,7 ms contra
    0,5 ms.
  - **La ventana exige modalidad vendible con precio, no solo precio.** Con la
    condición laxa, 167 de 3.750 productos entraban a la página y salían después
    al no aportar ninguna modalidad, y cada página volvía corta.
  - **La página no trae el total y eso es deliberado.** Contarlo cuesta 88 ms
    contra 0,5 ms de la página, y crece con el catálogo mientras la página no.
    En su lugar se pide un producto de más y se informa si hay página siguiente.
  - `V019` agrega un único índice: los precios ya estaban cubiertos por
    `idx_precio_lista_clave` y por los índices gist de las restricciones de
    exclusión de V013, y la señal de stock por `pk_existencia`.
- **La protección del último administrador no se sostenía bajo concurrencia**
  (defecto de US020, encontrado por su propia prueba, que fallaba de forma
  intermitente solo con la suite completa). La condición viajaba dentro del
  `UPDATE`, pero en READ COMMITTED PostgreSQL reevalúa la fila que la sentencia
  modifica y no las filas ajenas que mira la subconsulta: dos inactivaciones
  simultáneas veían cada una al otro administrador todavía activo y las dos
  pasaban. Se corrigió bloqueando a los administradores activos antes de
  contarlos, en la inactivación y en el cambio de rol.
- **`PedidosTomar` no incluía `PREVENTISTA`**, así que un preventista no podía
  tomar pedidos por ningún lado: el portal es de comercios y `/api/pedidos` lo
  rechazaba. Toda la lógica de su cartera dentro de `PedidoService` era
  inalcanzable. El rol se agregó a la política.
- **La bandeja no aplicaba la cartera.** `GET /api/pedidos` sin filtros devolvía
  los pedidos de toda la instalación a un vendedor, y `GET /api/pedidos/{id}` no
  comprobaba acceso. El recorte pasó al servicio, donde ninguna ruta puede
  saltearlo: filtrar por un cliente ajeno tampoco lo ensancha.

## Punto de retomada

**US016 terminada.** 439 pruebas en verde y estables sobre cinco corridas
completas, lint y build limpios en los tres frontends, y el catálogo recorrido
contra la aplicación: importe global en una sucursal y sobrescrito en la otra,
granel con su mínimo e incremento, señal de stock booleana y rechazo con
`sucursal_no_habilitada` para un comercio que no compra ahí.

Lo que sigue es **US017**: aprobación, reserva, preparación y despacho. Confirmar
un pedido no toca inventario, así que la reserva arranca de cero.

Lo que conviene resolver primero dentro de ese paso, porque condiciona el resto:
**cómo se arma la consulta y cuánto tarda**. Cruza productos, presentaciones,
precios con vigencia, exclusiones y existencias, y es la más pesada del proyecto.
Conviene medirla con los datos de `D003` antes de construir el carrito encima:
si hay que materializar algo, es mucho más barato descubrirlo ahora.

Lo que ya no hace falta decidir: el pedido, su numeración, su instantánea y sus
reglas de alcance están cerrados y probados. Los portales agregan quién puede
crearlo y desde dónde, no cómo funciona.
