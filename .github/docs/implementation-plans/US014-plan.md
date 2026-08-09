# Plan de implementación US014

Historia: `../user-stories/US014.md`
Decisiones transversales: `../architecture/decisiones-transversales.md`

## Objetivo

Incorporar listas de precios con vigencia, importes globales por producto y
modalidad, override por sucursal y exclusión de surtido, y una única operación
de resolución que decida qué precio se aplica.

## Estado de partida

- US011 dejó las presentaciones con `habilitada_venta` y `es_base`, y el
  producto con `venta_granel`, `cantidad_minima_venta` e `incremento_venta`.
  Todo lo que hace falta para saber qué se puede vender ya existe.
- US012 dejó `empresa.moneda`, las sucursales y el alcance de usuario.
- US013 dejó `Catalogo/Importes.cs` con la regla monetaria de D001: dos
  decimales, redondeo al par, una sola aplicación sobre el subtotal.
- La cadena versionada llega a V012.
- **Los clientes no existen todavía**: se crean en US015. US014 no puede
  asignarle una lista a un cliente, aunque la historia lo mencione.
- Es la primera historia que necesita rangos temporales y prohibir
  solapamientos. Ninguna tabla anterior tiene vigencia.

## Decisiones

- **Una modalidad de venta es una presentación, o el granel por unidad base.**
  La clave comercial es `(lista, producto, presentación)` con la presentación en
  `NULL` para el granel. Es lo que mantiene `Bolsa cerrada 20 kg` y `20 kg a
  granel` como dos filas distintas con precios independientes, que es lo que la
  historia pide explícitamente. La unicidad se resuelve con
  `COALESCE(id_presentacion, 0)`, igual que en `proveedor_producto` de V012.
- **La vigencia es un `tstzrange` y el solapamiento lo prohíbe el motor** con
  `EXCLUDE USING gist`, que exige la extensión `btree_gist`.
  La alternativa —dos columnas `desde`/`hasta` y validar en el servicio— se
  descarta: dos altas simultáneas validan contra el estado previo y ambas
  entran, exactamente como pasaría con la sobreentrega de US013 sin el bloqueo.
  La historia exige que no haya resoluciones ambiguas, y el único lugar donde un
  solapamiento no puede colarse es el motor.
- **El rango es semiabierto `[desde, hasta)`.** Un precio que arranca en el
  instante en que termina el anterior no solapa. Con rango cerrado, todo reemplazo
  necesitaría restar un tick, y el tamaño del tick es una decisión que nadie
  quiere tomar.
- **`hasta` nulo se guarda como `'infinity'`**: un precio sin vigencia final
  sigue rigiendo hasta que otro lo reemplace o se lo inactive.
- **El precio cero es un importe válido y la ausencia es ausencia de fila.**
  `importe` es `NOT NULL CHECK (importe >= 0)`. Si el faltante se representara
  con `NULL`, cada consulta tendría que distinguir dos formas de "no hay precio"
  y alguna se olvidaría.
- **La resolución vive en un solo servicio del backend** y devuelve, además del
  importe, de dónde salió: override de sucursal o importe global. Web Core tiene
  que mostrar esa diferencia y no puede deducirla consultando dos veces.
- **La exclusión de surtido gana sobre el override.** Si una sucursal excluye un
  producto que además tiene precio propio, el producto no se ofrece allí. Es un
  edge case explícito de la historia y conviene que esté escrito en el servicio,
  no implícito en el orden de los `JOIN`.
- **La actualización masiva no edita: cierra y abre.** Cada precio afectado
  recibe un `hasta` y nace una fila nueva con el importe actualizado. El
  histórico queda intacto porque nunca se lo toca.
- **La lista se pasa como parámetro.** Hasta US015 no hay cliente al que
  asignársela. Existe una lista predeterminada y la resolución la usa cuando no
  se informa otra.
- **La lista no tiene vigencia propia, solo `activo`.** El único eje temporal es
  el del precio. El detalle está más abajo, en su propia sección.

## Modelo de datos

```text
lista_precios(id_lista, codigo, nombre, es_predeterminada, activo)

precio_lista(id_precio, id_lista, id_producto, id_presentacion,
             importe NUMERIC(18,2), vigencia TSTZRANGE, id_usuario, fecha_alta)

precio_lista_sucursal(id_precio_sucursal, id_lista, id_sucursal, id_producto,
             id_presentacion, importe NUMERIC(18,2), vigencia TSTZRANGE,
             id_usuario, fecha_alta)

exclusion_surtido_sucursal(id_sucursal, id_producto, id_presentacion,
             motivo, id_usuario, fecha_alta)

actualizacion_masiva(id_actualizacion, id_lista, porcentaje NUMERIC(9,4),
             precios_afectados, id_usuario, fecha)
```

