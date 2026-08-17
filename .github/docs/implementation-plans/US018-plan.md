# Plan de implementación US018

Historia: `../user-stories/US018.md`
Decisiones transversales: `../architecture/decisiones-transversales.md`

## Objetivo

Definir recetas versionadas para productos elaborables y registrar
elaboraciones: aprobar una orden reserva sus insumos, completarla los consume y
genera el ingreso del producto terminado, todo en una transacción.

Es la otra vía por la que entra mercadería. Hasta hoy el stock solo aparece por
compra: US013 recibe del proveedor y US012 lo registra. Un producto que la casa
fabrica no tiene forma de existir.

## Estado de partida

Lo que ya existe y esta historia usa sin construirlo:

- **US011** deja `producto.elaborable`, la unidad base por producto,
  `tipo_fisico` con `SIMPLE`, `UNITARIO_EMPAQUETADO` y `GRANEL`, y `Cantidades`
  con la validación de precisión, mínimo e incremento. El escalado de una receta
  es el mismo problema aritmético que la cantidad de venta a granel.
- **US012** deja `existencia`, los movimientos y
  `IAplicadorMovimientos.AplicarEnTransaccionAsync`, que aplica un movimiento
  dentro de una transacción ajena. Consumir insumos e ingresar producto
  terminado es exactamente ese caso, repetido.
- **US012** deja además `EfectoComposicion` con `EsContenedorReposicion` y
  `EsPresentacionBase`, y el ingreso ya sabe crear contenedores de granel
  cerrados. La composición física de salida no hay que inventarla: hay que
  elegirla.
- **US017** deja la tabla `reserva`, la fórmula de disponibilidad en
  `Disponibilidad.ReservadoSql` y el patrón de reservar bloqueando la fila de
  `existencia` con `SELECT ... FOR UPDATE`. Aprobar una orden de producción es
  el mismo problema que aprobar un pedido.
- **D005** ya fija la idempotencia por clave, y `IdempotenciaService` ya la
  implementa. Completar una producción la necesita: la historia lo pide
  explícitamente.
- **D012** ya nombra `ProduccionOperar` y `ProduccionAprobar`, y ya decide que
  ambas resuelven hoy a `ADMINISTRADOR` y `ADMINISTRACION`.

Lo que hoy está mal o falta y esta historia tiene que resolver:

- **La reserva es de un pedido y de nadie más.** `reserva.id_pedido` e
  `id_renglon` son `NOT NULL` con clave foránea. Una orden de producción no
  tiene pedido ni renglón, así que hoy no puede reservar nada.

## Decisiones

- **La reserva de producción es la misma tabla `reserva`.** `id_pedido` e
  `id_renglon` pasan a admitir nulo, se agrega `id_orden_produccion` también
  nulo, y una restricción exige exactamente una de las dos procedencias. La
  alternativa era una tabla `reserva_produccion` aparte, que obligaría a sumar
  desde dos lados en la fórmula de disponibilidad: es exactamente la duplicación
  que US017 evitó al meter la reserva temporal y la definitiva en la misma tabla.
  El beneficio se cobra solo: `Disponibilidad.ReservadoSql` no mira la
  procedencia, así que el egreso, la transferencia y el ajuste de US012 empiezan
  a respetar el insumo reservado **sin que haya que tocarlos**.

- **La versión de receta es inmutable, y por eso la orden la referencia en lugar
  de copiarla.** Activar una versión la congela; modificarla crea otra. Con eso,
  "las órdenes existentes conservan la versión utilizada" se cumple con una clave
  foránea y no con una instantánea. La instantánea sí hace falta para **las
  cantidades escaladas**, que se calculan al crear la orden y no deben
  recalcularse después: si se recalcularan, cambiar la cantidad planificada
  movería en silencio lo que ya se reservó.

- **El escalado redondea por insumo, a la precisión de su unidad base.** El
  factor es `cantidad_planificada / cantidad_salida_de_la_receta`, y cada insumo
  se multiplica y se redondea por separado. La alternativa era repartir el
  redondeo para que el total cuadre, que suena más prolijo y es peor: cada
  insumo se consume por su cuenta contra su propia existencia, y un valor que no
  es una cantidad válida de ese producto no se puede egresar.

