# Plan de implementación US015

Historia: `../user-stories/US015.md`
Plan anterior: `US020-plan.md`
Decisiones transversales: `../architecture/decisiones-transversales.md`

## Objetivo

Incorporar el padrón de clientes comerciales con sus contactos y domicilios, su
configuración comercial —lista de precios, sucursales habilitadas, vendedor y
preventista—, y el control de acceso de las cuentas de portal: autorregistro,
aprobación, vínculo y cartera, con el aislamiento resuelto siempre en el
servidor.

## Estado de partida

- US012 dejó `sucursal` y `usuario_sucursal`, el alcance operativo de los
  usuarios internos. **No se redefine acá**: esta historia lo cruza con las
  sucursales habilitadas de cada cliente (decisión D002).
- US014 dejó `lista_precios` y la resolución de precio, que hoy recibe la lista
  como parámetro. Esta historia es la que le da un dueño a esa lista.
- **US014 decidió que una lista no tiene vigencia propia**, solo `activo`. El
  edge case "lista asignada que vence" se traduce entonces a dos casos reales:
  la lista quedó inactiva, o no tiene importes vigentes para lo que se quiere
  cotizar. Ninguno de los dos inactiva al cliente.
- US020 dejó el alta de usuarios internos, la credencial temporal y la puerta de
  cambio obligatorio. Sin eso, las carteras de esta historia solo podrían
  asignarse a los usuarios del seed de desarrollo.
- `PREVENTISTA` no existe: ni el rol en la base, ni la constante en
  `RoleCodes`, ni la política `PortalPreventista`. Los tres se agregan acá.
- Web B2B y Mobile son hoy dos aplicaciones con pantalla de login y nada más.
- Es la primera historia con una entidad que se autorregistra desde afuera: todo
  lo anterior lo crea alguien que ya está autenticado.

## Decisiones

- **La sucursal principal es una fila marcada, no una columna del cliente.**
  Guardarla en `cliente` y además en `cliente_sucursal` crea dos lugares que
  pueden decir cosas distintas, y alguna operación va a actualizar uno solo. Va
  como `es_principal` en `cliente_sucursal`, con índice único parcial por
  cliente, igual que `deposito.es_predeterminado` en V010 y
  `presentacion.es_base` en V008.
- **Vendedor y preventista van en tablas separadas**, como el modelo conceptual
  de la historia: `cliente_vendedor` y `cliente_preventista`. Hoy son la misma
  forma —un usuario asignado a un cliente, con vigencia, uno activo por vez— y
  unificarlas ahorraría una restricción y un servicio. Se decide no hacerlo: son
  relaciones distintas y es previsible que una gane atributos que la otra no
  necesita —una comisión del vendedor, un tope de la cartera del preventista— y
  separar después obliga a migrar datos que ya están en producción. La
  duplicación es de forma, no de regla, y es barata; deshacer una unificación no
  lo es.
- **La asignación comercial usa el mismo mecanismo de vigencia que US014.**
  `tstzrange` semiabierto y `EXCLUDE USING gist` sobre `(id_cliente, vigencia)`
  en cada tabla. Da las tres reglas que pide la historia: un vendedor activo, un
  preventista activo, y los dos coexistiendo porque son tablas distintas. El
  histórico queda porque nada se borra.
- **El autorregistro crea la cuenta inactiva y la persona elige su password.**
  El formulario da de alta el usuario con rol `CLIENTE`, inactivo, y una
  solicitud `PENDIENTE` con los datos del comercio que declara. La alternativa
  —crear la cuenta recién al aprobar, con una credencial temporal de US020— deja
  el password en manos de quien aprueba y hacérselo llegar al cliente queda
  fuera del sistema, porque no hay correo en el alcance. Así, aprobar es un
  clic y no hay nada que entregar.
- **El autorregistro es el primer endpoint sin autenticar desde el login**, así
  que hereda el `LoginAttemptLimiter` de US008 en lugar de estrenar un mecanismo
  propio. Una vía anónima para crear cuentas sin límite es una vía para llenar
  la tabla de usuarios.
- **La entrega se corta en dos.** Primero el padrón y su configuración
  comercial, con Web Core; después los accesos, las carteras y el aislamiento.
  Son siete tablas y un error de modelado en las primeras se descubre mucho más
  barato antes de construir los accesos encima. El corte cae justo en un límite
  de migración, así que ni siquiera parte un script al medio.
