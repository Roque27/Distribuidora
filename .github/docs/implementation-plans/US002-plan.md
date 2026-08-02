# Plan de implementación US002

Historia: `../user-stories/US002.md`

## Objetivo

Consolidar `src/Distribuidora.Database` como fuente de verdad de scripts SQL y
reconciliar su registro incompleto en la solución.

## Estado de partida

- Existen V001, V002, V003 y V004.
- La solución contiene una carpeta de solución `Distribuidora.Database`, no un
  proyecto compilable.
- Solo V001 y V002 están registrados como Solution Items; V003 y V004 faltan.
- La ejecución y el journal continúan siendo manuales hasta US007.
- V002 y V004 contienen material sensible que se sanea en US005; no debe
  considerarse aprobado por este plan.

## Decisiones

- Mantener `Distribuidora.Database` como directorio SQL y carpeta de solución,
  sin crear un `.csproj` ficticio.
- Todos los scripts `V*.sql` deben aparecer como Solution Items.
- Validar nombres y versiones mediante una prueba o script automatizable, sin
  ejecutar PostgreSQL en esta historia.
- No modificar scripts históricos en este plan; seguridad y migración se
  resuelven en US005 y US007.

## Archivos previstos

- `DistribuidoraMayorista.sln`
- `.github/docs/user-stories/US002.md`
- `src/Distribuidora.Database/README.md`
- Un validador pequeño dentro de `scripts/` o una prueba en el futuro proyecto
  del migrador. Preferir el patrón existente si aparece antes de implementar.

## Secuencia

1. Inventariar todos los archivos `V*.sql` y extraer versión y descripción con
   la expresión `^V([0-9]+)__([a-z0-9_]+)\.sql$` sin distinguir mayúsculas en
   la extensión.
2. Fallar ante nombre inválido, versión duplicada o archivo SQL vacío.
3. Agregar V003 y V004 a la carpeta de solución sin alterar proyectos ajenos.
4. Documentar en el README de Database la convención de nombres, inmutabilidad
   y transición futura a US007.
5. Corregir US002 para aclarar que se trata de una carpeta de solución con SQL,
   no de un proyecto compilable.
6. No marcar como validada la idempotencia SQL hasta ejecutar pruebas reales
   contra PostgreSQL.

## Validación

```powershell
dotnet sln .\DistribuidoraMayorista.sln list
dotnet build .\DistribuidoraMayorista.sln
```

El validador elegido debe demostrar:

- Cuatro scripts descubiertos inicialmente.
- Orden V001, V002, V003 y V004.
- Cero versiones duplicadas y cero nombres inválidos.
- Correspondencia entre scripts del directorio y Solution Items.

## Condiciones de parada

- Descubrir que alguno de los scripts ya fue aplicado y luego modificado, sin
  conocer su contenido original.
- Necesidad de editar V002 o V004 por seguridad: transferir ese cambio al plan
  US005 y preservar aquí solo la reconciliación estructural.

## Resultado esperado

La solución y el directorio SQL muestran el mismo inventario, la convención es
verificable y la documentación no promete un proyecto compilable inexistente.

## Estado de implementación

- [x] Los cuatro scripts SQL tienen nombres válidos, versiones únicas y contenido.
- [x] V003 y V004 están registrados como Solution Items.
- [x] La carpeta Database documenta la convención, la inmutabilidad y la ejecución manual.
- [x] El validador automatizable comprueba inventario, nombres, duplicados y correspondencia con la solución.
- [x] US002 describe una carpeta de solución SQL, no un proyecto compilable.
- [x] `dotnet sln` y `dotnet build` fueron validados.
- [x] Idempotencia validada contra PostgreSQL 17.10: la cadena completa se aplicó dos veces y la segunda no repitió ningún script.