- **Los ciclos se comprueban al activar, no al guardar el borrador.** Una receta
  a medio escribir todavía no compromete nada, y rechazarla por un ciclo que
  quizá el siguiente insumo deshace obliga a construirla en un orden que nadie
  eligió. La comprobación es una consulta recursiva sobre las versiones activas,
  y la activación es el momento en que la receta pasa a poder usarse.

- **La cantidad esperada de salida va en la unidad base del producto terminado.**
  Así, "una receta que produce unidades declara su rendimiento en unidades; una
  que produce kilogramos, en masa" no es una validación que haya que escribir:
  es una consecuencia de dónde vive el dato. No se convierte entre unidades y
  peso en ningún punto de esta historia.

- **Completar genera un movimiento por forma física, todos en la misma
  transacción.** `AplicarEnTransaccionAsync` toma un `EfectoComposicion` por
  movimiento, y una salida de dieciocho blísteres y siete unidades sueltas son
  dos formas. Es el mismo patrón con el que la preparación de US017 abre varios
  empaques en cascada dentro de una transacción y los deshace todos si uno falla.

- **La orden no se edita después de completarse.** La historia lo pide y el
  motivo es de inventario: los movimientos ya existen, y corregir una cantidad
  consumida sin generar el movimiento compensatorio dejaría la existencia
  contradiciendo a la orden que la explica.

- **Las diferencias entre plan y realidad se calculan al leer.** No hay columna
  de merma ni de tolerancia. La historia es explícita en que una diferencia no se
  clasifica automáticamente ni bloquea, así que guardarla como dato invitaría a
  interpretarla; guardando plan y realidad, la diferencia es una resta y nadie
  puede confundirla con un juicio.

- **La salida real en cero exige `ProduccionAprobar` y un motivo.** Es el único
  caso del flujo en que la operación no produce nada y consume todo, así que la
  autorización se separa de operar: es una pérdida total, no una producción con
  mal rendimiento.

- **Los materiales de empaque son insumos comunes de la receta.** No hay
  tratamiento especial. **Esto no contradice a D011**, que difirió el consumo de
  empaque al *fraccionar* granel para un pedido: acá el material está declarado
  en la receta, con su cantidad, y consumirlo es leer lo que alguien escribió.

## Modelo de datos

`V024__create_recetas.sql`

- `receta`: `id_receta`, `id_producto` (elaborable), estado, fechas y usuario.
  Una receta por producto; sus variantes en el tiempo son versiones.
- `receta_version`: `id_receta_version`, `id_receta`, `version`, estado
  (`BORRADOR`, `ACTIVA`, `INACTIVA`), `cantidad_salida` en unidad base,
  `cantidad_minima` e `incremento` de fabricación, vigencia desde y hasta.
  - Única parcial por `id_receta` mientras la versión está activa: no hay dos
    versiones activas superpuestas para el mismo producto.
- `receta_insumo`: `id_receta_version`, `id_producto`, `cantidad_base`.
  - Única por `(id_receta_version, id_producto)`: un insumo se declara una vez
    con su cantidad total, no en dos renglones que hay que sumar.
  - Restricción de que el insumo no sea el producto terminado de esa receta. El
    ciclo indirecto no se puede expresar como restricción de tabla y va en la
    activación.

`V025__create_ordenes_produccion.sql`

- `orden_produccion`: `id_orden`, `numero`, `id_receta_version`, `id_sucursal`,
  `id_deposito`, `cantidad_planificada`, `cantidad_producida` nula, estado
  (`BORRADOR`, `APROBADA`, `COMPLETADA`, `CANCELADA`), motivo, y las fechas y
  usuarios de cada transición, con las mismas restricciones de auditoría que
  `pedido` en V021.
- `orden_produccion_insumo`: lo planificado y lo realmente consumido, lado a
  lado. La cantidad planificada se congela al crear la orden.
