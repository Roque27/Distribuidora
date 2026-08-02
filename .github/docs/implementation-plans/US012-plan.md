# Plan de implementación US012

Historia: `../user-stories/US012.md`
Decisiones transversales: `../architecture/decisiones-transversales.md`

## Objetivo

Incorporar empresa, sucursales, alcance de usuario, depósitos, existencias y
movimientos inmutables de inventario, con la composición física del stock y sin
permitir saldos negativos ni doble consumo concurrente.

## Estado de partida

- US011 dejó el catálogo con unidad base, presentaciones y factores.
- La cadena versionada llega a V009 y no modela nada de operación.
- No existe todavía ninguna infraestructura de idempotencia, aunque cuatro
  historias la exigen. Esta es la primera que la necesita.
- `Cantidades` centraliza conversión y precisión; este módulo la reutiliza sin
  reimplementarla.

## Precondiciones

- PostgreSQL 17 accesible. Las reglas centrales de esta historia son de
  concurrencia y atomicidad: no pueden darse por buenas sin ejecutarlas.

## Decisiones

- Una sola empresa por instalación, garantizada por `CHECK (id_empresa = 1)`.
  Es más simple que un trigger y no admite una segunda fila por accidente.
- `usuario_sucursal` se crea aquí, según la decisión D002, con una sucursal
  predeterminada por usuario.
- La existencia es un saldo por producto y depósito, único por esa pareja. No
  es editable: solo cambia como consecuencia de un movimiento.
- Cada movimiento registra el saldo resultante. El saldo se calcula en el
  servidor dentro de la transacción, nunca a partir de un valor leído por el
  cliente.
- El control de concurrencia es `SELECT ... FOR UPDATE` sobre la fila de
  existencia, el mismo patrón ya probado en las sesiones de US010. La fila se
  crea con `INSERT ... ON CONFLICT DO NOTHING` antes de bloquearla, para que dos
  primeros movimientos simultáneos del mismo producto no compitan por crearla.
- La composición física se modela en dos tablas según el tipo físico del
  producto: agrupaciones homogéneas para `UNITARIO_EMPAQUETADO` y contenedores
  individuales para `GRANEL`. Un producto `SIMPLE` no necesita ninguna.
- Las columnas de lote no se agregan todavía: llegan con US019.
- La idempotencia se implementa como un servicio explícito que el controlador
  invoca, no como filtro implícito. Un filtro que captura respuestas es más
  difícil de razonar y de probar, y aquí la clave es que el comportamiento sea
  evidente al leer la operación.
- Las transferencias entre sucursales se rechazan, según el alcance del MVP.

## Modelo de datos

```text
empresa(id_empresa CHECK = 1, razon_social, identificacion_fiscal, domicilio,
        moneda, zona_horaria)
sucursal(id_sucursal, codigo, nombre, activo)
usuario_sucursal(id_usuario, id_sucursal, es_predeterminada)
deposito(id_deposito, id_sucursal, codigo, nombre, es_predeterminado, activo)

existencia(id_producto, id_deposito, cantidad NUMERIC(18,3))
motivo_ajuste(id_motivo, codigo, nombre, activo)

movimiento_inventario(
    id_movimiento, id_producto, id_deposito, id_sucursal, tipo,
    cantidad_base NUMERIC(18,3), saldo_resultante NUMERIC(18,3),
    id_presentacion, cantidad_original NUMERIC(18,6),
    factor_aplicado NUMERIC(18,6),
    id_motivo_ajuste, observacion, id_referencia, tipo_referencia,
    fecha_documento, fecha_confirmacion, id_usuario)

existencia_empaque(id_producto, id_deposito, id_presentacion, estado,
                   cantidad)          -- UNITARIO_EMPAQUETADO
contenedor_granel(id_contenedor, id_producto, id_deposito, id_presentacion,
                  contenido_inicial, remanente, estado)   -- GRANEL

idempotencia(clave, id_usuario, operacion, hash_cuerpo, respuesta, estado,
             fecha_creacion)
```

Restricciones locales como `CHECK`: cantidades positivas donde corresponde,
saldo resultante no negativo, dominio cerrado de `tipo` y `estado`, remanente
entre cero y el contenido inicial, y una sola sucursal predeterminada por
usuario mediante índice único parcial.

## Etapas

La historia es grande y se implementa en tres tramos verificables. Ninguno se
da por terminado sin sus pruebas contra PostgreSQL.

1. **Estructura y alcance.** Empresa, sucursales, `usuario_sucursal`,
   depósitos, y la validación de que un usuario no opera fuera de su alcance.
