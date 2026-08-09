# Database scripts de desarrollo

Carpeta de solucion dentro de `DistribuidoraMayorista.sln`. No es un proyecto
compilable y no contiene un archivo `.csproj`.

Contiene scripts SQL que **solo** se ejecutan en una base de datos local de
desarrollo: datos de prueba, seeds, resets y utilidades del desarrollador.

## Por que esta separada de `Distribuidora.Database`

| | `Distribuidora.Database` | `Distribuidora.Database.Dev` |
| --- | --- | --- |
| Contenido | Estructura del esquema | Datos de prueba y utilidades |
| Ambientes | DEV, QA, PROD | Solo DEV local |
| Ejecucion | `Distribuidora.DatabaseMigrator` | `psql` manual |
| Journal | Registra en `schema_versions` | No registra nada |
| Repeticion | Una sola vez por ambiente | Las veces que haga falta |
| Inmutabilidad | Un script aplicado no se edita | Se puede editar libremente |

La separacion garantiza que un despliegue productivo nunca crea usuarios de
prueba: la cadena versionada ya no los contiene, asi que no hay nada que borrar
despues.

## Convencion de nombres

```text
DNNN__descripcion_en_minusculas.sql
```

El prefijo es `D`, no `V`. Esto es deliberado y actua como barrera: el catalogo
del migrador solo acepta `VNNN__descripcion.sql`, por lo que apuntar el migrador
a esta carpeta por error falla de inmediato en lugar de sembrar datos de prueba
y contaminar `schema_versions`.

## Requisitos previos

La cadena versionada debe estar aplicada antes de correr cualquier script de
esta carpeta:

```powershell
$env:ConnectionStrings__DefaultConnection = "<cadena-local>"
dotnet run --project .\src\Distribuidora.DatabaseMigrator -- run
Remove-Item Env:ConnectionStrings__DefaultConnection
```

## Ejecucion

Desde la raiz del repositorio, con `psql` en el PATH:

```powershell
$env:PGPASSWORD = "<password-local>"
psql -h localhost -p 5432 -U <usuario-local> -d <base-local> `
     -v ON_ERROR_STOP=1 `
     -f .\src\Distribuidora.Database.Dev\D001__seed_usuarios_desarrollo.sql
Remove-Item Env:PGPASSWORD
```

`-v ON_ERROR_STOP=1` es necesario: sin esa opcion `psql` continua despues de un
error y puede dejar la carga a medias.

Los scripts son idempotentes. Repetirlos actualiza los registros existentes en
lugar de duplicarlos.

## Reglas

1. Nunca ejecutar estos scripts contra QA ni produccion.
2. No crear ni alterar tablas, indices ni constraints aqui. Todo cambio de
   esquema va a `src/Distribuidora.Database` como una nueva version `V`.
3. Cada script verifica sus requisitos previos y falla con un mensaje claro si
   no se cumplen, en lugar de recrear estructuras defensivamente.
4. Cada script debe ser idempotente.
5. No registrar estos scripts en `schema_versions`.

## Inventario actual

- `D001__seed_usuarios_desarrollo.sql` — seis usuarios de prueba, uno por rol.
- `D002__datos_demo.sql` — empresa, dos sucursales, tres depositos, catalogo y
  existencias iniciales para recorrer la aplicacion. Cubre los tres tipos
  fisicos de producto, asi que sirve para ver las tres formas de composicion.
  Es repetible: borra sus propios datos y los vuelve a crear.
- `D003__datos_demo_clientes.sql` — usuario preventista, lista de precios con
  importes y un override por sucursal, y dos clientes comerciales con sus
  contactos, domicilios, sucursales habilitadas y asignaciones comerciales. Se
  apoya en `D002` y tambien es repetible.

## Advertencia sobre credenciales

`D001` contiene passwords de prueba en claro, sus hashes PBKDF2 y el pepper con
el que se generaron, y `D003` agrega el del usuario preventista con el mismo
criterio. Es una decision explicita para agilizar el desarrollo local y aplica
unicamente a esos dos archivos.

Consecuencias, asumidas a conciencia:

- Esas credenciales estan publicadas en el repositorio y deben considerarse
  conocidas por cualquiera que tenga acceso a el.
- El pepper `mi_password_super_secreto` no debe usarse en ningun ambiente
  accesible desde fuera de la maquina del desarrollador.
- Estos usuarios no deben existir en QA ni en produccion.

Un ambiente compartido necesita un mecanismo distinto: usuarios generados con
salt aleatorio, pepper por ambiente y passwords entregados fuera del
repositorio.