- **Web B2B y Mobile reciben solo la resolución de contexto**, más el formulario
  de autorregistro. Quién soy, para qué cliente opero y en qué sucursal; en
  Mobile, la cartera del vendedor con las sucursales operables de cada cliente.
  El catálogo y los pedidos son US016, y construir esas pantallas acá sería
  adelantar la historia siguiente para mostrar una lista vacía.
- **El portal tiene su propio espacio de endpoints y nunca recibe el cliente por
  parámetro.** `/api/portal/...` lo resuelve desde la sesión. Reutilizar
  `/api/clientes/{id}` con una comprobación de autorización deja el identificador
  en manos de quien llama, y basta con que una ruta se olvide de comprobar para
  que un comercio vea a otro. Si el identificador no viaja, no hay nada que
  falsear.
- **Una solicitud de acceso no es un vínculo.** Quien se autorregistra informa
  los datos del comercio que dice representar, y ese comercio puede no existir
  en el padrón, o existir con otro nombre. Modelarlo como un `cliente_usuario`
  con `id_cliente` nulo obliga a que toda consulta del portal contemple una fila
  a medias. Va aparte, en `solicitud_acceso`, con los datos declarados en texto;
  aprobarla es lo que crea el vínculo contra el cliente que elige quien revisa.
- **Lo declarado es texto libre y el sistema no lo busca solo.** Quien revisa
  busca en el padrón y vincula. La alternativa —que el servidor resuelva la
  identificación contra el padrón— ahorraría un paso por revisión, y se descarta
  para no construir un mecanismo que responde distinto según si un comercio está
  o no cargado: aunque la respuesta al solicitante sea siempre la misma, el
  camino existe y hay que cuidarlo. Con texto libre no hay nada que filtrar.
- **Solo se autorregistran las cuentas `CLIENTE`.** El preventista representa
  varios comercios y su cuenta la crea `ADMINISTRACION` con el padrón de US020;
  después se le asigna la cartera. El AC habla de "el comercio que solicita
  representar", en singular, que es el caso del cliente. `solicitud_acceso` no
  necesita entonces una columna de rol solicitado.
- **Las cinco transiciones de la historia se reparten entre dos ciclos de vida.**
  Una solicitud termina `APROBADA` o `RECHAZADA`; suspender y revocar le pasan al
  vínculo, que es lo que existe después de aprobar. Meterlas todas en un mismo
  estado obligaría a que "revocada" signifique cosas distintas según si hubo o no
  aprobación previa.
- **Una cuenta `CLIENTE` se vincula con un solo cliente a la vez, y lo garantiza
  el motor.** Índice único parcial sobre `id_usuario WHERE estado = 'APROBADA'`.
  Validarlo en el servicio deja pasar dos aprobaciones simultáneas, que es
  exactamente el problema que US013 y US014 ya encontraron.
- **El preventista sí representa varios clientes**, así que su cartera no lleva
  esa restricción. La diferencia entre las dos reglas es la razón por la que el
  vínculo de cuenta y la asignación comercial son tablas distintas aunque las
  dos relacionen usuario con cliente.
- **La identificación fiscal se guarda dos veces: como la escribió el usuario y
  normalizada.** La comparación usa la normalizada; la presentación usa la
  original. Unicidad con índice único parcial sobre `(tipo, numero_normalizado)`
  `WHERE activo`, igual que `proveedor.identificacion_fiscal` en V012: un
  cliente inactivo conserva la suya y no bloquea al que la reemplaza.
- **La intersección de alcance se calcula en el servidor y en un solo lugar.**
  Sucursales del usuario según US012, cruzadas con las habilitadas al cliente.
  Intersección vacía es `403`, no una lista vacía: una lista vacía se ve igual
  que "todavía no cargaron nada" y el frontend termina inventando el motivo.
- **El estado del vínculo no se borra ni se reescribe.** `PENDIENTE`,
  `APROBADA`, `RECHAZADA`, `SUSPENDIDA` y `REVOCADA` son transiciones, y cada
  una guarda quién, cuándo y por qué. Es la misma forma que la máquina de
  estados de US013.
  Construir esas pantallas acá sería adelantar la historia siguiente para
  mostrarle al usuario una lista vacía.

## Modelo de datos