Restricciones locales:

- Una sola lista predeterminada activa: índice único parcial
  `WHERE es_predeterminada AND activo`.
- Sin solapamientos, en los dos niveles:

  ```sql
  EXCLUDE USING gist (
      id_lista WITH =,
      id_producto WITH =,
      (COALESCE(id_presentacion, 0)) WITH =,
      vigencia WITH &&)
  ```

  El de sucursal agrega `id_sucursal WITH =`.
- `importe >= 0` y `NOT empty(vigencia)`.
- **La presentación pertenece al producto lo garantiza el motor.** Requiere un
  índice único sobre `presentacion (id_presentacion, id_producto)` para poder
  declarar una clave foránea compuesta desde las tablas de precio. Sin eso, un
  precio podría apuntar a la presentación de otro producto y solo lo detectaría
  la aplicación.

## Etapas

1. **Listas y precios globales.** Padrón de listas, importes con vigencia,
   reemplazo y consulta.
2. **Sucursal.** Override de importe y exclusión de surtido.
3. **Resolución.** La operación de cotización, incluido el granel con mínimo e
   incremento.
4. **Actualización masiva.** Vista previa, confirmación y auditoría.

## Secuencia

1. Escribir `V013` con `btree_gist`, las cuatro tablas, las exclusiones y el
   índice único que habilita la clave foránea compuesta de presentación.
2. Registrar en la solución, validar y aplicar contra PostgreSQL.
3. Implementar el módulo `Precios`: repositorios, servicios y la resolución.
4. Registrar la política `PreciosAdministrar` de D012 y ampliar la matriz.
5. Exponer los endpoints, incluida la cotización.
6. Construir las pantallas de Web Core, con el tablero de faltantes.
7. Escribir las pruebas de vigencia, concurrencia y redondeo.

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

- Precio independiente por unidad, pack y blíster: cambiar uno no toca los otros.
- Una sucursal sin override cotiza con el importe global.
- El override de una sucursal no afecta a las demás, y retirarlo devuelve la
  cotización al global.
- Exclusión de surtido en una sucursal sin alterar el resto.
- Producto excluido que además tiene override: no se ofrece allí.
- **Dos altas concurrentes de precios solapados: solo una entra.** Verificar
  quitando la restricción de exclusión y comprobando que entran las dos.
- Precio cero se cotiza como cero y no se confunde con precio faltante.
- Vigencia pasada, actual y futura: la futura no cotiza.
- Granel: cantidad fuera del incremento no se cotiza redondeando en silencio.
- Contenedor cerrado de 20 kg y 20 kg a granel con precios distintos, sin que
  uno se deduzca del otro.
- Redondeo una sola vez sobre el subtotal, con las mismas pruebas de
  `Importes` como referencia.
- Detección de productos vendibles sin precio vigente.
- Actualización masiva: vista previa, confirmación, auditoría y precios
  históricos intactos.
- Cada combinación de rol y política nueva.

## Riesgos

- **`btree_gist` es la primera extensión del proyecto.** En un ambiente donde el
  usuario de la aplicación no sea superusuario, `CREATE EXTENSION` falla y hay
  que instalarla aparte. En el Docker local el usuario es `postgres` y funciona.
- D013 dice que nada depende de características exclusivas de PostgreSQL 17.
  `btree_gist` y las restricciones de exclusión existen desde mucho antes, así
  que el compromiso se mantiene, pero conviene dejarlo anotado en la decisión.

## Prueba de concepto ya realizada

El mecanismo se verificó contra la base de desarrollo antes de escribir el plan,
sobre tablas temporales. La extensión se desinstaló después: la instala `V013`,
no una sesión manual.

- `CREATE EXTENSION IF NOT EXISTS btree_gist` funciona con el usuario del
  migrador.
- La restricción con la expresión `COALESCE(id_presentacion, 0)` se crea sin
  problema. Es lo que permite que el granel, sin presentación, no colisione con
  las presentaciones del mismo producto.
- Dos vigencias contiguas `[2026-01-01, 2026-06-01)` y `[2026-06-01, infinity)`
  conviven: el rango semiabierto hace que un reemplazo no necesite restar un
  tick.
- Un solapamiento se rechaza en el motor:

  ```text
  ERROR: conflicting key value violates exclusion constraint
  ```

