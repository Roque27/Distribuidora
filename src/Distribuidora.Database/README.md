# Database scripts

Esta carpeta es una carpeta de solucion dentro de `DistribuidoraMayorista.sln`.
No es un proyecto compilable y no contiene un archivo `.csproj`.

Contiene unicamente la estructura del esquema. Los datos de prueba y las
utilidades del desarrollador viven en `src/Distribuidora.Database.Dev` y no se
aplican con el migrador ni se registran en `schema_versions`.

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
- `V005__extend_schema_versions.sql`
- `V006__create_identity_lookup_indexes.sql`
- `V007__create_user_sessions.sql`
- `V008__create_catalogo_productos.sql`
- `V009__seed_tipos_medicion_unidades.sql`
- `V010__create_inventario.sql`
- `V011__seed_motivos_ajuste.sql`

`V009` siembra tipos de medicion y unidades. Es dato de referencia del sistema,
no dato comercial ni de prueba, por eso pertenece a la cadena versionada y no a
`Distribuidora.Database.Dev`.

## El hueco de V004

`V004__seed_default_usuarios.sql` sembraba usuarios de prueba. Se movio a
`src/Distribuidora.Database.Dev/D001__seed_usuarios_desarrollo.sql` para que la
cadena versionada contenga solo estructura y ningun despliegue cree cuentas
conocidas.

El numero 004 queda vacante y no se reutiliza. El migrador ordena por version y
no exige numeracion contigua, por lo que el hueco no afecta la ejecucion.

Una base de desarrollo donde V004 ya se habia aplicado conserva la fila en
`schema_versions`. El migrador falla con `schema_versions registra un script
ausente del catalogo` hasta eliminarla:

```sql
DELETE FROM schema_versions
WHERE script_name = 'V004__seed_default_usuarios.sql';
```

Esa fila solo registra la aplicacion del seed. Borrarla no elimina los usuarios
ya creados, y el script de desarrollo puede volver a ejecutarse cuando se
necesiten.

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