```text
cliente(id_cliente, codigo, razon_social, nombre_comercial,
        tipo_identificacion, numero_identificacion, numero_normalizado,
        id_lista, activo, fecha_alta, fecha_modificacion)

contacto_cliente(id_contacto, id_cliente, nombre, funcion, telefono, email,
        es_predeterminado, activo)

domicilio_cliente(id_domicilio, id_cliente, calle, numero, piso, departamento,
        localidad, provincia, codigo_postal, referencia,
        es_comercial, es_facturacion, es_entrega, es_entrega_predeterminado,
        activo)

cliente_sucursal(id_cliente, id_sucursal, es_principal, activo,
        id_usuario, fecha_alta)

cliente_vendedor(id_asignacion, id_cliente, id_usuario,
        vigencia TSTZRANGE, id_usuario_asigna, fecha_alta)

cliente_preventista(id_asignacion, id_cliente, id_usuario,
        vigencia TSTZRANGE, id_usuario_asigna, fecha_alta)
```

Segunda entrega:

```text
cliente_usuario(id_cliente_usuario, id_cliente, id_usuario, estado,
        id_usuario_reviso, fecha_estado, motivo)

solicitud_acceso(id_solicitud, id_usuario, comercio_declarado,
        identificacion_declarada, contacto_declarado, estado,
        id_usuario_reviso, fecha_solicitud, fecha_estado, motivo)
```

`solicitud_acceso.estado` es `PENDIENTE`, `APROBADA` o `RECHAZADA`.
`cliente_usuario.estado` es `APROBADA`, `SUSPENDIDA` o `REVOCADA`: el vínculo
nace aprobado, porque antes de aprobar no existe.

Restricciones locales:

- Una sola sucursal principal por cliente: índice único parcial
  `ON cliente_sucursal (id_cliente) WHERE es_principal AND activo`.
- Un solo domicilio de entrega predeterminado por cliente, con la misma forma.
- Un solo contacto predeterminado por función y cliente.
- Un vendedor activo por cliente y un preventista activo por cliente, sin
  solapamientos. La misma restricción en cada una de las dos tablas:

  ```sql
  EXCLUDE USING gist (
      id_cliente WITH =,
      vigencia WITH &&)
  ```

  Requiere `btree_gist`, que ya instaló V013. Que sean tablas separadas es lo
  que hace que un vendedor y un preventista puedan coexistir sin que la
  restricción los vea como un conflicto.
- Una cuenta aprobada pertenece a un solo cliente: índice único parcial
  `ON cliente_usuario (id_usuario) WHERE estado = 'APROBADA'`.
- `estado` de `cliente_usuario` y de `solicitud_acceso` acotados por `CHECK`.
- Índices de búsqueda sobre `UPPER(TRIM(codigo))` único, `LOWER(razon_social)`
  y `numero_normalizado`.

**La sucursal principal tiene que estar habilitada.** La historia lo pide
—"la sucursal principal queda habilitada por defecto"— y sale gratis: es la
misma fila, con `es_principal` y `activo` a la vez.

## Etapas

1. **Rol y padrón.** `PREVENTISTA`, y el alta de clientes con contactos y
   domicilios.
2. **Configuración comercial.** Lista asignada, sucursales habilitadas y
   asignación de vendedor y preventista con su histórico.
3. **Accesos.** Autorregistro, revisión, vínculo de cuentas y cartera del
   preventista.
4. **Aislamiento.** Resolución de contexto e intersección de alcance, aplicada a
   toda consulta del portal.
5. **Web Core.** Padrón, asignaciones y bandeja de solicitudes.
6. **Contexto en Web B2B y Mobile.** Quién soy, para qué cliente, en qué
   sucursal.

Son seis etapas y siete tablas: **es la historia más grande del backlog hasta
acá**. Se entrega en dos partes, cortando después de la etapa 2:

- **Primera entrega**: etapas 1, 2 y 5. Padrón, configuración comercial y Web
  Core. `V015` y `V016`.
- **Segunda entrega**: etapas 3, 4 y 6. Accesos, aislamiento y el contexto en
  los portales. `V017`.

El corte cae en un límite de migración, así que no parte ningún script al medio,
y un error de modelado en el padrón se descubre antes de construir los accesos
encima.

## Secuencia

Primera entrega:

1. Escribir `V015` con el rol `PREVENTISTA`. Es un `INSERT` con `ON CONFLICT`,
   igual que los seis roles de V003, y va aparte porque el seed de desarrollo lo
   necesita antes que el padrón.
2. Escribir `V016` con las seis tablas del padrón y su configuración comercial.
3. Registrar ambos en la solución, validar y aplicar contra PostgreSQL.
4. Agregar `PREVENTISTA` a `RoleCodes` y a la matriz de autorización, con las
   políticas `ClientesAdministrar` y `PortalPreventista` de D012.
5. Escribir `D003` con un usuario preventista y un cliente de demostración,
   para poder recorrer el portal sin cargar todo a mano.
