# Arquitectura de Distribuidora

> Documento vivo. Ultima revision: 2026-07-28.

## Proposito

Distribuidora es una plataforma para gestionar la distribucion de productos de
consumo masivo. El repositorio plantea una API central, una base de datos
PostgreSQL y tres clientes orientados a audiencias diferentes.

Este documento distingue entre la arquitectura proyectada y el comportamiento
que ya esta implementado. Las responsabilidades que aun no estan respaldadas
por codigo se identifican como propuestas o inferencias.

## Vista general

```mermaid
flowchart LR
    Core[Web Core<br/>Operacion interna] --> API[ASP.NET Core API]
    B2B[Web B2B<br/>Clientes comerciales] --> API
    Mobile[Mobile PWA<br/>Operacion en campo] --> API

    API --> Identity[Identidad y acceso]
    API --> Sales[Clientes, catalogo y pedidos]
    API --> Logistics[Stock, reparto y entregas]
    API --> DB[(PostgreSQL)]

    classDef implemented fill:#d8f3dc,stroke:#287a3c,color:#16351f
    classDef scaffold fill:#fff3bf,stroke:#b08900,color:#493b00
    classDef proposed fill:#e9ecef,stroke:#687078,color:#292d32,stroke-dasharray: 5 5

    class API,DB scaffold
    class Core,B2B,Mobile scaffold
    class Identity,Sales,Logistics proposed
```

La separacion por clientes es coherente con el dominio:

- **Web Core:** administracion, operacion interna, direccion e indicadores.
- **Web B2B:** clientes comerciales y preventistas externos aprobados.
- **Mobile PWA:** vendedores de calle y repartidores.
- **Backend:** API comun en ASP.NET Core sobre .NET 9.
- **Database:** PostgreSQL mediante scripts SQL versionados.

La asignacion funcional de Mobile es una inferencia basada en los roles. Debe
confirmarse antes de convertirla en un contrato de producto.

## Estado verificado

```mermaid
flowchart TD
    Repo[Repositorio actual]
    Repo --> Backend[Backend]
    Repo --> Database[Base de datos]
    Repo --> Frontends[Clientes React]

    Backend --> B1[Compila en .NET 9]
    Backend --> B2[OpenAPI en desarrollo]
    Backend --> B3[Identidad JWT y autorizacion por roles]
    Backend --> B4[Sesiones renovables con cookies seguras]

    Database --> D1[Roles y usuarios]
    Database --> D2[Migraciones versionadas V001-V007]
    Database --> D3[Ejecutor y pruebas de migracion]
    Database --> D4[Sin entidades comerciales]

    Frontends --> F1[B2B: sesion comercial]
    Frontends --> F2[Core: sesion interna]
    Frontends --> F3[Mobile: sesion de campo y PWA]

    classDef ready fill:#d8f3dc,stroke:#287a3c,color:#16351f
    classDef partial fill:#fff3bf,stroke:#b08900,color:#493b00
    classDef missing fill:#ffe3e3,stroke:#c92a2a,color:#5f1515

    class B1,B2,B3,B4,D1,D2,D3 ready
    class F1,F2,F3 partial
    class D4 missing
```

Al 2026-07-28 se verifico lo siguiente:

- La solucion .NET compila y sus pruebas backend y de migraciones pasan.
- El backend implementa autenticacion JWT breve, politica de autorizacion por
  defecto y politicas centralizadas por rol.
- `POST /api/auth/login`, `/refresh`, `/logout` y `/logout-all` manejan sesiones
  renovables con refresh tokens opacos rotativos; PostgreSQL conserva solo sus
  hashes SHA-256.
- V007 agrega la tabla `sesiones_usuario`, y un `BackgroundService` elimina
  registros retenidos mediante un advisory lock transaccional.
- CORS usa una allowlist exacta. Los endpoints basados en cookie validan
  `Origin`; los valores de origen por ambiente siguen sin definirse.
- La cadena de conexion y la configuracion activa del pepper permanecen vacias.
- Los tres clientes usan login, refresh coordinado y logout con cookies
  `HttpOnly`; el access token se conserva solo en memoria.
- La aplicacion de V007, la concurrencia real de PostgreSQL y la navegacion
  autenticada de los clientes siguen sin comprobarse en infraestructura.