- `orden_produccion_salida`: cada forma física producida -- presentación y
  cantidad, o contenido inicial si es contenedor de granel --, más el
  identificador del movimiento que la generó.

`V026__extend_reservas_produccion.sql`

- `id_pedido` e `id_renglon` admiten nulo; se agrega `id_orden_produccion`.
- Restricción de procedencia: exactamente una de las dos, nunca ninguna ni las
  dos.
- La única parcial de reservas activas de V020 se parte en dos: una por renglón
  y depósito, otra por orden, producto y depósito.

## Etapas

1. **Recetas**: modelo, versionado, vigencia, insumos y detección de ciclos.
2. **Escalado**: factor, redondeo por insumo, mínimo e incremento de
   fabricación, y la simulación de requerimientos con disponibilidad por insumo.
3. **Órdenes**: creación en borrador, aprobación con reserva atómica e
   idempotente, y cancelación con liberación.
4. **Confirmación**: consumos, ingreso del producto terminado, liberación de
   reservas y composición física de salida, todo en una transacción.
5. **Web Core**: administración de recetas, simulación y registro de producción.
6. **Trazabilidad**: detalle de la orden con plan contra realidad y navegación a
   los movimientos generados.

## Secuencia

Primera entrega -- que exista la receta:

1. `V024`, recetas versionadas con insumos.
2. Activación con vigencia y detección de ciclos.
3. Escalado con mínimo, incremento y precisión.
4. Pruebas de versionado, ciclos, escalado y salida por unidad y por masa.

Segunda entrega -- que la orden reserve:

5. `V026` y la ampliación de la reserva, con la disponibilidad respetada por
   US012 sin tocar su código.
6. `V025` y la orden en borrador, con simulación de disponibilidad por insumo.
7. Aprobación con reserva atómica, bloqueo de `existencia` e idempotencia.
8. Cancelación con liberación.
9. Pruebas de reserva, concurrencia sobre el último insumo y transiciones.

Tercera entrega -- que produzca:

10. Confirmación con consumos, ingreso y liberación en una transacción.
11. Composición física de salida, con empaques y contenedores de reposición.
12. Pruebas de atomicidad, idempotencia y conciliación de la salida.

Cuarta entrega -- las pantallas:

13. Web Core de recetas y versiones.
14. Web Core de producción, simulación y rendimiento.
15. Pruebas de autorización de las rutas nuevas.

## Validación

- Receta con salida en unidades y receta con salida en masa.
- Escalado con decimales que no cierran redondo, y cantidad fuera del mínimo o
  del incremento rechazada.
- Versión nueva sobre receta activa: la anterior queda inactiva y ninguna orden
  existente cambia de versión.
- Ciclo directo e indirecto entre recetas: rechazado al activar.
- Aprobación con un insumo faltante: ninguna reserva, y los faltantes informados.
- Dos producciones que compiten por el último insumo: una reserva y la otra
  recibe conflicto.
- Aprobación repetida con la misma clave: un solo juego de reservas.
- Egreso y transferencia de US012 contra un insumo reservado por producción:
  solo alcanzan lo disponible.
- Confirmación atómica: si un consumo falla, no hay ingreso ni consumos
  parciales.
- Confirmación repetida con la misma clave: los movimientos no se duplican.
- Salida empaquetada combinando empaques cerrados y sueltos: la suma concilia
  con la cantidad base.
- Granel que produce contenedores de reposición: cada uno con su contenido
  inicial.
- Salida real cero: exige motivo y la política de aprobación.
- Cancelación de una orden aprobada: libera reservas y no mueve existencia.

## Riesgos

- **Ampliar `reserva` toca la tabla más nueva del sistema.** US017 acaba de
  cerrarse sobre ella y su fórmula de disponibilidad es lo que impide sobrevender.
  A favor: el cambio es aditivo -- aflojar dos columnas y agregar una tercera --
  y las pruebas de US017 son la red que avisa si la disponibilidad se rompe.
