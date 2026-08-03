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

- [ ] `V013` escrito, registrado y aplicado contra PostgreSQL.
- [ ] Listas de precios y sus importes globales con vigencia.
- [ ] Override por sucursal y exclusión de surtido.
- [ ] Resolución de precio y cotización, incluido el granel.
- [ ] Actualización masiva con vista previa y auditoría.
- [ ] Política nueva y matriz de autorización ampliada.
- [ ] Endpoints y pantallas de Web Core.
- [ ] Pruebas de vigencia, concurrencia y redondeo contra PostgreSQL.

## Punto de retomada

Sin empezar. Se arranca por el **paso 1 de la secuencia**: escribir `V013`.

El mecanismo de vigencias ya está probado contra el motor, así que `V013` puede
escribirse directo con las restricciones de exclusión tal como figuran en el
modelo de datos.

Lo que conviene resolver primero dentro de ese paso, porque condiciona el resto
del esquema: el índice único sobre `presentacion (id_presentacion, id_producto)`
que habilita la clave foránea compuesta. Sin él, la garantía de que un precio no
apunte a la presentación de otro producto queda en la aplicación, y ese es
justamente el tipo de regla que US013 mostró que conviene tener en la base.