## Modelo de acceso inicial

Los scripts de base de datos definen estos perfiles:

| Rol | Responsabilidad prevista |
| --- | --- |
| `ADMINISTRADOR` | Configuracion y acceso tecnico total |
| `DIRECTIVO` | Reportes, indicadores y supervision |
| `ADMINISTRACION` | Operacion administrativa y backoffice |
| `VENDEDOR` | Atencion comercial y toma de pedidos |
| `REPARTIDOR` | Entrega y seguimiento de repartos |
| `CLIENTE` | Consulta y compra |

US015 aprueba un septimo rol proyectado, aun no presente en V003:

| Rol | Responsabilidad prevista |
| --- | --- |
| `PREVENTISTA` | Representante externo que toma pedidos por Web B2B para una cartera aprobada |

`PREVENTISTA` debe incorporarse mediante una migracion y seed incremental; no
se modifican scripts aplicados. El vendedor pertenece a la distribuidora y usa
la PWA. El preventista representa comercios externos y no obtiene funciones
internas.

Este modelo define tres experiencias principales: gestion interna, compra y
toma de pedidos, y preparacion, reparto y seguimiento de entregas.

## Modelo operativo aprobado

Las historias US011-US019 establecen las siguientes decisiones de producto:

- Cada instalacion administra una empresa con multiples sucursales y depositos.
- Catalogo, marcas, clientes y proveedores son globales para la empresa.
- Los importes de una lista de precios son globales; una sucursal puede
  sobrescribirlos y puede excluir productos de su surtido.
- Cada pedido, orden de compra y orden de produccion pertenece a una sucursal.
- Los documentos usan numeracion global de empresa y admiten huecos.
- Los usuarios internos tienen una o mas sucursales asignadas.
- Un cliente comercial posee sucursal principal y puede ser habilitado en otras.
- Un pedido nunca mezcla clientes ni sucursales.
- Las transferencias entre sucursales quedan fuera del MVP.
- La instalacion utiliza una moneda configurable, dos decimales y redondeo al par.

Las decisiones que atraviesan varias historias estan en
`decisiones-transversales.md`: tipos numericos, alcance de sucursal, resolucion
de precios, surtido, idempotencia, numeracion de documentos y avisos.

## Capacidades de dominio pendientes

La base actual solo modela identidad basica. Para sostener el negocio faltan,
como minimo, las siguientes capacidades:

- Empresa, sucursales, productos, categorias, marcas y unidades de medida.
- Clientes comerciales, contactos y domicilios.
- Listas de precios, descuentos y condiciones comerciales.
- Depositos, existencias y movimientos de inventario.
- Pedidos y detalle de pedidos.
- Preparacion, rutas, repartos y entregas.
- Cobranzas, cuentas corrientes y medios de pago.
- Indicadores operativos y comerciales.
- Recetas, produccion, lotes y vencimientos.

Estas capacidades son un mapa inicial, no un esquema de datos aprobado. Deben
priorizarse a partir de los flujos reales del negocio.

## Riesgos actuales

### Seguridad

- Los scripts versionados ya no contienen credenciales: el seed de usuarios de
  prueba se movio a `src/Distribuidora.Database.Dev`, fuera de la cadena de
  migraciones. Ese script conserva por decision del equipo los passwords de
  prueba, sus hashes y el pepper con que se generaron. Esas credenciales deben
  considerarse conocidas y limitarse a bases locales de desarrollo; un ambiente
  compartido necesita usuarios generados con salt aleatorio y pepper propio.
- Los secretos deben llegar por variables de entorno, secretos locales o un
  gestor de secretos.
- La aplicacion no debe conectarse con el usuario administrador de PostgreSQL;
  necesita una cuenta con privilegios minimos.
- Los refresh tokens no se persisten en texto plano. En produccion se entregan
  solo en una cookie `__Host-` con `HttpOnly`, `Secure`, `Path=/` y
  `SameSite=Strict`.
- El despliegue cross-site requiere una decision explicita: `SameSite=None;
  Secure` junto con antiforgery. No esta habilitado automaticamente.

### Migraciones

- El ejecutor de migraciones registra orden, checksums y resultados de los
  scripts versionados.
