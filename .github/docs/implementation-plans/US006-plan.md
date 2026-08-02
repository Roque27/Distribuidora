# Plan de implementación US006

Historia: `../user-stories/US006.md`

## Estado

Implementado para el backend local. La solución restaura, compila y ejecuta
cuatro pruebas automatizadas. También se verificaron `/health/live` con HTTP
200 y `/health/ready` con HTTP 503 usando una configuración temporal cuando
PostgreSQL no está disponible.

Queda pendiente probar readiness saludable contra una instancia PostgreSQL
real y confirmar una cuenta de aplicación con privilegios mínimos. El seed de
usuarios salió de la cadena versionada hacia `src/Distribuidora.Database.Dev`;
sus credenciales siguen publicadas por decisión de alcance de US005.

## Objetivo

Registrar conectividad PostgreSQL segura en la API y exponer health checks de
liveness y readiness sin incorporar persistencia de dominio.

## Precondiciones

- Para el backend, `appsettings*.json` no contiene valores utilizables de
  conexión ni pepper; el seed de desarrollo sí conserva los suyos por decisión
  de alcance de US005.
- La cuenta de aplicación con privilegios mínimos se confirmará al ejecutar la
  integración PostgreSQL real.
- Docker o una instancia PostgreSQL de pruebas estará disponible para cerrar la
  validación de readiness saludable.

## Decisiones

- Usar el paquete `Npgsql` y un `NpgsqlDataSource` singleton.
- Crear `DatabaseOptions` y `PasswordHashingOptions` con validación al inicio.
- Validar formato de cadena construyendo `NpgsqlConnectionStringBuilder`, sin
  abrir la conexión durante el arranque.
- Usar health checks etiquetados: `live` sin dependencias y `ready` con una
  consulta PostgreSQL.
- Respuestas de health check sin detalles sensibles.
- Crear `tests/Distribuidora.Backend.Tests` con xUnit. Las pruebas PostgreSQL
  usarán Testcontainers si Docker está disponible.

## Archivos previstos

- `src/Distribuidora.Backend/Distribuidora.Backend.csproj`
- `src/Distribuidora.Backend/Program.cs`
- `src/Distribuidora.Backend/Configuration/DatabaseOptions.cs`
- `src/Distribuidora.Backend/Configuration/PasswordHashingOptions.cs`
- `src/Distribuidora.Backend/Extensions/ServiceCollectionExtensions.cs`
- `src/Distribuidora.Backend/appsettings.json`
- `src/Distribuidora.Backend/appsettings.Development.json`
- `src/Distribuidora.Backend/Properties/launchSettings.json`, solo si hace falta
  documentar variables no sensibles.
- `tests/Distribuidora.Backend.Tests/Distribuidora.Backend.Tests.csproj`
- Pruebas de configuración, DI y health checks.
- `README.md`

Los nombres de carpetas pueden adaptarse a una convención existente descubierta
al implementar, pero las responsabilidades deben permanecer separadas.

## Secuencia

1. [x] Inicializar User Secrets en el proyecto backend y mantener su identificador
   en el `.csproj`; no cargar valores por código.
2. [x] Agregar Npgsql y el paquete de health checks PostgreSQL compatible con .NET 9,
   verificando versiones antes de instalar.
3. [x] Implementar opciones tipadas con validación de valores obligatorios,
   iteraciones positivas y formato de cadena.
4. [x] Registrar `NpgsqlDataSource` una sola vez desde la cadena validada.
5. [x] Configurar health checks con tags y mapear:
   - `/health/live` filtrando `live`.
   - `/health/ready` filtrando `ready`.
6. [x] Eliminar secretos y placeholders que parezcan utilizables de appsettings;
   conservar claves vacías o estructura no sensible.
7. [x] Crear `public partial class Program` o una fábrica equivalente para permitir
   pruebas de integración sin alterar el comportamiento productivo.
8. [x] Agregar pruebas de configuración ausente/inválida, resolución del data source
  y liveness sin PostgreSQL. La prueba de readiness saludable queda pendiente.
9. [x] Documentar comandos de User Secrets y variables de entorno usando únicamente
   placeholders.

## Validación

```powershell
dotnet restore .\DistribuidoraMayorista.sln
dotnet build .\DistribuidoraMayorista.sln --no-restore
dotnet test .\DistribuidoraMayorista.sln --no-build
dotnet user-secrets list --project .\src\Distribuidora.Backend
```

En integración:

- `/health/live` devuelve 200 sin PostgreSQL.
- `/health/ready` devuelve 503 sin PostgreSQL y 200 con PostgreSQL 17.10
  accesible, verificado el 2026-07-31.
- Resolver `NpgsqlDataSource` dos veces devuelve la misma instancia.
- Los errores de configuración nombran la clave pero no su valor.

## Condiciones de parada

- La cuenta disponible es un superusuario y no puede crearse otra.
- El paquete de health checks elegido no soporta las versiones de Npgsql/.NET.
- Docker no está disponible y no se suministra PostgreSQL de pruebas; en ese
  caso se implementan pruebas unitarias, pero la DoD de integración queda abierta.

## Resultado esperado

La API valida configuración segura, comparte un pool Npgsql administrado por DI
y expone señales operativas comprobadas sin ejecutar migraciones.