# Plan de implementación US017

Historia: `../user-stories/US017.md`
Decisiones transversales: `../architecture/decisiones-transversales.md`

## Objetivo

Convertir un pedido `INGRESADO` en trabajo logístico: aprobarlo reservando
stock, negociar una propuesta reducida cuando falta mercadería, prepararlo
físicamente y despacharlo generando los egresos.

Es la mitad que falta del ciclo de venta. Hoy confirmar un pedido no toca el
inventario: US016 lo dejó explícito y lo difirió acá.

## Estado de partida

Lo que ya existe y esta historia usa sin construirlo:

- **US012** deja `existencia` por producto y depósito, el registro de movimientos
  y `IAplicadorMovimientos.AplicarEnTransaccionAsync`, que aplica un movimiento
  dentro de una transacción ajena. El despacho es exactamente ese caso.
- **US012** deja además `ComposicionFisica` con empaques `CERRADO`, `ABIERTO` y
  `SUELTO` y los contenedores de granel, más `AbrirEmpaqueAsync` y
  `AbrirContenedorAsync`. El orden de prioridad que pide la preparación física
  está expresado en ese modelo y no hay que inventarlo.
- **US016** deja el pedido confirmado con su instantánea comercial congelada,
  sus renglones por modalidad y los estados `BORRADOR`, `INGRESADO` y
  `CANCELADO`.
- **D010** ya decide Hangfire con almacenamiento PostgreSQL y job horario para el
  vencimiento de propuestas. Esta historia es su primer uso: falta instalarlo.
- **D011** ya difiere el consumo de material de empaque al fraccionar granel.
- **D012** ya define la matriz de políticas de autorización.

Lo que hoy está mal y esta historia tiene que corregir:

- **La disponibilidad no existe.** `existencia.cantidad` es la única medida, y el
  egreso, la transferencia y el ajuste de US012 solo comprueban que el saldo no
  quede negativo. Sin cambiar eso, una transferencia se lleva mercadería ya
  prometida a un pedido, que es justamente lo que el caso borde de la historia
  prohíbe.

## Decisiones

- **La disponibilidad se calcula, no se guarda.** `disponible = existencia -
  reservas activas`. La alternativa era una columna `cantidad_reservada`
  mantenida por la aplicación, que es más rápida de leer y puede desincronizarse
  en silencio; una existencia y una reserva que no coinciden es una sobreventa
  que nadie ve hasta que falta mercadería en el depósito. El cálculo vive en
  **un solo fragmento SQL compartido** por la aprobación, el egreso, la
  transferencia y el ajuste: si hubiera dos, el día que cambie la fórmula una de
  las dos queda vieja.

- **La reserva se serializa bloqueando la fila de `existencia`.** Aprobar hace
  `SELECT ... FOR UPDATE` sobre `existencia` del producto y depósito, calcula la
  disponibilidad y recién entonces inserta. Poner la condición dentro del
  `INSERT` no alcanza: en READ COMMITTED PostgreSQL reevalúa la fila que la
  sentencia modifica pero no las filas ajenas que mira una subconsulta, así que
  dos aprobaciones simultáneas se verían cada una la disponibilidad anterior a la
  otra y las dos pasarían. Es el mismo defecto que apareció en la protección del
  último administrador de US020, y se corrige de la misma forma.

- **La reserva es una fila por renglón y depósito, y los lotes llegan como tabla
  hija.** US019 exige que cada reserva identifique las cantidades afectadas por
  lote. Con un `id_lote` nulo en `reserva`, un renglón servido desde dos lotes
  necesitaría dos filas y habría que cambiar su clave: eso es reestructurar. Con
  una `reserva_lote` hija, `reserva` queda como está y US019 solo agrega el
  detalle y los términos de lote al fragmento de disponibilidad. Se elige la
  segunda: **la forma que no obliga a US019 a tocar lo que esta historia
  escriba.**

- **`stock bloqueado` y `stock vencido` quedan en cero.** La regla de negocio los
  nombra en la fórmula de disponibilidad, pero ningún criterio de aceptación,
  caso borde ni punto del DoD los define. Vencido es US019. Bloqueado no está
  definido en ninguna historia. La fórmula se escribe de manera que sumarlos sea
  agregar un término, no rehacerla.

- **La propuesta es una versión del pedido, no una edición del pedido.**
  `propuesta` y `propuesta_renglon` guardan la solicitud original y la cantidad
  propuesta lado a lado, con los precios unitarios congelados de US016. El pedido
  no se modifica hasta que el creador acepta. Editar el pedido directamente
  perdería qué se pidió, que es lo que la historia manda conservar y lo que el
  futuro comprobante necesita para explicar la diferencia.