- La cadena versionada contiene solo estructura. El seed de desarrollo salio de
  V004 y dejo de recrear defensivamente estructuras de V003: ahora verifica sus
  requisitos previos y falla si faltan. El numero 004 queda vacante; el migrador
  ordena por version y no exige numeracion contigua.
- Una base donde V004 ya se habia aplicado necesita eliminar esa fila de
  `schema_versions` antes de volver a ejecutar el migrador.
- Debe adoptarse un unico mecanismo de migraciones, por ejemplo DbUp, Flyway,
  FluentMigrator o migraciones de EF Core, segun la estrategia de persistencia.

### Entrega y mantenibilidad

- Los tres clientes duplican configuracion de React, Vite y ESLint.
- No hay contrato API compartido ni generacion de cliente a partir de OpenAPI.
- No hay pruebas ni pipeline que validen backend y clientes en conjunto.
- El README raiz no documenta requisitos, instalacion ni ejecucion.

## Direccion recomendada

Para esta etapa se recomienda un **monolito modular**, evitando separar
servicios antes de que existan limites de dominio y necesidades operativas que
lo justifiquen.

Modulos iniciales del backend:

1. Identidad y acceso.
2. Empresa, sucursales, productos y categorias.
3. Clientes, carteras y domicilios.
4. Precios y condiciones comerciales por sucursal.
5. Compras y recepciones.
6. Pedidos.
7. Inventario y composicion fisica.
8. Produccion, lotes y trazabilidad.
9. Repartos y entregas.
10. Cobranzas y reportes, en una etapa posterior.

Cada modulo debe encapsular sus reglas y exponerlas mediante la API comun. Los
tres clientes consumen esa API, pero cada uno presenta flujos adecuados a su
audiencia.

## Primer incremento vertical

El siguiente incremento deberia demostrar un flujo de punta a punta en lugar
de agregar mas proyectos o capas:

1. Rotar y externalizar secretos.
2. Preparar PostgreSQL y un ejecutor de migraciones reproducible.
3. Implementar inicio de sesion, emision de tokens y autorizacion por roles.
4. Modelar empresa, sucursal, cliente, producto, lista de precios, pedido y detalle de pedido.
5. Permitir crear o consultar un pedido desde B2B.
6. Permitir revisar su estado desde Web Core.
7. Cubrir el flujo con pruebas de integracion del backend y pruebas minimas de
   los clientes involucrados.
8. Documentar la instalacion y ejecucion en el README raiz.

## Decisiones pendientes

Antes de ampliar la implementacion se deben resolver estas preguntas:

- Que operaciones de Mobile necesitan funcionar sin conexion y como se resuelven conflictos.
- Como se descomponen impuestos, descuentos y promociones al facturar; las listas actuales guardan precios finales.
- Como se gestionan devoluciones, entregas parciales y cobranzas.
- Como se gestionan rutas, vehiculos, entrega y prueba de recepcion.
- Como se controlan envases retornables cuando una distribuidora los necesite.

## Fuentes del repositorio

- `src/Distribuidora.Backend/Program.cs`
- `src/Distribuidora.Backend/appsettings.json`
- `src/Distribuidora.Backend/Controllers/WeatherForecastController.cs`
- `src/Distribuidora.Database/V001__create_schema_versions.sql`
- `src/Distribuidora.Database/V002__create_admin_user.sql`
- `src/Distribuidora.Database/V003__create_roles_and_usuarios.sql`
- `src/Distribuidora.Database.Dev/D001__seed_usuarios_desarrollo.sql`
- `src/Distribuidora.Database/V007__create_user_sessions.sql`
- `src/Distribuidora.Backend/Controllers/AuthController.cs`
- `src/Distribuidora.Backend/Identity/Sessions/`
- `src/Distribuidora.Mobile/src/App.jsx`
- `src/Distribuidora.Web.B2B/src/App.jsx`
- `src/Distribuidora.Web.Core/src/App.jsx`

## Mantenimiento de este documento

Actualizar este archivo cuando cambie alguna de estas areas:

- Limites y responsabilidades de los clientes.
- Modulos o contratos principales del backend.
- Modelo de seguridad y roles.
- Persistencia y estrategia de migraciones.
- Flujos centrales del negocio.
- Estado de implementacion de una capacidad descrita aqui.