- **La composición física de salida es la parte más grande y menos acotada**, la
  misma que en US017 resultó ser la que bloqueaba. Va última por eso, pero el
  antecedente dice que "si hay que recortar se recorta ahí" fue falso una vez:
  una producción que no puede registrar cómo salió la mercadería no sirve para un
  producto empaquetado.
- **La detección de ciclos es recursiva sobre datos que cambian.** Se comprueba
  al activar, así que dos activaciones simultáneas podrían cerrar un ciclo entre
  las dos. Se serializa igual que la reserva: bloqueando las filas involucradas.

## Condiciones de parada

- Si una receta necesita convertir entre unidades y peso, parar y preguntar: la
  historia lo prohíbe sin una equivalencia explícita por producto, y esa
  equivalencia no existe en el modelo.
- Si el redondeo por insumo produce diferencias que el negocio considere
  inaceptables, parar y decidir antes de inventar una política de reparto.
- Si aparece un coproducto o subproducto, parar: está fuera de alcance y
  representarlo como cantidad negativa sería inventar un modelo.

## Resultado esperado

Un producto elaborable tiene una receta versionada con sus insumos, su mínimo y
su incremento. Una orden escala esa receta a la cantidad pedida, muestra qué hay
disponible, y al aprobarse reserva los insumos sin moverlos. Al completarse
consume lo realmente usado, ingresa lo realmente producido con su composición
física, y libera lo que sobró de la reserva. El plan y la realidad quedan lado a
lado, y su diferencia se lee sin que nadie la haya interpretado.

## Estado de implementación

Primera entrega:

- [x] `V024`, recetas versionadas con insumos.
- [x] Activación con vigencia y detección de ciclos.
- [x] Escalado con mínimo, incremento y precisión, más la simulación sin stock.
- [x] Pruebas: 11 casos del escalado sin base y 16 de integración contra
      PostgreSQL, entre ellos el ciclo indirecto entre dos recetas.

Segunda entrega:

- [x] `V025` y la orden en borrador con disponibilidad por insumo.
- [x] `V026` y la ampliación de la reserva. El egreso de US012 respeta el insumo
      reservado por producción **sin que se haya tocado su código**.
- [x] Aprobación con reserva atómica y cancelación con liberación.
- [x] Pruebas: 12 casos contra PostgreSQL, entre ellos dos órdenes simultáneas
      sobre el último insumo y el egreso que rebota contra lo reservado.
- [ ] Idempotencia de la aprobación por clave (D005). Va con la confirmación de
      la tercera entrega, que es donde la historia la exige.

Tercera entrega:

- [ ] Confirmación con consumos, ingreso y liberación en una transacción.
- [ ] Composición física de salida.

Cuarta entrega:

- [ ] Web Core de recetas y de producción.

## Ajustes al plan durante la ejecución

- **La receta no lleva estado propio.** El plan le daba uno además del de la
  versión, y son el mismo dato dicho dos veces: "la receta está activa" es "tiene
  una versión activa". Dos estados obligan a mantenerlos de acuerdo, y el día que
  no lo estén no hay forma de saber cuál manda. La receta quedó como la identidad
  -- un producto elaborable y su historial de versiones -- y el estado vive solo
  en la versión.
- **La simulación de requerimientos se partió en dos.** El plan la ponía junto al
  escalado, pero la disponibilidad depende del depósito y el depósito llega con la
  orden. Lo que entró en la primera entrega es el escalado sin stock, que es lo
  que se puede probar sin inventario; la disponibilidad por insumo se suma en la
  segunda, sobre el mismo cálculo.
- **Deshacer una transacción con el lector abierto rompe la operación
  siguiente.** La activación leía la receta a bloquear y hacía `ROLLBACK` desde
  adentro del bloque del lector cuando la versión no estaba en borrador. La
  conexión quedaba con un comando en curso, y el siguiente intento fallaba con
  `A command is already in progress` en lugar del rechazo con motivo que
  correspondía. Se lee, se cierra el lector y recién entonces se decide. Lo
  encontró la prueba de activar dos veces la misma versión.
