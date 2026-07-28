# Database scripts

Esta carpeta es una carpeta de solucion dentro de `DistribuidoraMayorista.sln`.
No es un proyecto compilable y no contiene un archivo `.csproj`.

## Convencion de nombres

Cada cambio de esquema se agrega como un nuevo script con el formato:

```text
VNNN__descripcion_en_minusculas.sql
```

El numero identifica el orden de ejecucion y la descripcion solo puede usar
letras minusculas, numeros y guiones bajos. Los scripts existentes son
inmutables una vez aplicados; un cambio posterior requiere un nuevo numero de
version.

## Ejecucion

Desde US007, los scripts se aplican mediante
`src/Distribuidora.DatabaseMigrator`. La API no ejecuta migraciones durante su
inicio y ya no se debe registrar manualmente cada script.

```powershell
$env:ConnectionStrings__DefaultConnection = "<cadena-local>"
dotnet run --project .\src\Distribuidora.DatabaseMigrator -- validate
dotnet run --project .\src\Distribuidora.DatabaseMigrator -- status
dotnet run --project .\src\Distribuidora.DatabaseMigrator -- run
Remove-Item Env:ConnectionStrings__DefaultConnection
```

El comando `run` mantiene el orden numerico, registra el nombre y los
metadatos disponibles en `schema_versions`, y evita ejecuciones concurrentes.
`status` es de solo lectura. `validate` falla si encuentra nombres invalidos,
versiones duplicadas o un checksum divergente.

La validacion estructural se ejecuta desde la raiz del repositorio:

```powershell
.\scripts\validate-database-scripts.ps1
```

La idempotencia y la ejecucion contra PostgreSQL requieren pruebas de base de
datos y no quedan demostradas por este validador.

## Inventario actual

- `V001__create_schema_versions.sql`
- `V002__create_admin_user.sql`
- `V003__create_roles_and_usuarios.sql`
- `V004__seed_default_usuarios.sql`
- `V005__extend_schema_versions.sql`
- `V006__create_identity_lookup_indexes.sql`
- `V007__create_user_sessions.sql`

Las credenciales, hashes y secretos presentes en scripts historicos se
sanean en US005; este inventario no los modifica.

## Aprovisionamiento seguro de V002

`V002__create_admin_user.sql` crea el rol `admin` como `NOLOGIN` y no contiene
ninguna contraseña. Luego de ejecutar el script en el servidor, un operador
autorizado debe habilitar el acceso desde una sesión segura y establecer la
contraseña sin escribirla en un archivo versionado:

```sql
ALTER ROLE admin LOGIN;
```

En `psql`, ejecutar después `\\password admin` para introducir la contraseña
de forma interactiva. La cuenta debe usar una contraseña administrada por el
servidor y no una credencial incluida en una migración.