2. **Existencias y movimientos.** Ingreso, egreso, ajuste y transferencia, con
   saldo calculado en servidor, prohibición de saldo negativo, atomicidad,
   concurrencia e idempotencia.
3. **Composición física.** Empaques cerrados y abiertos, contenedores de granel
   con remanente individual, apertura de empaques y conciliación contra la
   cantidad base.

## Secuencia

1. Escribir `V010` con la estructura y `V011` con el seed de motivos de ajuste.
2. Registrar ambos como Solution Items y validar el inventario.
3. Aplicar contra PostgreSQL y verificar por catálogos del motor.
4. Implementar el servicio de idempotencia y sus pruebas antes de usarlo.
5. Implementar el módulo `Inventario`: repositorios, reglas y servicios.
6. Registrar las políticas `InventarioConsultar`, `InventarioOperar` e
   `InventarioAjustar` de la decisión D012 y ampliar la matriz de autorización.
7. Exponer los endpoints de administración y consulta.
8. Construir las pantallas de Web Core sobre la base que dejó US011.

## Validación

```powershell
dotnet build .\DistribuidoraMayorista.sln
dotnet test .\DistribuidoraMayorista.sln
.\scripts\validate-database-scripts.ps1
dotnet run --project .\src\Distribuidora.DatabaseMigrator -- run
npm run lint --prefix .\src\Distribuidora.Web.Core
npm run build --prefix .\src\Distribuidora.Web.Core
```

Casos obligatorios:

- Conversión desde unidad, pack, blíster y presentación de peso hacia la unidad
  base, conservando cantidad, presentación y factor aplicados.
- Cantidad entera obligatoria para productos de dimensión cantidad y hasta tres
  decimales para masa y volumen.
- Ingreso, egreso, ajuste y transferencia atómica.
- Egreso mayor que la existencia: rechazado, sin movimientos parciales.
- Transferencia hacia el mismo depósito y entre sucursales distintas:
  rechazadas.
- Fallo durante una transferencia: ninguno de los dos movimientos queda.
- **Dos egresos concurrentes sobre la última existencia: solo uno se confirma.**
  Esta prueba debe verificarse quitando el bloqueo y comprobando que falla; una
  prueba de concurrencia que pasa con y sin el mecanismo no prueba nada.
- Misma clave de idempotencia repetida: devuelve la respuesta original sin
  duplicar el movimiento. Misma clave con cuerpo distinto: conflicto.
- Reconstruir el saldo sumando los movimientos y compararlo con la existencia.
- Apertura de un empaque: la cantidad base no cambia y la composición concilia.
- Un usuario fuera de su alcance de sucursal recibe 403.
- Cada combinación de rol y política nueva.

## Condiciones de parada

- Aparece la necesidad de transferir entre sucursales: está fuera del MVP y
  requiere decisión de producto.
- Se pide permitir stock negativo: contradice la regla de la historia.
- La composición física resulta más costosa que los dos primeros tramos: en ese
  caso conviene cerrar la historia con estructura y movimientos, y llevar la
  composición a una historia propia con acuerdo explícito.

## Resultado esperado

El inventario refleja existencias por producto y depósito en unidad base, toda
variación queda registrada en un movimiento inmutable y auditable, y ninguna
operación concurrente ni repetida corrompe el saldo.

## Estado de implementación

- [x] `V010` y `V011` escritos, registrados y aplicados contra PostgreSQL 17.10.
  Diez tablas creadas, seis motivos sembrados y dieciséis reglas de rechazo
  comprobadas contra el motor: segunda empresa, código de sucursal duplicado por
  formato, segundo depósito predeterminado, segunda sucursal predeterminada por
  usuario, existencia negativa, tipo de movimiento fuera de dominio, saldo
  resultante negativo, ingreso de cantidad cero, ajuste sin motivo, presentación
  sin factor aplicado, estado de empaque inválido, contenedor cerrado con
  remanente distinto, remanente mayor que el contenido, existencia sobre un
  depósito inexistente, borrado de un depósito con existencias, y clave de
  idempotencia repetida para el mismo usuario. La misma clave para otro usuario
  sí se admite, que es lo esperado.
- [x] Servicio de idempotencia con ocho pruebas: primera ejecución, repetición
  que devuelve la respuesta original, conflicto por cuerpo distinto, conflicto
  por operación distinta, aislamiento entre usuarios, liberación de la clave
  cuando la acción falla, y dos ejecuciones simultáneas que trabajan una sola vez.