- **Decisiones funcionales que la historia no fijaba.** Se consultaron antes de
  escribir la segunda entrega:
  - **El consumo real no puede superar lo reservado.** Es lo que la orden apartó,
    y el excedente no está prometido a ella: podría estárselo llevando otra.
    `orden_produccion_insumo` lo impone con una restricción. La contrapartida
    asumida: si el obrador realmente usó más, el sistema no lo deja registrarlo y
    la existencia queda más alta que la realidad hasta que alguien haga un ajuste
    de US012.
  - **Un solo depósito para toda la orden**: de ahí salen los insumos y ahí entra
    lo producido. Mover mercadería entre depósitos es una transferencia de US012,
    con su propio registro.
  - **Una salida real en cero consume los insumos igual.** Se perdieron en el
    proceso y ya no están en el depósito; la orden queda completada con su motivo.
- **`FaltanteStock` se mudó de logística a inventario.** Lo usaban la aprobación
  de un pedido y ahora también la de una orden de producción. Dejarlo donde estaba
  obligaba a que producción dependiera de logística por un solo tipo de datos, y
  duplicarlo era peor. El faltante es un hecho del depósito, así que vive donde
  vive la existencia.
- **Los scripts SQL no estaban registrados en la solución desde `V019`.** El
  validador `validate-database-scripts.ps1` los exige y venía fallando por seis
  archivos, cinco de ellos de historias anteriores. Se registraron los seis: sin
  eso, la validación del repositorio no puede pasar y deja de avisar de lo que sí
  importa.

## Punto de retomada

**Dos entregas terminadas: la receta existe y la orden reserva.** `V024`, `V025`
y `V026` aplicadas. Un producto elaborable tiene receta versionada con insumos,
mínimo e incremento; una orden la escala, muestra qué hay disponible, y al
aprobarse reserva los insumos sin moverlos. Cancelar libera.

587 pruebas en verde contra PostgreSQL, 39 de ellas de esta historia: 11 del
escalado sin base, 16 de recetas y 12 de órdenes.

**La decisión de meter la reserva de producción en la tabla de US017 se pagó
sola.** Hay una prueba que aprueba una orden y después intenta un egreso de
US012 sobre el insumo comprometido: rebota con `stock_reservado`, y no se tocó
una línea de inventario. `Disponibilidad.ReservadoSql` no mira la procedencia,
así que el egreso, la transferencia y el ajuste respetan el insumo de producción
sin que nadie los haya programado para eso.

**Nada de esto está commiteado todavía.** El trabajo de US018 vive en el árbol de
trabajo junto con el commit de US017 (`4263cf8`, rama
`feature/US017-trabajos-y-bandejas`).

Lo que sigue, en orden:

1. **La confirmación de producción**, que es el corazón que falta: consumir los
   insumos realmente usados, ingresar el producto terminado y liberar el
   remanente de las reservas, todo en una transacción, con
   `IAplicadorMovimientos.AplicarEnTransaccionAsync` una vez por movimiento. Acá
   entra la idempotencia por clave de D005: un reintento no puede duplicar
   movimientos de inventario.
2. **La composición física de salida.** Es la parte menos acotada y la que en
   US017 desmintió el "si hay que recortar, se recorta ahí": un producto
   empaquetado que no puede registrar cómo salió la mercadería no sirve. Un
   movimiento de ingreso por forma física, todos en la misma transacción.
3. **Web Core**: recetas, simulación y registro de producción.

Todavía no existe ningún controlador de producción. El módulo se opera solo desde
los servicios, así que las políticas `ProduccionOperar` y `ProduccionAprobar` de
D012 están decididas pero no declaradas en ninguna ruta.

## Observación previa al plan

D012 nombra `PedidosPreparar` y `PedidosDespachar` como políticas de US017, pero
el ciclo logístico quedó entero bajo `PedidosAprobar`: el controlador declara esa
política a nivel de clase. No es un defecto de esta historia ni la bloquea --
todas resuelven hoy a los mismos dos roles --, pero la matriz y el código no
dicen lo mismo, y conviene decidir cuál de los dos se corrige antes de que un rol
de depósito exista y la diferencia importe.