- **Los precios no se recalculan nunca en esta historia.** La aceptación
  recalcula el total multiplicando cantidades nuevas por precios viejos. Volver a
  cotizar convertiría una reducción por falta de stock en un cambio de precio que
  el cliente no aceptó.

- **La reserva temporal y la definitiva son la misma tabla con distinto
  vencimiento.** `vence_en` nulo es definitiva. Dos tablas obligarían a duplicar
  la fórmula de disponibilidad, que es justamente lo que la primera decisión
  evita.

- **El vencimiento se comprueba al aceptar, además del job.** Lo pide D010 en
  forma explícita: el job horario es el barrido, no la única defensa. Una
  propuesta vencida no se acepta aunque el job todavía no haya pasado.

- **La aceptación y el rechazo de la propuesta también viven en Web B2B.** El
  criterio dice que la propuesta aparece en la bandeja de su creador, y el
  creador de un pedido tomado desde el portal es la cuenta del comercio. Sin esa
  pantalla, una propuesta sobre un pedido B2B no se podría aceptar nunca.

- **La transición viaja dentro de la sentencia**, como en la confirmación de
  US016: el estado de origen es condición del `UPDATE`, así que dos operaciones
  simultáneas no aplican las dos.

- **El despacho reusa `IAplicadorMovimientos` en su propia transacción.** Egresar,
  liberar la reserva y cambiar el estado son una sola unidad: si el egreso de un
  renglón falla, no se despacha ninguno ni se libera nada.

## Modelo de datos

`V020__create_reservas.sql`

- `reserva`: `id_reserva`, `id_pedido`, `id_renglon`, `id_producto`,
  `id_deposito`, `cantidad_base`, `estado` (`ACTIVA`, `LIBERADA`, `CONSUMIDA`),
  `vence_en` nulo, `id_usuario`, fechas.
  - Única parcial por `(id_renglon, id_deposito)` mientras la reserva está
    activa: un renglón no se reserva dos veces en el mismo depósito.
  - Índice por `(id_producto, id_deposito)` donde la reserva está activa: es el
    acceso de la fórmula de disponibilidad.
  - Índice por `vence_en` donde está activa y vence: es el acceso del job.

`V021__extend_estados_pedido.sql`

- Amplía la restricción de estados de `pedido` con `APROBADO`,
  `AJUSTE_PENDIENTE`, `EN_PREPARACION`, `PREPARADO`, `DESPACHADO`,
  `CANCELADO_POR_AJUSTE`, `PROPUESTA_VENCIDA` y `CANCELADO_SIN_STOCK`, y ensancha
  la columna, que era `VARCHAR(15)` y no admitía los nombres nuevos.
- Amplía la restricción de cancelación a los tres finales de cancelación: la de
  V018 nombraba solo a `CANCELADO`.
- Agrega `id_deposito_preparacion` y las fechas y usuarios de cada transición.

`V022__create_preparacion.sql`

- `preparacion_renglon`: qué se separó realmente. Presentación pedida y
  composición entregada lado a lado, para que el futuro comprobante pueda
  explicar que un pack se cumplió con unidades sueltas.
- Sin única por renglón: servir un renglón desde dos formas físicas distintas es
  una extensión natural que no debería exigir migrar la tabla.

`V023__create_propuestas.sql`

- `propuesta`: `id_propuesta`, `id_pedido`, `version`, `estado` (`VIGENTE`,
  `ACEPTADA`, `RECHAZADA`, `VENCIDA`), `vence_en`, motivo, usuario y fechas.
  Única parcial de una sola propuesta vigente por pedido.
- `propuesta_renglon`: cantidad solicitada original, cantidad propuesta, precio
  unitario congelado y motivo de la reducción.

Hangfire administra su propio esquema y queda fuera del migrador, según D010.

## Etapas

1. **Disponibilidad.** La fórmula, su uso en US012 y la consulta operativa que
   distingue física, reservada y disponible. Sin esto lo demás no se puede
   probar.
2. **Aprobación y reserva** con bloqueo, atomicidad e idempotencia.
3. **Propuesta**: generación, aceptación, rechazo, nueva versión y vencimiento
   comprobado en la aceptación.
4. **Hangfire y el job horario** de barrido.
5. **Preparación**: orden de prioridad, apertura mínima, sustitución por
   equivalencia y confirmación.
6. **Despacho y cancelación** con liberación de reservas.
7. **Web Core**: bandejas de aprobación, preparación y despacho.
8. **Web B2B**: avance del pedido y respuesta a la propuesta.

## Secuencia

Primera entrega -- que el stock no se prometa dos veces:

1. `V020` y la fórmula de disponibilidad en un fragmento compartido.
2. Hacer que el egreso, la transferencia y el ajuste de US012 la respeten.
3. Aprobación con reserva, bloqueo de `existencia` e idempotencia de D005.
4. Cancelación con liberación.
5. Despacho con egresos atómicos.
6. Pruebas de disponibilidad, concurrencia, atomicidad y transiciones.

Segunda entrega -- la negociación:

7. `V023`, propuesta versionada con reservas temporales.
8. Aceptación, rechazo, nueva versión y comprobación de vencimiento.
9. Hangfire y el job horario de D010.
10. Pruebas de propuesta, vencimiento y versiones.

Tercera entrega -- el trabajo físico y las pantallas:

11. `V022` y la preparación con su orden de prioridad y apertura mínima.
12. Bandejas de Web Core.
13. Avance y respuesta a la propuesta en Web B2B.
14. Pruebas de preparación y de autorización de punta a punta.

## Validación

- Existencia física, reservada y disponible conciliadas.
- Dos aprobaciones simultáneas sobre el último stock: una reserva, la otra recibe
  conflicto, y las reservas nunca superan la existencia.
- Aprobación repetida con la misma clave de idempotencia: un solo juego de
  reservas.
- Transferencia y ajuste contra stock reservado: solo alcanzan lo disponible.
- Propuesta reducida, aceptación, rechazo, vencimiento y nueva versión.
- Propuesta vencida que el job todavía no procesó: no se acepta.
- Empaque exacto, unidades equivalentes y apertura mínima.
- Despacho atómico: falla de un renglón no despacha ninguno.
- Cancelación que libera reservas sin mover existencia.
- Cada transición inválida rechazada.

## Riesgos

- **La preparación física es la parte más grande y menos acotada.** Toca
  empaques, contenedores, aperturas automáticas y sustitución por equivalencia.
  Va última a propósito: si hay que recortar, se recorta ahí y el ciclo de venta
  igual queda cerrado.
- **Cambiar la validación de stock de US012 toca código en producción.** Es
  necesario -- sin eso la reserva no protege nada -- pero sus pruebas existentes
  son la red.
- **Hangfire es una dependencia nueva** con su propio esquema y permisos. D010 ya
  fijó las reglas; el riesgo es de despliegue, no de diseño.

## Condiciones de parada

- Si la disponibilidad no puede calcularse sin degradar el egreso de US012, parar
  y medir antes de seguir.
- Si la preparación física exige decisiones de embalaje que D011 difirió, parar y
  preguntar en lugar de inventarlas.

## Resultado esperado

Un pedido confirmado se aprueba reservando stock, o negocia una propuesta que su
creador acepta o rechaza, se prepara separando mercadería real y se despacha
generando los egresos. El stock disponible refleja lo prometido sin alterar la
existencia física, y dos operaciones que compiten por la misma mercadería nunca
sobrevenden.

## Estado de implementación

Primera entrega:

- [x] `V020` y la fórmula de disponibilidad compartida.
- [x] Egreso, transferencia y ajuste de US012 respetando la disponibilidad.
      9 casos contra PostgreSQL.
- [x] Aprobación con reserva, bloqueo, atomicidad e idempotencia. `V021` abre el
      ciclo logístico del pedido. 12 casos contra PostgreSQL, entre ellos dos
      aprobaciones simultáneas sobre el último stock.
- [x] Cancelación con liberación.
- [x] Despacho con egresos atómicos.
- [x] Pruebas de disponibilidad, concurrencia y transiciones: 21 casos de ciclo
      logístico más 9 de disponibilidad.

Segunda entrega:

- [x] `V023`, propuesta versionada con reservas temporales de 24 horas.
- [x] Aceptación, rechazo, nueva versión y vencimiento comprobado al aceptar.
- [x] Pruebas de propuesta y vencimiento: 10 casos contra PostgreSQL.
- [ ] Hangfire y el job horario. El barrido está escrito y probado
      (`IPropuestaRepository.VencerAsync`, idempotente); falta programarlo.

Tercera entrega:

- [x] Separación física con apertura mínima en cascada para empaques y para
      contenedores de granel. 12 casos del resolutor sin base y 6 de integración.
- [x] `V022` con `preparacion_renglon`: qué se pidió y qué se entregó, lado a
      lado. El despacho egresa contra lo separado y no contra lo pedido.
- [x] Sustitución por equivalencia, gobernada por `presentacion.controla_cerrada`.
      6 casos del resolutor y 2 de integración.
- [ ] Bandejas de Web Core.
- [ ] Avance y respuesta a la propuesta en Web B2B.
- [ ] Pruebas de preparación y autorización.

## Ajustes al plan durante la ejecución