- [x] Módulo `Inventario` con existencias y movimientos: ingreso, egreso, ajuste
  contra conteo y transferencia atómica.
- [x] Políticas `InventarioConsultar`, `InventarioOperar` e `InventarioAjustar`;
  la matriz de autorización pasó de 42 a 60 combinaciones.
- [x] Endpoints de inventario y de organización, con `Idempotency-Key` opcional.
- [x] Pruebas de concurrencia y atomicidad contra PostgreSQL, incluida la
  verificación de que la prueba de concurrencia tiene filo.
- [x] Composición física y apertura de empaques (tramo 3): empaques cerrados y
  sueltos para productos unitarios, contenedores individuales con su propio
  remanente para granel, apertura de ambos y consulta de composición que informa
  si concilia. Nueve pruebas contra PostgreSQL.
- [x] Pantallas de Web Core: organización con empresa, sucursales y depósitos;
  listado de existencias filtrable por depósito; y detalle por producto y
  depósito con composición física, kardex de movimientos, y las operaciones de
  ingreso, egreso, ajuste por conteo, transferencia y apertura.
- [x] `npm run lint` y `npm run build` sin errores.
- [x] Contrato HTTP verificado con usuarios reales: idempotencia de punta a
  punta —la misma clave con el mismo cuerpo no duplica el ingreso y con otro
  cuerpo devuelve 409—, egreso mayor que la existencia 409, transferencia que
  reparte 10 en 6 y 4, y `DIRECTIVO` con 200 al consultar y 403 al operar.

El cliente genera la clave de idempotencia con `crypto.randomUUID()` en cada
operación que mueve inventario, así que un reintento por conexión inestable
devuelve la respuesta original en lugar de duplicar el movimiento.

### Decisiones del tramo 3

- La composición se aplica **en la misma transacción** que el saldo. Aplicarlas
  por separado dejaría, ante un fallo entre ambas, la cantidad base y su
  desglose contradiciéndose.
- Abrir un empaque unitario consume el padre cerrado y entrega sus hijos: una
  caja abierta deja de existir como caja. La historia no permite rearmarla, así
  que no hace falta un estado intermedio.
- La apertura es **neutral para el saldo**. `TiposMovimiento.Signo` devuelve 0
  para `APERTURA`; una diferencia real al abrir se registra aparte como ajuste
  con su motivo.
- Un producto a granel **solo ingresa mediante un contenedor de reposición**:
  sin él no habría dónde alojar la mercadería y la composición no cerraría.
- El consumo de granel sale de los contenedores abiertos, del más antiguo al más
  nuevo. **No se abren contenedores automáticamente**: eso pertenece a US017.
  Un egreso contra mercadería que sigue cerrada devuelve
  `composicion_insuficiente`, que es distinto de no tener stock.
- Un producto con composición **no se ajusta por cantidad base**: un ajuste no
  dice qué empaques cambiaron y rompería la conciliación. Queda para el conteo
  físico por estado, en una historia posterior.

### Un detalle de PostgreSQL que costó encontrar

Restar de la composición no puede escribirse como
`INSERT ... VALUES (-1) ON CONFLICT DO UPDATE`: PostgreSQL evalúa el `CHECK` de
la columna **sobre la fila propuesta, antes de resolver el conflicto**, así que
un delta negativo lo viola aunque el valor final sea válido. Verificado
directamente contra el motor. La resta usa un `UPDATE` con
`AND cantidad >= @requerido`, que además hace de control de suficiencia sin
depender de atrapar una excepción.

### Sobre la prueba de concurrencia

Costó dos intentos encontrar una que sirviera, y conviene dejarlo escrito.

Lanzar **dos** egresos simultáneos no detecta nada: pasa igual quitando el
`FOR UPDATE`, porque cada operación hace varias consultas antes de la sección
crítica y casi nunca se solapan justo ahí.

Retener la fila desde la prueba y comprobar que el egreso se detiene **tampoco
sirve**: quien bloquea en ese escenario es el `UPDATE`, que toma el lock de
todos modos. La prueba pasa sin el `FOR UPDATE` y no prueba lo que dice.

La que sí tiene filo son **veinte egresos simultáneos** contra una existencia de
diez: sin el bloqueo falla en las cinco corridas de cinco, y con él pasa en las
cinco. El defecto que expone es una actualización perdida —varias operaciones
leen el mismo saldo y escriben un valor calculado sobre esa lectura vieja—, así
que además del conteo de confirmados se verifica que la cantidad de movimientos
registrados coincida con la existencia final.