Queda confirmado que la decisión de prohibir solapamientos en la base es
viable, que era la única incógnita capaz de invalidar el modelo entero.

## Condiciones de parada

- Se pide descuento por cliente, volumen o promoción: está fuera del alcance.
- Se pide asignar la lista a un cliente: pertenece a US015 y no puede
  implementarse antes de que existan los clientes.
- Se pide descomponer impuestos, percepciones o recargos: fuera del alcance.
- Se pide cambiar la moneda de la instalación con precios ya cargados: se
  rechaza y requiere un proceso de migración que no es parte de esta historia.

## Resultado esperado

Dada una lista, una sucursal, un producto, una modalidad y una fecha, el backend
responde un único precio o dice que el producto no se cotiza. Nunca elige entre
dos vigencias, y ningún precio anterior se pierde.

## Estado de implementación

- [x] `V013` escrito, registrado y aplicado contra PostgreSQL 17.10, con la
  extension `btree_gist`, las cinco tablas y las dos restricciones de
  exclusion. Verificado con catorce casos contra el motor: solapamiento
  rechazado en los dos niveles, vigencias contiguas `[a,b)` `[b,infinity)`
  aceptadas, granel y presentacion del mismo producto conviviendo, presentacion
  de otro producto rechazada por la clave foranea compuesta, importe cero
  admitido y negativo rechazado, rango cerrado y rango sin limite superior
  rechazados, y una sola lista predeterminada activa.
- [x] Listas de precios y sus importes globales con vigencia. `ListaPreciosService`
  y `PrecioService`, con reemplazo por cierre y apertura, historial completo y
  tablero de faltantes.
- [x] Override por sucursal y exclusión de surtido. Retirar el override cierra
  su vigencia y la sucursal vuelve al global sin copiar nada.
- [x] Resolución de precio y cotización, incluido el granel. `CotizacionService`,
  una sola consulta al motor y la precedencia escrita: exclusión, después
  override, después global.
- [x] Actualización masiva con vista previa y auditoría. El importe nuevo lo
  calcula `Importes` y no SQL, porque PostgreSQL redondea hacia arriba y D001
  manda redondeo al par: la cuenta en el motor daría una vista previa que no
  coincide con lo que se confirma.
- [x] Política nueva y matriz de autorización ampliada. `PreciosAdministrar`
  para cargar precios; cotizar queda bajo `OperacionComercial`, porque es parte
  de vender.
- [x] Endpoints: listas, precios, historial, faltantes, override, exclusiones,
  actualización masiva y las dos cotizaciones.
- [x] Pantallas de Web Core: listas, detalle de lista con importes, historial,
  tablero de faltantes y actualización masiva, y surtido por sucursal con el
  verificador de precio que muestra el origen del importe.
- [x] Pruebas de vigencia, concurrencia y redondeo contra PostgreSQL: 19 casos
  en `PreciosIntegracionTests`, incluida el alta concurrente de dos vigencias
  solapadas.

## Ajustes al plan durante la ejecución

- **La garantía de presentación es un índice único, no una restricción.**
  PostgreSQL acepta un índice único como destino de una clave foránea, y a
  diferencia de `ALTER TABLE ... ADD CONSTRAINT` admite `IF NOT EXISTS`. Evita
  un bloque `DO` que, además, habría roto la ejecución transaccional: el
  migrador detecta control de transacción con una expresión regular que busca
  `BEGIN` a principio de línea, y el `BEGIN` de un bloque `DO` la activa. El
  script habría corrido fuera de transacción sin que nadie lo notara.
- **La vigencia exige los dos extremos definidos.** `CHECK` sobre
  `lower_inc`, `NOT upper_inc`, y ambos límites no nulos. Sin eso, un rango sin
  límite superior y otro terminado en `'infinity'` conviven representando lo
  mismo, y la consulta de resolución tendría que contemplar las dos formas.
- **La función es `isempty`, no `empty`** como decía el modelo de datos.
- **La cadena estaba trabada antes de empezar**, por un problema de fin de línea
  ajeno a US014: ver `D015`. Se normalizó el cálculo del checksum en
  `ScriptCatalog`, se agregó `.gitattributes` y se recreó la base de desarrollo.
- **Una exclusión sin presentación excluye el producto entero.** Es el caso que
  pide la historia —"una sucursal no comercializa este producto"— y no obliga a
  enumerar presentación por presentación. Consecuencia asumida: **excluir
  únicamente la modalidad granel no se puede expresar**, porque en las tablas de
  precio la presentación nula ya significa granel. Una sucursal sin balanza que
  igual venda los envases cerrados necesitaría una columna de alcance en
  `exclusion_surtido_sucursal`, y eso es un `V014`.
