# Plan de implementación US007

Historia: `../user-stories/US007.md`

## Estado

Implementacion del CLI y del catalogo completada. La solucion completa
restaura, compila y ejecuta ocho pruebas automatizadas. `validate` fue probado
contra los cinco scripts publicados en US007; US008 agrega V006 para los
indices de identidad.

La ejecucion real contra PostgreSQL, la reejecucion idempotente, el bloqueo
concurrente y la validacion de checksum en el journal quedan pendientes porque
Docker Desktop no estaba disponible durante esta validacion. V004 sigue activo
por el alcance pragmatico acordado para US005 y se incluye explicitamente en
  la cadena actual de US007; V006 se agrega en US008.

## Objetivo

Crear un migrador CLI determinista que aplique la cadena SQL aprobada, registre
checksums y sustituya el proceso manual sin ejecutar DDL desde la API.

## Precondiciones

- US002 registró el inventario SQL completo.
- US003 produjo una reconciliación aprobada por ambiente.
- US005 resolvió qué scripts históricos siguen activos y cuáles fueron
  reemplazados por seguridad.
- US006 estableció la convención de configuración Npgsql.

## Decisiones

- Crear `src/Distribuidora.DatabaseMigrator` como consola .NET 9.
- Crear `tests/Distribuidora.DatabaseMigrator.Tests` con pruebas unitarias e
  integración PostgreSQL.
- Copiar scripts al output bajo `Database/Scripts` mediante MSBuild; no depender
  del directorio de trabajo.
- Soportar comandos `run`, `status` y `validate`; `run` será el predeterminado.
- Usar SHA-256 sobre los bytes exactos del archivo.
- Reservar el siguiente número aprobado después de US005 para ampliar
  `schema_versions` con `checksum_sha256 VARCHAR(64)`, `execution_ms BIGINT` y
  `success BOOLEAN NOT NULL DEFAULT TRUE`. El nombre definitivo se asigna tras
  reconciliar la cadena; no modificar V001.
- Usar `pg_try_advisory_lock` con una clave estable derivada del nombre lógico
  `Distribuidora.DatabaseMigrator`; esperar hasta 30 segundos y luego fallar.
- Una conexión dedicada mantiene el advisory lock durante toda la ejecución.
- El runner envuelve cada script en una transacción solo si el archivo no
  contiene control transaccional. Como transición, V004 conserva su transacción
  interna si sigue activo; nuevos scripts no incluirán `BEGIN/COMMIT`.
- No ejecutar scripts retirados. La lista de retirados debe ser explícita,
  versionada y aprobada por US005, nunca inferida por ausencia. En el alcance
  actual V001-V005 son la cadena activa.

## Bootstrap y legado

1. En base vacía, aplicar V001 y registrarla con el esquema disponible.
2. Aplicar en orden la cadena activa hasta la migración que agrega checksum.
3. Desde esa migración, registrar checksums para todas las versiones nuevas.
4. En una base preexistente, exigir que US003 haya reconciliado cada versión.
5. Los registros legados con checksum nulo no se rellenan automáticamente. Un
   comando administrativo separado `baseline-checksums` requerirá confirmación
   explícita y un archivo de reconciliación aprobado; no formará parte de `run`.
6. `validate` informa checksums faltantes o divergentes y nunca modifica la base.

## Archivos previstos

- `src/Distribuidora.DatabaseMigrator/Distribuidora.DatabaseMigrator.csproj`
- `src/Distribuidora.DatabaseMigrator/Program.cs`
- Componentes para catálogo de scripts, journal, locking, runner y comandos.
- `src/Distribuidora.Database/migrations-manifest.json`, solo si US005 necesita
  declarar scripts retirados; validar su esquema y correspondencia.
- Nueva migración incremental de ampliación de `schema_versions`.
- `tests/Distribuidora.DatabaseMigrator.Tests/`
- `DistribuidoraMayorista.sln`
- `src/Distribuidora.Database/README.md`
- `.github/docs/user-stories/US002.md`
- `.github/docs/user-stories/US003.md`

## Secuencia

1. Implementar parser estricto de nombres y catálogo ordenado; cubrirlo con
   pruebas antes de conectar a PostgreSQL.
2. Configurar copiado determinista de scripts y comprobar publicación del CLI.
3. Implementar `validate` para duplicados, nombres, archivos vacíos, manifest y
   checksums locales.
4. Implementar conexión, journal y advisory lock.
5. Implementar `status` de solo lectura.
6. Implementar `run` con ejecución por versión, medición, registro y códigos de
   salida: 0 éxito, 2 configuración/validación, 3 lock, 4 migración fallida.
7. Implementar la ampliación incremental del journal y el tratamiento legado.
8. Agregar pruebas PostgreSQL para base vacía, reejecución, fallo, transacción,
   concurrencia y checksum divergente.
9. Publicar y ejecutar el artefacto desde un directorio distinto al repositorio.
10. [x] Marcar US002/US003 como reemplazadas en la ejecución, conservándolas como
    historial de decisión.

## Comprobaciones realizadas

- [x] Proyecto CLI incluido en la solución.
- [x] Catálogo estricto, orden numerico y checksum SHA-256 con pruebas unitarias.
- [x] Copia de scripts al output bajo `Database/Scripts`.
- [x] Comandos `run`, `status` y `validate` implementados.
- [x] Journal compatible con V001 y ampliado mediante V005.
- [x] Bloqueo advisory y códigos de salida implementados.
- [ ] Ejecucion real de `run` sobre PostgreSQL.
- [ ] Pruebas de reejecucion, fallo, concurrencia y checksum divergente contra PostgreSQL.
- [ ] Publicacion y ejecucion desde un directorio distinto al repositorio.

## Validación

```powershell
dotnet restore .\DistribuidoraMayorista.sln
dotnet build .\DistribuidoraMayorista.sln --no-restore
dotnet test .\DistribuidoraMayorista.sln --no-build
dotnet run --project .\src\Distribuidora.DatabaseMigrator -- validate
dotnet run --project .\src\Distribuidora.DatabaseMigrator -- status
dotnet publish .\src\Distribuidora.DatabaseMigrator -c Release
```

## Condiciones de parada

- No existe reconciliación aprobada de un ambiente con datos.
- V002/V004 siguen activos con secretos conocidos; por decision de alcance de
  US005, V004 permanece temporalmente en la cadena.
- El contenido de una versión aplicada difiere del repositorio.
- Un script nuevo incluye transacciones internas contra la convención.

## Resultado esperado

Un artefacto CLI reproducible valida, informa y aplica exactamente una vez la
cadena SQL aprobada, con bloqueo concurrente y trazabilidad creciente.
