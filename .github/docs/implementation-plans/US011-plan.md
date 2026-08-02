# Plan de implementación US011

Historia: `../user-stories/US011.md`
Decisiones transversales: `../architecture/decisiones-transversales.md`

## Objetivo

Incorporar el catálogo maestro —tipos de medición, unidades, categorías,
marcas, productos y presentaciones— como primer módulo de dominio del monolito,
con conversión decimal exacta y sin registrar todavía stock ni importes.

## Estado de partida

- La cadena versionada llega a V007 y solo modela identidad. El número 004 está
  vacante y no se reutiliza.
- No existe ningún módulo de dominio en el backend: `Identity` y `Health` son lo
  único implementado.
- Web Core es un scaffold de Vite con `App.jsx` y `authClient.js`. No tiene
  routing, manejo de estado, formularios ni componentes de tabla.
- No hay PostgreSQL disponible en el entorno de desarrollo actual.
- US009 dejó cinco políticas de autorización; D012 define las dieciocho nuevas.

## Precondiciones

- Una instancia PostgreSQL accesible. Sin ella, el plan se implementa pero su
  DoD no puede cerrarse: las reglas de conversión, unicidad y jerarquía exigen
  verificación real, no inspección de archivos.
- Las migraciones se aplican con `Distribuidora.DatabaseMigrator`; la API nunca
  ejecuta DDL.

## Decisiones

- Dos migraciones incrementales: `V008` con la estructura y `V009` con el seed
  de tipos de medición y unidades. El seed es dato de referencia del sistema y
  pertenece a la cadena versionada, no a `Distribuidora.Database.Dev`.
- La unidad de referencia de cada tipo se marca con `es_referencia` en
  `unidad_medida`, con índice único parcial por tipo. Evita la clave foránea
  circular entre `tipo_medicion` y `unidad_medida`.
- Tipos numéricos según D001: cantidades `NUMERIC(18,3)`, factores
  `NUMERIC(18,6)`, sin importes en esta historia.
- El factor total de una presentación hacia la unidad base se persiste
  calculado. Las operaciones posteriores necesitan ese valor como instantánea y
  recalcularlo en cada consulta sería frágil.
- Las reglas que cruzan tablas se validan en el servicio de dominio, no con
  `CHECK`: compatibilidad entre tipo físico y tipo de medición de la unidad
  base, profundidad máxima de tres niveles y coherencia de la composición. Un
  `CHECK` no puede hacer joins y un trigger por regla volvería opaco el modelo.
  Las restricciones locales a una fila sí van como `CHECK`.
- La ausencia de ciclos en categorías se valida con un recorrido recursivo de
  ancestros y un advisory lock transaccional durante la reasignación de padre.
  Sin ese lock, dos reasignaciones concurrentes pueden crear un ciclo aunque
  ambas validen correctamente contra el estado previo.
- Un código de barras es único en toda la instalación, incluso inactivo. La
  historia exige que no se reutilice.
- Los códigos internos y SKU se comparan normalizados: recortados, en
  mayúsculas y sin espacios internos redundantes. Se persiste el valor tal como
  lo escribió el usuario y la unicidad se aplica sobre índices funcionales,
  igual que V006 hizo con email y nombre de usuario.
- El alcance de Web Core en esta historia es el mínimo que permite administrar
  el catálogo. Ver la sección siguiente.

## Alcance del frontend

Web Core no tiene todavía routing ni convenciones de datos. Esta historia es la
primera que necesita pantallas de administración reales, así que además del
catálogo debe establecer esa base. Es el mayor riesgo de esfuerzo del plan.

Mínimo a construir:

- Routing y layout autenticado con navegación por módulo.
- Una convención única de acceso a datos sobre `authClient`, con manejo de
  carga, error y renovación de sesión.
- Componentes reutilizables de tabla paginada, formulario y confirmación.
- Pantallas de categorías, marcas, productos y presentaciones.
- Vista previa de conversión antes de confirmar una presentación.

Queda fuera: diseño visual elaborado, biblioteca de componentes de terceros,
internacionalización y modo offline.

## Modelo de datos

```text
tipo_medicion(id, codigo, nombre, activo)
unidad_medida(id, id_tipo_medicion, codigo, nombre, simbolo,
              factor NUMERIC(18,6), decimales, es_referencia, activo)
categoria(id, codigo, nombre, id_categoria_padre, activo)
marca(id, codigo, nombre, activo)
producto(id, codigo, nombre, id_categoria, id_marca, id_unidad_base,
         tipo_fisico, comprable, vendible, elaborable, estado,
         venta_granel, cantidad_minima_venta NUMERIC(18,3),
         incremento_venta NUMERIC(18,3))
presentacion(id, id_producto, sku, nombre, nivel, cantidad_contenida,
             id_unidad_contenida, factor_base NUMERIC(18,6),
             habilitada_compra, habilitada_venta, es_base,
             contenedor_reposicion, controla_cerrada, permite_apertura, activo)
composicion_presentacion(id_presentacion_padre PK, id_presentacion_hija, cantidad)
codigo_barras(id, id_presentacion, codigo UNIQUE, activo)
```

