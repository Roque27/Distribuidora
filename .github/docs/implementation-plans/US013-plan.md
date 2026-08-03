# Plan de implementación US013

Historia: `../user-stories/US013.md`
Decisiones transversales: `../architecture/decisiones-transversales.md`

## Objetivo

Incorporar proveedores, órdenes de compra por sucursal y recepciones que
aumentan el inventario solo con lo efectivamente recibido.

## Estado de partida

- US011 dejó el catálogo con presentaciones y factores; US012, las existencias,
  los movimientos y la idempotencia.
- La cadena versionada llega a V011.
- El registro de movimientos abre su propia transacción por movimiento. Una
  recepción de varios renglones necesita que todos ellos y el cambio de estado
  de la orden ocurran en una sola.
- No existe todavía numeración de documentos, aunque la decisión D006 ya la
  define. Esta es la primera historia que la necesita.

## Decisiones

- Numeración según D006: una secuencia PostgreSQL por tipo de documento, con
  huecos admitidos. El número se compone con un prefijo legible —`OC-000001`,
  `REC-000001`— y se guarda como texto único.
- La instantánea del renglón se guarda en columnas, no en un documento JSON: se
  consulta y se audita con SQL corriente. Copia código y nombre del producto,
  SKU y nombre de la presentación, el factor aplicado y el costo unitario.
- **La confirmación de una recepción es una sola transacción** que abarca los
  movimientos de inventario, las filas de recepción y el nuevo estado de la
  orden. Para lograrlo se extrae del repositorio de inventario un aplicador que
  acepta una conexión y transacción existentes; la lógica de saldos y
  composición sigue viviendo en inventario y no se duplica en compras.
- Una sobreentrega no se acepta contra la orden. Se recibe lo pendiente y el
  excedente exige una recepción directa vinculada, que deja las dos partes
  auditables por separado.
- El costo real distinto del ordenado se registra junto al ordenado, nunca en
  su lugar, y exige motivo.
- Una recepción confirmada es inmutable. Una corrección se hace con operaciones
  compensatorias, no editando el pasado.
- Las compras usan la moneda única de la instalación; no se guarda moneda por
  documento.

## Modelo de datos

```text
proveedor(id_proveedor, codigo, razon_social, identificacion_fiscal,
          contacto_nombre, contacto_telefono, contacto_email, activo)
proveedor_producto(id_proveedor, id_producto, id_presentacion, codigo_proveedor)

orden_compra(id_orden, numero, id_proveedor, id_sucursal, estado,
             total NUMERIC(18,2), observacion, fecha_emision, fecha_documento,
             id_usuario)
orden_compra_renglon(id_renglon, id_orden, id_producto, id_presentacion,
                     cantidad NUMERIC(18,6), costo_unitario NUMERIC(18,2),
                     subtotal NUMERIC(18,2), cantidad_recibida NUMERIC(18,6),
                     codigo_producto, nombre_producto, sku_presentacion,
                     nombre_presentacion, factor_aplicado NUMERIC(18,6))

recepcion(id_recepcion, numero, id_orden, id_proveedor, id_sucursal,
          id_deposito, numero_remito, fecha_remito, es_directa, motivo,
          observacion, fecha_confirmacion, id_usuario)
recepcion_renglon(id_renglon_recepcion, id_recepcion, id_orden_renglon,
                  id_producto, id_presentacion, cantidad_recibida,
                  cantidad_rechazada, costo_unitario_real, motivo_diferencia)
```

Restricciones locales como `CHECK`: cantidades y costos positivos, dominio
cerrado de estado, cantidad recibida acumulada no mayor que la solicitada, y
recepción directa sin orden asociada.

## Etapas

1. **Proveedores y órdenes.** Padrón, alta de órdenes en borrador, emisión con
   instantánea, cancelación y consulta.
2. **Recepciones.** Confirmación atómica contra la orden, recepciones
   parciales, costo real divergente y recepción directa.

## Secuencia

1. Escribir `V012` con la estructura y las secuencias de numeración.
2. Registrar en la solución, validar y aplicar contra PostgreSQL.
3. Extraer el aplicador de movimientos para que compras pueda participar de la
   misma transacción, sin mover la lógica de saldos fuera de inventario.
4. Implementar el módulo `Compras`: repositorios, reglas de estado y servicios.
5. Registrar las políticas `ComprasOperar` y `ComprasExcepcion` de la decisión
   D012 y ampliar la matriz de autorización.
6. Exponer los endpoints con idempotencia en la confirmación de recepciones.
7. Construir las pantallas de Web Core.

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

- Ciclo completo de borrador a recibida total.
- Varias recepciones parciales que van dejando el saldo pendiente correcto.
- Emitir y cancelar sin recibir no cambia el inventario.
- Conversión desde cajas, bolsas y cantidades fraccionadas.
- **Una recepción de varios renglones cuyo último movimiento falla no deja
  ninguno de los anteriores ni cambia el estado de la orden.** Es la prueba que
  demuestra que la transacción abarca todo.