- **`AjustarAsync` no usaba la traducción común de resultados sino la suya**, que
  convertía cualquier resultado no confirmado en "el ajuste dejaría la existencia
  en negativo". Con el código nuevo de stock reservado, un ajuste frenado por
  mercadería comprometida mentía sobre el motivo y mandaba al operador a reponer
  stock que ya estaba en el depósito. Es un defecto anterior a esta historia que
  el código nuevo dejó a la vista. Lo encontró la prueba del ajuste.
- **El ajuste declara la cantidad contada y no una diferencia.** No cambia el
  código, pero costó una prueba mal escrita: el servicio calcula el delta contra
  el saldo teórico, así que pasarle un número negativo significa "conté menos que
  cero" y da existencia negativa, no una baja.
- **La ampliación de estados se adelantó a la primera entrega.** El plan la había
  puesto con la propuesta, pero la aprobación necesita `APROBADO`: la numeración
  quedó `V021` para los estados y la propuesta pasa a `V022`. Los estados de la
  propuesta se agregan igual desde ahora porque la restricción es una sola
  sentencia que enumera valores, y partirla obligaría a reescribirla dos veces.
- **`estado` era `VARCHAR(15)` y no entraban los nombres nuevos.** Truncarlos
  habría sido elegir la abreviatura por el tipo de dato en lugar de por lo que el
  estado significa; se ensanchó la columna.
- **La restricción de cancelación de V018 nombraba solo a `CANCELADO`.** Con los
  dos finales nuevos, un pedido cancelado por ajuste o por falta de stock podía
  quedar sin decir quién ni cuándo. Se amplió.
- **La transición de estado tiene que ir antes de insertar las reservas.**
  Insertando primero, la segunda de dos aprobaciones simultáneas del mismo pedido
  chocaba contra el índice único de reservas activas y moría con una violación de
  clave en lugar de un rechazo con motivo. Lo encontró la prueba.

## Punto de retomada

**Primera entrega terminada y separación física resuelta.** `V020` y `V021`
aplicadas; la disponibilidad la respetan el egreso, la transferencia y el ajuste
de US012; y el ciclo va de aprobar a despachar, con cancelación que libera.
494 pruebas en verde contra
PostgreSQL, estables sobre tres corridas.

Recorrido contra la aplicación con la base de demostración: aprobar reserva sin
mover existencia, un egreso rebota con `stock_reservado` mientras la reserva
vive, y la cancelación libera y devuelve el stock a lo disponible.

**El orden de las entregas se invirtió.** La preparación física pasó adelante de
la propuesta porque el límite de arriba resultó bloqueante: la propuesta cubre un
flujo secundario -- negociar cuando falta stock -- mientras el principal,
despachar lo que se vende, no funcionaba. El razonamiento original del plan
-- "si hay que recortar se recorta ahí y el ciclo igual queda cerrado" -- era
falso, y lo desmintió el recorrido contra la aplicación.

La separación física ya está, y los tres productos de demostración recorren el
ciclo entero: el simple sin desglose, el empaquetado abriendo en cascada
-- caja, blíster, unidad -- y el granel abriendo los contenedores mínimos y
conservando el remanente de cada uno.

**La preparación está terminada.** `V022` registra qué se pidió y qué se entregó,
la sustitución por equivalencia cumple un pack con unidades sueltas cuando la
modalidad no se vende cerrada, y el despacho egresa contra lo separado.

La señal que gobierna la sustitución ya estaba en el catálogo:
`presentacion.controla_cerrada`. US011 explica por qué alcanza — entregar la
presentación cerrada no equivale a fraccionar su contenido, porque es una
modalidad comercial con precio propio.

**La propuesta también está terminada del lado del servidor.** `V023` la guarda
versionada, ofrece la cantidad más grande que siga siendo vendible, reserva lo
ofrecido de forma temporal, y aceptar convierte esas reservas en definitivas
llevando los renglones a la cantidad propuesta sin tocar los precios.

Recorrido contra la aplicación: un pedido de cincuenta kilos con treinta y cinco
disponibles rebota al aprobar con el detalle del faltante, la propuesta ofrece
treinta y cinco, y al aceptarla el pedido queda aprobado en 420.000 con la
reserva ya definitiva.

Queda de US017:

- **Hangfire y el job horario** de D010. El barrido está escrito y probado
  -- `VencerAsync` es idempotente y cierra propuestas y reservas en una
  transacción --, pero hoy hay que invocarlo a mano: falta la dependencia y el
  `RecurringJob`.
- **La pantalla de respuesta en Web B2B.** El creador de un pedido del portal es
  la cuenta del comercio, y sin esa pantalla su propuesta solo se puede responder
  desde administración.
- **Las bandejas operativas de Web Core**: hoy el ciclo entero solo se opera por
  API.