- **Una presentación se vende por unidades enteras.** El fraccionamiento es la
  otra modalidad. La historia no lo dice con esas palabras, pero cotizar dos
  packs y medio no significa nada.
- **La resolución exige la modalidad habilitada, no solo el precio.** Una
  presentación inactivada conserva su precio histórico y deja de cotizar, que es
  el edge case explícito de la historia. Lo mismo con un producto que deja de
  ser vendible.

## La lista no tiene vigencia propia

La historia pide que una lista informe "código único, nombre, vigencia y
estado". La lista lleva `activo` y nada más: **el único eje temporal es el del
precio**. Decidido el 2026-08-07, después de aplicar `V013`.

- Una lista sin precios vigentes no cotiza nada. La vigencia de lista no agrega
  ningún caso que las vigencias de precio no cubran ya.
- Un segundo eje temporal habilita el caso "precio vigente dentro de una lista
  que no lo está", que es exactamente la clase de ambigüedad que la historia
  manda eliminar. Resolverlo obliga a elegir entre no cotizar o caer a la lista
  predeterminada, y esta última deja a un cliente comprando a un precio que
  nadie le asignó, sin que nada falle.
- Una lista de campaña que arranque y venza sola es una función distinta.
  Cuando se pida, necesita su propia historia y una regla explícita de respaldo,
  no una columna agregada de apuro.

## Punto de retomada

**US014 terminada.** Los siete pasos de la secuencia están hechos y verificados:
271 pruebas en verde, `npm run lint` y `npm run build` limpios, y las
operaciones recorridas contra la aplicación levantada con los datos de `D002`.

Lo único que queda abierto es la limitación anotada arriba: excluir únicamente
la modalidad granel no se puede expresar. Si aparece la necesidad, es un `V014`
con una columna de alcance en `exclusion_surtido_sucursal`.

Lo que sigue en el proyecto es **US015**, clientes. Ahí aparece a quién
asignarle una lista, que es la pieza que US014 tuvo que dejar como parámetro.

Endpoints disponibles:

```text
GET    /api/precios/listas
POST   /api/precios/listas
PUT    /api/precios/listas/{id}
POST   /api/precios/listas/{id}/activacion
DELETE /api/precios/listas/{id}/activacion
POST   /api/precios/listas/{id}/predeterminada
GET    /api/precios/listas/{id}/precios
GET    /api/precios/listas/{id}/precios/historial
POST   /api/precios/listas/{id}/precios
POST   /api/precios/listas/precios/{idPrecio}/cierre
GET    /api/precios/listas/{id}/faltantes
POST   /api/precios/listas/{id}/actualizaciones/vista-previa
POST   /api/precios/listas/{id}/actualizaciones
GET    /api/precios/listas/{id}/actualizaciones
GET    /api/precios/sucursales/{idSucursal}/precios
POST   /api/precios/sucursales/{idSucursal}/precios
POST   /api/precios/sucursales/{idSucursal}/precios/{idPrecioSucursal}/cierre
GET    /api/precios/sucursales/{idSucursal}/exclusiones
PUT    /api/precios/sucursales/{idSucursal}/exclusiones
DELETE /api/precios/sucursales/{idSucursal}/exclusiones
GET    /api/precios/cotizaciones
GET    /api/precios/cotizaciones/subtotal
```

Ajustes que salieron de construir las pantallas:

- **Terminar una vigencia es un `POST .../cierre`, no un `DELETE`.** Lleva
  cuerpo —el instante de cierre— y no borra nada: el precio sigue existiendo con
  su tramo terminado. Un `DELETE` con cuerpo además es de los que algún proxy
  descarta en el camino.
- **La búsqueda de importes devuelve los datos de catálogo.** La grilla mostraba
  identificadores crudos y resolverlos desde la pantalla habría sido una
  consulta por fila para escribir un nombre que la misma consulta ya tenía.
  Mismo criterio en overrides y exclusiones.
- **`OrigenPrecio` y `EstadoVigencia` viajan como texto.** Un `0` en el JSON no
  le dice nada a quien lee la respuesta, y renumerar el enum cambiaría en
  silencio lo que entiende el cliente.
- **El verificador de precio vive en la pantalla de sucursal**, no en una
  pantalla aparte: la pregunta "¿por qué acá sale este precio?" se hace mirando
  el surtido de esa sucursal, y la respuesta es el chip de origen.