6. Implementar el módulo `Clientes`: repositorios y servicios del padrón.
7. Implementar la configuración comercial y su histórico.
8. Exponer los endpoints de administración.
9. Construir las pantallas de Web Core.
10. Escribir las pruebas de duplicados, predeterminados y asignación.

Segunda entrega:

11. Escribir `V017` con `cliente_usuario` y `solicitud_acceso`.
12. Implementar autorregistro, revisión, vínculos y cartera.
13. Implementar la resolución de contexto y la intersección de alcance.
14. Exponer los endpoints del portal, separados de los de administración.
15. Resolver el contexto en Web B2B y Mobile, con el formulario de
    autorregistro.
16. Escribir las pruebas de aislamiento, cartera y alcance.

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

- Identificación escrita con separadores distintos: se detecta como duplicada.
- Cliente inactivo que conserva su identificación: no bloquea al cliente activo
  que la toma.
- Cliente sin identificación fiscal: se admite con código interno.
- Contactos y domicilios múltiples, con un solo predeterminado por función.
- Domicilio de entrega predeterminado inactivado: el cliente queda señalado como
  incompleto para pedidos que requieren entrega.
- La sucursal principal queda habilitada sin un segundo paso.
- Revocar la habilitación de una sucursal no altera nada anterior.
- **Dos asignaciones concurrentes de vendedor al mismo cliente: solo una entra.**
  Verificar quitando la restricción de exclusión y comprobando que entran las
  dos.
- Vendedor y preventista asignados a la vez al mismo cliente: conviven.
- Reasignar un vendedor cierra la asignación anterior y la conserva.
- Vendedor inactivado: el cliente conserva la referencia histórica y aparece
  como pendiente de reasignación.
- **Dos aprobaciones concurrentes de la misma cuenta contra clientes distintos:
  solo una entra.**
- Cuenta `CLIENTE` aprobada: consulta su cliente y **ningún otro**. La prueba
  tiene que pedir explícitamente los datos de otro cliente y recibir `403` o
  `404`, no una lista filtrada.
- Cuenta pendiente, rechazada, suspendida o revocada: no consulta nada
  comercial.
- Usuario con rol distinto de `CLIENTE`: no se puede vincular como acceso B2B.
- Varias cuentas aprobadas del mismo cliente ven los mismos pedidos.
- Preventista con cartera: ve sus clientes y ninguno más.
- Preventista y vendedor operando fuera de la intersección entre su alcance de
  US012 y las sucursales habilitadas al cliente: `403`.
- Intersección vacía: `403`, y no una lista vacía.
- Cliente inactivado: no origina pedidos nuevos, sus cuentas de portal no operan
  y sus contactos, domicilios e historial siguen consultables.
- Cliente con lista inactiva: sigue activo y la cotización informa por qué no
  puede cotizar.
- Búsqueda paginada por código, nombre, identificación, contacto, vendedor y
  estado.
- Cada combinación de rol y política nueva, incluido `PREVENTISTA`.

## Riesgos

- **El aislamiento es la parte que no puede fallar.** Un error en la resolución
  de contexto le muestra a un comercio los pedidos de otro. Las pruebas de
  aislamiento tienen que pedir el dato ajeno de frente, no comprobar que una
  lista filtrada vino vacía: un filtro que se olvida devuelve todo, y una prueba
  que solo cuenta filas no lo nota.
- **`PREVENTISTA` es un rol nuevo en un sistema con la matriz ya escrita.** Cada
  política existente pasa a tener una fila más, y la respuesta por defecto tiene
  que ser negar. La matriz de US009 se amplía con el rol completo, no solo con
  las políticas nuevas.
- **El autorregistro es el primer endpoint sin autenticar desde US008.** Hereda
  el rate limiting del login o abre una vía para crear cuentas en masa. Conviene
  resolverlo reutilizando `LoginAttemptLimiter` y no con un mecanismo nuevo.
- La historia toca tres frontends. Web B2B y Mobile son hoy cáscaras con login;
  lo que se agregue acá define su estructura de navegación y US016 va a
  construir encima.
- Siete tablas en una sola migración es mucho para revisar de una vez. Si
  aparece un error de modelado, se descubre tarde.

## Condiciones de parada

- Se pide cuenta corriente, límite de crédito o cobranzas: fuera del alcance.
- Se piden condiciones fiscales de un país concreto: fuera del alcance; la
  identificación es tipo y número, sin reglas de validación por jurisdicción.
- Se pide geocodificación, zonas de reparto u optimización de rutas: fuera del
  alcance.
