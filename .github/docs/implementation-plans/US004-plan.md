# Plan de implementación US004

Historia: `../user-stories/US004.md`

## Objetivo

Verificar que V003 implementa correctamente el catálogo de roles y usuarios,
registrarlo en la solución y alinear la historia con SQL puro.

## Estado de partida

- `V003__create_roles_and_usuarios.sql` ya existe.
- Incluye los seis roles históricos definidos por V003 y la relación muchos-a-uno requerida.
- V003 no figura como Solution Item.
- No hay evidencia de ejecución contra PostgreSQL ni pruebas automatizadas.
- La sección opcional de Entity Framework contradice la dirección actual de
  SQL puro y no debe dirigir la implementación.

## Decisiones

- Preservar un único rol por usuario mediante `usuarios.id_rol`.
- Usar `roles.codigo` como identificador funcional estable.
- Mantener baja lógica de usuarios.
- No crear entidades EF Core ni `usuario_roles`.
- No editar V003 si ya fue aplicado en algún ambiente. Cualquier corrección se
  realizará con una nueva versión incremental.

## Archivos previstos

- `DistribuidoraMayorista.sln`
- `.github/docs/user-stories/US004.md`
- Pruebas SQL/integración bajo el proyecto de pruebas que establezca US007.
- Solo si V003 nunca fue aplicado y existe una corrección imprescindible,
  `src/Distribuidora.Database/V003__create_roles_and_usuarios.sql` con aprobación
  explícita.

## Secuencia

1. Completar la reconciliación por ambiente de US003 para determinar si V003 es
   inmutable en la práctica.
2. Registrar V003 como Solution Item mediante US002.
3. Aplicar V003 en una instancia PostgreSQL efímera o dedicada a pruebas.
4. Verificar columnas, claves, índices, defaults y reglas `RESTRICT` mediante
   catálogos de PostgreSQL, no solo por inspección del archivo.
5. Ejecutar V003 una segunda vez y comprobar que no duplica roles ni falla.
6. Probar inserción válida, rol inexistente, email duplicado, username
   duplicado y eliminación de rol referenciado.
7. Comparar exactamente los seis códigos de rol con US009.
8. Corregir la DoD y retirar recomendaciones de ORM que no forman parte de la
   decisión vigente.

## Validación

- Seis roles únicos, activos y con códigos esperados.
- `usuarios.id_rol`, `email`, `nombre_usuario` y `password_hash` son obligatorios.
- FK y restricciones únicas rechazan datos inválidos.
- Los índices `idx_usuarios_id_rol` e `idx_usuarios_activo` existen.
- La segunda ejecución conserva seis roles.
- `dotnet build .\DistribuidoraMayorista.sln` continúa funcionando.

## Condiciones de parada

- V003 fue aplicado con un contenido distinto al versionado.
- Algún ambiente ya contiene múltiples roles por usuario.
- Los códigos de rol reales difieren de los aprobados para US009.

## Resultado esperado

V003 queda verificado contra PostgreSQL, visible en la solución y documentado
como modelo SQL vigente sin afirmar una ejecución no comprobada.

## Evolución posterior

Las referencias a seis roles describen el contenido histórico de V003. US015
aprueba `PREVENTISTA` como séptimo rol funcional. Debe agregarse mediante una
migración incremental posterior; no se edita V003 ni se cambia el resultado de
las validaciones históricas de este plan.
