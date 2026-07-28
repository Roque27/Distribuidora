# Distribuidora

Sistema de distribucion de productos de consumo masivo.

## Requisitos

- .NET SDK 9.
- Node.js 24 LTS o compatible con Vite 8.
- npm 10 o compatible.
- PostgreSQL es necesario para ejecutar el backend y el migrador de base de
  datos.

## Estructura

- `src/Distribuidora.Backend`: API ASP.NET Core.
- `src/Distribuidora.Database`: scripts SQL versionados.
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
```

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
