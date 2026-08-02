# Distribuidora

## Sistema de Distribución de Productos de Consumo Masivo

Este repositorio reúne el ecosistema de proyectos y componentes orientados a digitalizar y gestionar las operaciones de una distribuidora de productos de consumo masivo.

La solución está pensada para centralizar procesos como:

- Gestión de productos y categorías.
- Control de inventario y existencias.
- Administración de clientes y proveedores.
- Registro y seguimiento de ventas y pedidos.
- Organización de las operaciones comerciales y de distribución.

El objetivo es optimizar los procesos internos, facilitar el acceso a la información y proporcionar una base escalable para la evolución de las distintas aplicaciones que conforman el sistema.

## Vista general del ecosistema

El siguiente diagrama muestra cómo se relacionan las principales áreas funcionales del sistema:

```mermaid
flowchart LR
    U[Usuarios del sistema] --> UI[Aplicaciones / Interfaces]

    UI --> AUTH[Autenticación y autorización]
    UI --> SALES[Módulo de ventas y pedidos]
    UI --> INV[Módulo de inventario]
    UI --> CATALOG[Catálogo de productos]
    UI --> CRM[Clientes y proveedores]

    SALES --> CORE[Servicios centrales del negocio]
    INV --> CORE
    CATALOG --> CORE
    CRM --> CORE
    AUTH --> CORE

    CORE --> DB[(Base de datos)]
    CORE --> REPORTS[Reportes y métricas]
    CORE --> NOTIFY[Notificaciones]

    SALES --> DELIVERY[Distribución y entregas]
    INV --> DELIVERY
```

## Interacción entre los módulos

```mermaid
sequenceDiagram
    actor V as Vendedor
    participant APP as Aplicación
    participant AUTH as Autenticación
    participant API as Servicios del negocio
    participant INV as Inventario
    participant DB as Base de datos
    participant REP as Reportes

    V->>APP: Inicia sesión
    APP->>AUTH: Validar credenciales
    AUTH-->>APP: Acceso autorizado

    V->>APP: Registra un pedido
    APP->>API: Enviar pedido
    API->>INV: Consultar disponibilidad
    INV->>DB: Leer existencias
    DB-->>INV: Stock disponible
    INV-->>API: Confirmar disponibilidad
    API->>DB: Guardar pedido y actualizar stock
    API-->>APP: Pedido confirmado
    APP-->>V: Mostrar resultado

    API->>REP: Publicar datos de operación
    REP-->>APP: Actualizar indicadores
```

## Flujo operativo principal

```mermaid
flowchart TD
    A[Alta de productos] --> B[Configuración de precios y categorías]
    B --> C[Ingreso de mercadería]
    C --> D[Actualización del inventario]
    D --> E[Registro de clientes y proveedores]
    E --> F[Creación de pedido]
    F --> G{¿Hay stock disponible?}
    G -- Sí --> H[Confirmar venta]
    H --> I[Descontar existencias]
    I --> J[Preparar distribución]
    J --> K[Entregar pedido]
    K --> L[Generar reportes]
    G -- No --> M[Informar faltante o gestionar reposición]
    M --> C
```

> **Nota:** Los diagramas representan la arquitectura funcional prevista del ecosistema. A medida que se incorporen los distintos proyectos y servicios al repositorio, podrán ajustarse para reflejar con precisión sus nombres, tecnologías e integraciones reales.

## Áreas principales

| Área | Responsabilidad |
| --- | --- |
| **Autenticación** | Gestionar usuarios, roles y permisos. |
| **Catálogo** | Administrar productos, categorías, precios y presentaciones. |
| **Ventas** | Registrar pedidos, ventas y estados de operación. |
| **Inventario** | Controlar existencias, movimientos y reposición. |
| **Clientes y proveedores** | Centralizar la información comercial y de contacto. |
| **Distribución** | Coordinar preparación, despacho y entrega de pedidos. |
| **Reportes** | Transformar los datos operativos en indicadores para la toma de decisiones. |

## Objetivos del ecosistema

