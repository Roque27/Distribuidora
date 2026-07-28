# Plan de implementación US003

Historia: `../user-stories/US003.md`

## Objetivo

Hacer seguro y explícito el período transitorio de ejecución manual, y retirar
ese procedimiento cuando US007 entregue el migrador automatizado.

## Estado de partida

- V001 crea `schema_versions`, pero los scripts no registran por sí mismos su
  aplicación.
- No existe evidencia versionada del estado de una base de desarrollo.
- La guía actual recomienda corregir manualmente ejecuciones parciales, una
  práctica no reproducible.
- V002 crea el rol administrador como `NOLOGIN` y sin contraseña; el login se
   aprovisiona de forma segura fuera del script.
- US007 reemplazará el registro manual y aplicará exclusión mutua y checksums.

## Decisiones

- Tratar US003 como historia transitoria y finalmente reemplazada, no como
  arquitectura permanente.
- No asumir que una base está vacía o que `schema_versions` refleja su esquema.
- Mantener el rol creado por V002 sin login hasta que un operador autorizado
   lo aprovisione con una contraseña fuera del repositorio.
- No ejecutar automáticamente scripts desde la API.
- No crear nuevos scripts manuales entre el saneamiento de US005 y el migrador
  de US007, salvo correcciones de seguridad aprobadas.

## Archivos previstos

- `.github/docs/user-stories/US003.md`
- `src/Distribuidora.Database/README.md`
- Un reporte local no versionado de reconciliación por ambiente.
- Tras US007, enlaces a `US007.md` y `US007-plan.md` como reemplazo.

## Secuencia

1. Identificar las bases DEV/QA/PROD existentes sin solicitar ni versionar sus
   credenciales.
2. Por cada ambiente, consultar `schema_versions`, tablas, roles PostgreSQL y
   constraints relevantes.
3. Comparar el estado real con V001-V004 y clasificar cada versión como
   aplicada y registrada, aplicada sin registrar, pendiente o divergente.
4. No insertar registros retroactivos hasta revisar evidencia del esquema y
   aprobar un baseline por ambiente.
5. Documentar un procedimiento manual de emergencia: backup, transacción
   cuando sea válida, ejecución individual, verificación y registro.
6. Eliminar la recomendación de reanudar sentencias sueltas después de un fallo;
   exigir diagnóstico y script correctivo incremental.
7. Después de implementar US007, marcar US003 como reemplazada y apuntar al
   comando `--status` y al proceso automatizado.

## Validación

Consultas mínimas, ejecutadas por un operador autorizado:

```sql
SELECT script_name, applied_on
FROM schema_versions
ORDER BY script_name;

SELECT table_name
FROM information_schema.tables
WHERE table_schema = 'public'
ORDER BY table_name;
```

La validación se completa cuando existe una matriz por ambiente y no hay
versiones ambiguas antes de iniciar US007.

## Condiciones de parada

- `schema_versions` y el esquema contradicen entre sí.
- Una versión aplicada difiere del archivo versionado.
- No existe backup recuperable del ambiente objetivo.
- El operador solo dispone de credenciales de aplicación sin privilegios DDL.

## Resultado esperado

Cada base existente tiene un estado conocido y aprobado para migrar a US007;
el procedimiento manual queda limitado a contingencias y luego marcado como
reemplazado.