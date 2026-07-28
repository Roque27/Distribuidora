# Planes de implementación

Esta carpeta traduce las historias de usuario en cambios ejecutables y
verificables. La arquitectura de referencia está en
`../architecture/README.md` y los requisitos funcionales en
`../user-stories/`.

## Orden de ejecución

| Orden | Plan | Tipo | Dependencia | Estado inicial |
| --- | --- | --- | --- | --- |
| 1 | `US001-plan.md` | Reconciliación | Ninguna | Parcialmente implementada |
| 2 | `US002-plan.md` | Reconciliación | US001 | Implementada; idempotencia PostgreSQL pendiente |
| 3 | `US003-plan.md` | Transición | US002 | Será reemplazada por US007 |
| 4 | `US004-plan.md` | Verificación SQL | US002 | Script existente |
| 5 | `US005-plan.md` | Saneamiento de seguridad | US004 | Script inseguro existente |
| 6 | `US006-plan.md` | Implementación | US001, US005 | Implementada; PostgreSQL real pendiente |
| 7 | `US007-plan.md` | Implementación | US002, US003, US006 | Implementada; PostgreSQL real pendiente |
| 8 | `US008-plan.md` | Implementación | US004-US007 | Implementada; integración PostgreSQL pendiente |
| 9 | `US009-plan.md` | Implementación | US008 | Implementada; integración PostgreSQL pendiente |
| 10 | `US010-plan.md` | Implementación | US007-US009 | Implementada; integración PostgreSQL y concurrencia real pendientes |

## Reglas para agentes

1. Ejecutar un solo plan por cambio o pull request.
2. Leer la historia, este plan y la arquitectura antes de editar.
3. No anticipar historias posteriores salvo una preparación indicada
   explícitamente en el plan.
4. No modificar ni borrar cambios ajenos a la historia.
5. No agregar secretos, credenciales utilizables ni datos sensibles.
6. Ejecutar las validaciones del plan y marcar en la DoD solo resultados
   comprobados.
7. Si una precondición falla, detener la implementación y documentar el
   conflicto; no inventar un estado de base de datos o infraestructura.
8. Actualizar la historia y la arquitectura cuando una decisión aprobada las
   vuelva obsoletas.

## Estrategia de pruebas

- Backend: pruebas unitarias y de integración en proyectos separados bajo
  `tests/`.
- PostgreSQL: integración contra una instancia efímera; preferencia por
  Testcontainers cuando el entorno disponga de Docker.
- Frontends: instalación reproducible con lockfile, lint y build.
- Documentación: diagnósticos Markdown y enlaces relativos válidos.

Si Docker no está disponible, las pruebas que requieran PostgreSQL deben poder
usar una cadena externa suministrada como secreto. Nunca deben degradarse a una
base en memoria que cambie la semántica de PostgreSQL.