- Centralizar la información de la distribuidora.
- Reducir tareas manuales y duplicación de datos.
- Mejorar el control de inventario y ventas.
- Facilitar el seguimiento de pedidos y entregas.
- Proporcionar una base modular y escalable para futuras aplicaciones.

Sistema de distribucion de productos de consumo masivo.

## Requisitos

- .NET SDK 9.
- Node.js 24 LTS o compatible con Vite 8.
- npm 10 o compatible.
- PostgreSQL 17 para ejecutar el backend y el migrador de base de datos.

### PostgreSQL local con Docker

```powershell
docker volume create distribuidora-db-data
docker run -d --name distribuidora-db --restart unless-stopped `
  -e POSTGRES_PASSWORD=<password-local> -e POSTGRES_DB=distribuidora `
  -v distribuidora-db-data:/var/lib/postgresql/data `
  -p 5433:5432 postgres:17-alpine
```

Se publica en el puerto **5433** y no en el 5432 para no chocar con una
instalacion nativa de PostgreSQL, que suele ocupar el puerto estandar. Si el
5432 esta tomado y se publica ahi de todos modos, las conexiones a `localhost`
van al servidor nativo sin ningun aviso: el sintoma es un error de
autenticacion que no aparece en el log del contenedor.

## Estructura

- `src/Distribuidora.Backend`: API ASP.NET Core.
- `src/Distribuidora.Database`: scripts SQL versionados de estructura.
- `src/Distribuidora.Database.Dev`: scripts SQL solo para desarrollo local.
- `src/Distribuidora.DatabaseMigrator`: CLI para validar, consultar y aplicar
	migraciones PostgreSQL.
- `src/Distribuidora.Web.Core`: interfaz para operaciones internas, puerto 3000.
- `src/Distribuidora.Web.B2B`: portal comercial, puerto 3001.
- `src/Distribuidora.Mobile`: PWA, puerto 3002.

## Restaurar dependencias

Ejecutar desde PowerShell en la raiz del repositorio:

```powershell
Push-Location .\src\Distribuidora.Web.Core; npm ci; Pop-Location
Push-Location .\src\Distribuidora.Web.B2B; npm ci; Pop-Location
Push-Location .\src\Distribuidora.Mobile; npm ci; Pop-Location
```

## Compilar y validar

```powershell
dotnet build .\DistribuidoraMayorista.sln
Push-Location .\src\Distribuidora.Web.Core; npm run lint; npm run build; Pop-Location
Push-Location .\src\Distribuidora.Web.B2B; npm run lint; npm run build; Pop-Location
Push-Location .\src\Distribuidora.Mobile; npm run lint; npm run build; Pop-Location
```

## Ejecutar en desarrollo

```powershell
dotnet run --project .\src\Distribuidora.Backend
Push-Location .\src\Distribuidora.Web.Core; npm run dev; Pop-Location
Push-Location .\src\Distribuidora.Web.B2B; npm run dev; Pop-Location
Push-Location .\src\Distribuidora.Mobile; npm run dev; Pop-Location
```

Los clientes se ejecutan en terminales separadas. El backend usa los puertos
definidos en `Properties/launchSettings.json`; OpenAPI se publica en desarrollo.
Las URLs locales de los tres clientes responden en `http://localhost:3000`,
`http://localhost:3001` y `http://localhost:3002`.

Para probar la PWA generada:

```powershell
Push-Location .\src\Distribuidora.Mobile; npm run build; npm run preview; Pop-Location
```

## Backend y PostgreSQL

El backend valida `ConnectionStrings:DefaultConnection` y la configuracion de
hashing al iniciar. Los valores locales se cargan con User Secrets o variables
de entorno; no se guardan en los archivos `appsettings*.json`.

Inicializar User Secrets una sola vez:

```powershell
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "<cadena-local>" --project .\src\Distribuidora.Backend
dotnet user-secrets set "Authentication:PasswordHashing:Pepper" "<pepper-local>" --project .\src\Distribuidora.Backend
dotnet user-secrets set "Authentication:Jwt:Issuer" "<issuer-local>" --project .\src\Distribuidora.Backend
dotnet user-secrets set "Authentication:Jwt:Audience" "<audience-local>" --project .\src\Distribuidora.Backend
dotnet user-secrets set "Authentication:Jwt:SigningKey" "<clave-local-de-32-bytes-o-mas>" --project .\src\Distribuidora.Backend
```

Variables equivalentes:

```text
ConnectionStrings__DefaultConnection=<cadena-local>
Authentication__PasswordHashing__Pepper=<pepper-local>
Authentication__Jwt__Issuer=<issuer-local>
Authentication__Jwt__Audience=<audience-local>
Authentication__Jwt__SigningKey=<clave-local-de-32-bytes-o-mas>
```

Los endpoints operativos son `/health/live` y `/health/ready`. El primero no
requiere PostgreSQL; el segundo ejecuta una consulta `SELECT 1`. El login se
expone en `POST /api/auth/login` y devuelve un access token Bearer de 15 minutos
por defecto.

Los clientes usan `VITE_API_BASE_URL` para la URL pública de la API; el valor
local incluido es `http://localhost:5041`, que coincide con el perfil HTTP del
backend. El access token vive solo en memoria. Login, refresh y logout incluyen
credenciales para que el navegador maneje la cookie `HttpOnly` de refresh.

## Migraciones PostgreSQL

El proyecto `Distribuidora.DatabaseMigrator` es el unico proceso autorizado
para aplicar los scripts de `src/Distribuidora.Database`. La API no ejecuta
migraciones durante su inicio.

El migrador obtiene `ConnectionStrings:DefaultConnection` desde User Secrets o
variables de entorno. Para desarrollo local:

```powershell
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "<cadena-local>" --project .\src\Distribuidora.DatabaseMigrator
$env:DOTNET_ENVIRONMENT = "Development"
```

`DOTNET_ENVIRONMENT` es obligatorio para que el migrador lea los User Secrets.
A diferencia del backend, que recibe `ASPNETCORE_ENVIRONMENT=Development` desde
`launchSettings.json`, el CLI arranca en `Production` de forma predeterminada y
en ese entorno el proveedor de User Secrets no se registra. Sin esa variable el
comando falla con `Falta la configuracion requerida
ConnectionStrings:DefaultConnection` aunque el secreto exista.

Tambien puede usarse una variable temporal de PowerShell:

```powershell
$env:ConnectionStrings__DefaultConnection = "<cadena-local>"
dotnet run --project .\src\Distribuidora.DatabaseMigrator -- validate
dotnet run --project .\src\Distribuidora.DatabaseMigrator -- status
dotnet run --project .\src\Distribuidora.DatabaseMigrator -- run
Remove-Item Env:ConnectionStrings__DefaultConnection
```

`run` es el comando predeterminado y aplica las versiones pendientes en orden
numerico. `status` no modifica la base. `validate` comprueba nombres, orden y
checksums locales y, si hay conexion configurada, valida los checksums del
journal. El migrador usa un bloqueo advisory de PostgreSQL para evitar dos
ejecuciones concurrentes.

## Datos de desarrollo

`src/Distribuidora.Database` contiene solo estructura. Los datos de prueba
estan en `src/Distribuidora.Database.Dev`, se ejecutan con `psql` despues de
aplicar las migraciones y no se registran en `schema_versions`:

```powershell
$env:PGPASSWORD = "<password-local>"
psql -h localhost -p 5432 -U <usuario-local> -d <base-local> `
     -v ON_ERROR_STOP=1 `
     -f .\src\Distribuidora.Database.Dev\D001__seed_usuarios_desarrollo.sql
Remove-Item Env:PGPASSWORD
```

`D001` crea seis usuarios de prueba, uno por rol, con passwords conocidos y
publicados en el propio script. Es exclusivamente para bases locales; no debe
ejecutarse en QA ni en produccion. El detalle esta en
`src/Distribuidora.Database.Dev/README.md`.