Restricciones locales como `CHECK`:

- `factor > 0`, `cantidad_contenida > 0`, `factor_base > 0`, `cantidad > 0`.
- `decimales BETWEEN 0 AND 3`.
- `es_referencia` implica `factor = 1`.
- `tipo_fisico` en `SIMPLE`, `UNITARIO_EMPAQUETADO`, `GRANEL`.
- `estado` en `BORRADOR`, `ACTIVO`, `INACTIVO`.
- `nivel` en `CAJA`, `BLISTER`, `UNIDAD` o nulo.
- Al menos una capacidad operativa entre comprable, vendible y elaborable.
- `venta_granel` implica mínimo e incremento positivos.
- `id_categoria_padre` distinto de la propia categoría.
- Padre e hija distintos en `composicion_presentacion`.

Clave primaria de `composicion_presentacion` sobre el padre: una presentación
compone un único tipo de contenido, lo que descarta kits.

## Contrato de API

- `GET /api/catalogo/unidades`, `GET /api/catalogo/tipos-medicion`
- `GET|POST|PUT /api/catalogo/categorias`, más inactivación
- `GET|POST|PUT /api/catalogo/marcas`, más inactivación
- `GET|POST|PUT /api/catalogo/productos`, más activación e inactivación
- `GET|POST|PUT /api/catalogo/productos/{id}/presentaciones`
- `POST|DELETE /api/catalogo/presentaciones/{id}/codigos-barras`
- `GET /api/catalogo/productos/vendibles` y `/comprables` para consumidores
  comerciales, que devuelven solo lo activo y habilitado para esa operación

Administración bajo `CatalogoAdministrar`; consultas bajo `CatalogoConsultar`.
Paginación, filtros y `ProblemDetails` según lo ya establecido por US009.

## Secuencia

1. Escribir `V008` con las siete tablas, sus `CHECK`, índices únicos
   funcionales sobre códigos y SKU normalizados, e índices de búsqueda por
   nombre, categoría, estado y código de barras.
2. Escribir `V009` con el seed de D009: tres tipos y cinco unidades.
3. Registrar ambos scripts como Solution Items y ejecutar el validador.
4. Aplicar la cadena completa contra PostgreSQL y verificar estructura por
   catálogos del motor, no por inspección del archivo.
5. Implementar el módulo `Catalogo` en el backend: entidades, repositorios
   Npgsql parametrizados y servicios de dominio.
6. Implementar el servicio de conversión y validación de cantidades como pieza
   central reutilizable por US012 en adelante.
7. Implementar el ciclo de estado del producto y sus condiciones de activación.
8. Implementar categorías con validación de ciclos y advisory lock.
9. Implementar presentaciones, composición física y códigos de barras.
10. Registrar las políticas `CatalogoAdministrar` y `CatalogoConsultar` y
    ampliar la matriz de pruebas de autorización de US009.
11. Exponer los endpoints con paginación y proyecciones por audiencia.
12. Construir la base de Web Core descrita arriba y luego las pantallas del
    catálogo.
13. Cubrir con pruebas unitarias las conversiones y reglas, y con pruebas de
    integración PostgreSQL la unicidad, la jerarquía y la concurrencia.

## Validación

```powershell
dotnet build .\DistribuidoraMayorista.sln
dotnet test .\DistribuidoraMayorista.sln
.\scripts\validate-database-scripts.ps1
dotnet run --project .\src\Distribuidora.DatabaseMigrator -- validate
dotnet run --project .\src\Distribuidora.DatabaseMigrator -- run
npm run lint --prefix .\src\Distribuidora.Web.Core
npm run build --prefix .\src\Distribuidora.Web.Core
```

Casos obligatorios:

- Conversión gramo a kilogramo y mililitro a litro sin pérdida de precisión.
- Rechazo de conversión entre tipos de medición distintos.
- Pack de 6 con factor 6 y bolsa de 500 g con factor 0,500.
- Cantidad a granel válida con mínimo 0,100 e incremento 0,050 para 0,350, y
  rechazo de 0,370 sin redondeo silencioso.
- Cantidad base entera obligatoria para la dimensión cantidad.
- Rechazo de código, SKU y código de barras duplicados, incluidos los que solo
  difieren en mayúsculas o espacios.
- Rechazo de reasignación de categoría que produce un ciclo, incluida la
  ejecución concurrente de dos reasignaciones que lo formarían juntas.
- Activación rechazada para producto vendible sin modalidad válida y para
  producto a granel sin mínimo ni incremento.
- Producto `UNITARIO_EMPAQUETADO` con unidad base de masa: rechazado.
- Producto `GRANEL` con unidad base de cantidad: rechazado.
- Composición de más de tres niveles: rechazada.
- Inactivación que conserva referencias históricas y excluye de operaciones
  nuevas.