- Se pide el catálogo o la toma de pedidos en Web B2B: pertenece a US016.
- Se pide que un usuario tenga más de un rol: US004 fija uno solo y cambiarlo
  afecta a todas las historias anteriores.
- Se pide multiempresa: fuera del alcance, y la instalación asume una empresa
  desde US012.

## Resultado esperado

Un comercio existe en el padrón con sus contactos, sus domicilios, su lista y
las sucursales donde compra. Las personas que lo representan entran por Web B2B
y ven ese comercio y ninguno más. Un preventista ve su cartera; un vendedor, la
suya. Y cuando alguien pide algo fuera de su alcance, el servidor lo rechaza sin
que ningún frontend tenga que acordarse de esconderlo.

## Estado de implementación

Primera entrega:

- [x] `V015` con el rol `PREVENTISTA`, aplicado contra PostgreSQL 17.10.
- [x] `V016` con el padrón, la configuración comercial y sus restricciones.
  Verificado con dieciséis casos contra el motor: identificación con separadores
  distintos detectada como duplicada, mismo número con otro tipo admitido, un
  cliente inactivo liberando su identificación y no pudiendo reactivarse si otro
  la tomó, tipo sin número rechazado, domicilio sin clasificación rechazado, un
  solo predeterminado de entrega y de contacto por función, una sola sucursal
  principal y siempre habilitada, y vendedor y preventista coexistiendo mientras
  dos vendedores solapados se rechazan.
- [x] Clientes, contactos y domicilios, con los predeterminados garantizados por
  índices únicos parciales y no por el servicio.
- [x] Lista asignada, sucursales habilitadas y asignación comercial con
  histórico. La intersección entre el alcance de US012 y las sucursales
  habilitadas se calcula en un solo lugar.
- [x] Endpoints de administración: padrón, contactos, domicilios, sucursales,
  asignaciones y sucursales operables.
- [x] Política `ClientesAdministrar` y matriz ampliada con `PREVENTISTA`, que
  entra como rol completo: cada política existente pasa a tener una fila más y
  la respuesta por defecto es negar.
- [x] `D003` con el preventista, una lista con importes y un override, y dos
  clientes de demostración: uno completo y otro sin identificación fiscal.
  Repetible, verificado corriéndolo dos veces. Su credencial entra en la misma
  prueba automatizada que valida las de `D001` contra el verificador.
- [x] Pantallas de Web Core: padrón con avisos y ficha con contactos,
  domicilios, sucursales y asignación comercial.
- [x] Pruebas de duplicados, predeterminados y asignación contra PostgreSQL: 20
  casos, incluida el alta concurrente de dos vendedores sobre el mismo cliente.

Segunda entrega:

- [x] `V017` con `cliente_usuario` y `solicitud_acceso`, verificado con diez
  casos contra el motor antes de aplicarlo.
- [x] Autorregistro con el limitador de US008, revisión y vínculo de cuentas.
- [x] Cartera del preventista y del vendedor.
- [x] Resolución de contexto e intersección de alcance, bajo `/api/portal` y sin
  que el cliente viaje nunca como parámetro.
- [x] Política `PortalPreventista`.
- [x] Contexto resuelto en Web B2B y Mobile, con el formulario de autorregistro.
- [x] Pruebas de aislamiento, cartera y alcance contra PostgreSQL: 14 casos que
  piden el dato ajeno de frente en lugar de contar filas.

## Punto de retomada

**US015 terminada**, las dos entregas. 376 pruebas en verde, `npm run lint` y
`npm run build` limpios en los tres frontends, y el ciclo completo recorrido
contra la aplicación levantada: autorregistro anónimo, cuenta que no entra hasta
la aprobación, revisión que vincula, contexto resuelto, carteras de preventista
y vendedor con sus intersecciones, y revocación que corta el acceso.

Lo que sigue es **US016**, toma de pedidos por sucursal. Encuentra resuelto el
padrón, la resolución de precio de US014, el contexto del portal y la cartera con
su alcance; lo que agrega es el pedido en sí.

Dos cosas que US016 va a necesitar y que esta historia dejó anotadas:

- Los pedidos copian el domicilio como instantánea. `domicilio_cliente` ya marca
  el predeterminado de entrega y la ficha avisa cuando hay domicilios de entrega
  sin ninguno predeterminado.
- Un pedido nunca mezcla sucursales. `cliente_sucursal` y las sucursales
  operables de `/api/portal` son de dónde sale la lista válida para cada
  combinación de usuario y comercio.