- Recepciones concurrentes sobre la misma cantidad pendiente no la superan
  entre ambas. Verificar quitando el control y comprobando que falla.
- Idempotencia de la confirmación de recepción.
- Sobreentrega separada como recepción directa vinculada.
- Costo real divergente con motivo, conservando el ordenado.
- Recibir en un depósito de otra sucursal se rechaza.
- Identificación fiscal duplicada entre proveedores activos se rechaza.
- Cada combinación de rol y política nueva.

## Condiciones de parada

- Se pide facturación, impuestos o cuenta corriente de proveedores: están fuera
  del alcance.
- Se pide recibir contra órdenes de otra sucursal: contradice la historia.
- Aparece la necesidad de lotes en la recepción: pertenece a US019 y debe
  planificarse como extensión, no adelantarse aquí.

## Resultado esperado

Las compras quedan trazables desde la orden hasta los movimientos de inventario
que generó cada recepción, sin que lo solicitado se confunda nunca con lo
recibido.

## Estado de implementación

- [x] `V012` escrito, registrado y aplicado contra PostgreSQL 17.10, con las dos
  secuencias de numeración. Doce reglas de rechazo comprobadas contra el motor:
  segunda identificación fiscal entre proveedores activos, código de proveedor
  duplicado por formato, estado de orden fuera de dominio, borrador con fecha de
  emisión, orden emitida sin ella, número de orden duplicado, cantidad recibida
  mayor que la solicitada, recepción directa sin motivo, recepción directa
  asociada a una orden, recepción contra orden sin orden, costo real sin motivo
  de diferencia, y borrado de un proveedor con órdenes. Un proveedor inactivo sí
  conserva su identificación fiscal, que es lo que permite no perder historial.
- [x] Aplicador de movimientos reutilizable en una transacción externa:
  `IAplicadorMovimientos`, implementado por el repositorio de inventario y
  registrado como la misma instancia que `IInventarioRepository`.
- [x] Modelo de dominio de compras y su máquina de estados.
- [x] Proveedores y órdenes de compra con su ciclo de estados.
  `NpgsqlProveedorRepository` asigna el código interno en la misma sentencia que
  el alta, tomando el identificador de la secuencia antes de insertar. La
  instantánea del renglón se escribe al emitir, en la misma transacción que el
  cambio de estado: una orden emitida sin factor pactado no podría recibirse.
- [x] Recepciones atómicas, parciales, directas y con costo real.
  `NpgsqlRecepcionRepository.ConfirmarAsync` bloquea la orden y sus renglones,
  controla lo pendiente, aplica los movimientos con
  `IAplicadorMovimientos.AplicarEnTransaccionAsync` y escribe las filas de
  recepción y el nuevo estado, todo en una transacción. El número de recepción
  se sella en el `id_referencia` de cada movimiento dentro de esa transacción,
  porque recién ahí existe.
- [x] Políticas nuevas y matriz de autorización ampliada. `ComprasOperar` y
  `ComprasExcepcion` según D012, con la matriz de roles cubierta por
  `AuthorizationPolicyTests`.
- [x] Endpoints y pantallas de Web Core. Proveedores, órdenes con su detalle y
  recepción por renglón, y recepción directa. La confirmación viaja con
  `Idempotency-Key` generada por el cliente.
- [x] Pruebas de atomicidad, concurrencia e idempotencia contra PostgreSQL:
  dieciséis casos en `ComprasIntegracionTests`.

## Lo que quedó fuera y por qué

- **Un renglón rechazado por completo no se registra.** El `CHECK`
  `ck_recepcion_renglon_cantidad` de V012 exige `cantidad_recibida > 0`, así que
  el rechazo se informa junto a una cantidad aceptada o en la observación de la
  recepción. Admitir un renglón con cero recibido y algo rechazado necesita un
  script nuevo que relaje el `CHECK` a `cantidad_recibida + cantidad_rechazada > 0`.
- **Las cantidades son enteros de presentaciones.** Igual que en inventario: la
  fracción la aporta el factor, no el conteo de bultos. Una bolsa de 25,5 kg
  llega a la unidad base fraccionada sin que se pidan media bolsa.
- **No hay pantalla de edición de un borrador.** El endpoint `PUT` existe y
  reemplaza los renglones; Web Core hoy crea, emite, recibe y cancela.

## Punto de retomada

US013 está completa. La cadena versionada llega a V012 y no se agregaron
scripts: todo el trabajo fue de aplicación.

La próxima historia del backlog es **US014**. Lo que deja US013 para
reutilizar:

- `IAplicadorMovimientos` es el punto por el que cualquier módulo participa de
  la transacción de inventario sin duplicar la lógica de saldos y composición.
  Pedidos y producción lo van a necesitar igual.
- El patrón de confirmación —bloquear el documento, controlar el saldo con la
  fila tomada, aplicar, escribir y recién ahí derivar el estado— es el mismo que
  pide US017 para la preparación de pedidos.
- La numeración de D006 ya tiene dos secuencias en uso; una tercera se agrega
  del mismo modo, con su prefijo legible y huecos admitidos.