- Cada combinación de rol y política nueva en la matriz de autorización.

## Condiciones de parada

- No hay PostgreSQL accesible: se implementa el plan, pero la DoD queda abierta
  y no se marca ninguna casilla que dependa de ejecución real.
- El esfuerzo de la base de Web Core resulta comparable al del backend: en ese
  caso conviene separar el frontend en una historia propia antes de continuar,
  con acuerdo explícito, en lugar de entregar pantallas a medias.
- Aparece una necesidad de variantes de producto, atributos o kits: quedan
  fuera de alcance y requieren una historia nueva.
- Se pide convertir entre masa y volumen por densidad: fuera de alcance.

## Resultado esperado

El catálogo queda disponible como contrato maestro para inventario, compras,
precios, pedidos, producción y trazabilidad, con conversiones exactas,
unicidad normalizada, ciclo de estado verificado y administración desde Web
Core.

## Estado de implementación

- [x] `V008` escrito con las siete tablas, sus `CHECK` y sus índices.
- [x] `V009` escrito con el seed de tres tipos y cinco unidades.
- [x] Ambos registrados como Solution Items; el validador estructural reporta
  ocho scripts y ocho ítems, y `migrator validate` acepta el catálogo.
- [x] Cadena aplicada contra PostgreSQL 17.10 en Docker: ocho scripts aplicados
  sobre base vacía, segunda ejecución idempotente y journal validado.
- [x] Estructura verificada por catálogos del motor: once tablas, veinticinco
  índices y el seed de tres tipos con cinco unidades.
- [x] Diecisiete reglas de rechazo comprobadas contra el motor: unicidad
  normalizada de códigos, SKU y códigos de barras; producto activo sin
  capacidades; granel sin mínimo; factor cero; presentación base con factor
  distinto de uno; segunda base por producto; nivel fuera de dominio;
  autorreferencias; segunda unidad de referencia por tipo; decimales fuera de
  rango; y `RESTRICT` sobre categoría y unidad referenciadas.
- [x] Aritmética decimal exacta: 500 g igual a 0,500 kg, 1500 ml igual a
  1,500 L, dos packs igual a 12 unidades y mínimo más cinco incrementos igual
  a 0,350.
- [x] Módulo `Catalogo` con conversión, validación y ciclo de estado.
- [x] Categorías sin ciclos, con advisory lock transaccional en la reasignación
  de padre.
- [x] Presentaciones, composición física y códigos de barras.
- [x] Políticas `CatalogoAdministrar` y `CatalogoConsultar` registradas; la
  matriz de autorización pasó de 30 a 42 combinaciones.
- [x] Endpoints paginados y proyección comercial en `/vendibles` y `/comprables`.
- [x] Pruebas unitarias e integración PostgreSQL de las reglas críticas:
  135 pruebas del backend, 14 de ellas contra el motor.
- [x] Serialización de la reasignación de padre demostrada: la prueba retiene el
  advisory lock y comprueba que la operación queda detenida hasta liberarlo.
- [x] `PUT` de presentaciones para corregir nombre y habilitaciones. Cantidad,
  unidad, factor, nivel y condición de base siguen siendo inmutables.
- [x] Un producto activo no puede quedar sin configuración válida: deshabilitar
  o inactivar su última modalidad se rechaza.
- [x] Base de Web Core: `react-router-dom`, layout autenticado con navegación,
  cliente de catálogo sobre `authenticatedRequest` que traduce `ProblemDetails`,
  y componentes de tabla, paginación, formulario y confirmación.
- [x] Pantallas de categorías con jerarquía, marcas, productos y detalle de
  producto con presentaciones, composición y códigos de barras.
- [x] Vista previa de conversión antes de confirmar una presentación.
- [x] La interfaz oculta las acciones de administración a los perfiles de solo
  consulta; la autorización real la sigue aplicando el servidor.
- [x] `npm run lint` y `npm run build` sin errores.
- [x] Contrato HTTP verificado con usuarios reales: `DIRECTIVO` recibe 403 al
  escribir y 200 al consultar, duplicados 409, activación incompleta 422 y
  petición sin token 401.

Las pruebas de integración leen `DISTRIBUIDORA_TEST_CONNECTION`. Sin esa
variable no afirman nada, según la estrategia de pruebas del README de planes.

Nota sobre la prueba de concurrencia: lanzar dos reasignaciones simultáneas con
`Task.WhenAll` **no** sirve como prueba. Se verificó quitando el advisory lock
del repositorio y la prueba siguió pasando en ocho corridas seguidas, porque la
ventana entre la verificación de ciclo y el `UPDATE` es demasiado corta para que
se solapen. La prueba que sí tiene filo toma el mismo advisory lock desde fuera
y comprueba que la reasignación se detiene: sin el lock falla de inmediato.
Ambas quedan, la concurrente como comprobación barata de que no se forma ciclo.
