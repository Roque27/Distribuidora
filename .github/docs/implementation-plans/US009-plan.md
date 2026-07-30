# Plan de implementación US009

Historia: `../user-stories/US009.md`

## Objetivo

Aplicar autorización deny-by-default mediante políticas funcionales y exponer
la identidad actual sin confiar en decisiones del frontend.

## Estado

Implementacion local completada. La API usa una `FallbackPolicy` autenticada,
politicas funcionales centralizadas y respuestas `ProblemDetails` para 401 y
403. Se agrego `GET /api/auth/me`, que proyecta los claims del JWT sin consultar
PostgreSQL en cada request.

La matriz automatizada cubre las 30 combinaciones de los seis roles y cinco
politicas, mas fallback, rol ausente y rol desconocido. En el host local se
verificaron health anonimo (200), solicitudes anonimas a endpoints protegidos
(401), OpenAPI publico en
Development (200), `/api/auth/me` valido (200) y rol desconocido (403).

## Precondiciones

- US008 autentica y emite el claim de rol normalizado.
- Los seis códigos de rol coinciden entre V003, US004 y US009.

## Decisiones

- Definir `RoleCodes` y `AuthorizationPolicies` como constantes centralizadas.
- Configurar `FallbackPolicy` que requiera usuario autenticado.
- Marcar explícitamente con `[AllowAnonymous]` solo login, health checks y
  OpenAPI en Development. Refresh se añadirá en US010.
- Aplicar políticas por capacidad, nunca listas inline de roles.
- `GET /api/auth/me` proyectará claims del token. En esta historia no consultará
  PostgreSQL en cada solicitud.
- La inactivación inmediata queda cubierta al renovar en US010; endpoints de
  alto impacto futuros podrán agregar un requisito de usuario vigente. Mientras
  tanto, un JWT emitido antes de inactivar usuario o rol conserva acceso hasta
  su expiración configurada, con un máximo de 15 minutos en la configuración
  inicial.
- Responder errores con `ProblemDetails`, 401 sin identidad válida y 403 con
  identidad válida sin permiso.

## Archivos previstos

- `src/Distribuidora.Backend/Identity/RoleCodes.cs`
- `src/Distribuidora.Backend/Authorization/AuthorizationPolicies.cs`
- Extensión de registro de políticas.
- Endpoint `GET /api/auth/me` dentro del módulo Identity.
- Configuración OpenAPI para esquema Bearer.
- `Program.cs` para fallback policy y orden del middleware.
- Pruebas de políticas e integración.

## Secuencia

1. Implementar constantes y una prueba que compare roles esperados con el seed
   de integración.
2. Registrar las cinco políticas de US009.
3. Configurar fallback policy y revisar todos los endpoints actuales. Marcar
   WeatherForecast como protegido o eliminarlo si ya no aporta valor; no dejarlo
   público por accidente.
4. Estandarizar handlers de challenge y forbid con `ProblemDetails` sin redirigir.
5. Implementar `/api/auth/me` validando presencia y formato de claims obligatorios.
6. Agregar seguridad Bearer a OpenAPI y declarar excepciones públicas.
7. Crear pruebas unitarias de la matriz rol/política y pruebas de integración
   para anónimo, token inválido, rol permitido, rol denegado y rol desconocido.
8. Documentar la estrategia de vigencia del rol y el riesgo residual máximo de
   15 minutos hasta US010.

## Matriz mínima

| Rol | Adm. interna | Consulta directiva | Comercial | Reparto | Portal cliente |
| --- | --- | --- | --- | --- | --- |
| ADMINISTRADOR | Sí | Sí | Sí | Sí | No |
| DIRECTIVO | No | Sí | No | No | No |
| ADMINISTRACION | Sí | No | Sí | No | No |
| VENDEDOR | No | No | Sí | No | No |
| REPARTIDOR | No | No | No | Sí | No |
| CLIENTE | No | No | No | No | Sí |

El acceso del administrador al portal cliente no se presume: un operador no
debe actuar como cliente sin una futura función explícita de impersonación.

## Validación

```powershell
dotnet build .\DistribuidoraMayorista.sln
dotnet test .\DistribuidoraMayorista.sln
```

- Cada celda de la matriz tiene una prueba.
- Endpoints sin atributo explícito siguen protegidos por fallback policy.
- `/api/auth/me` rechaza tokens sin claims requeridos.
- OpenAPI muestra Bearer en operaciones protegidas.

Comprobaciones realizadas:

- [x] Build del backend y suite completa de pruebas del backend (46 pruebas).
- [x] Health anonimo, fallback 401, `/api/auth/me` 200/403 y OpenAPI 200 en
  el host HTTP local con configuracion temporal no sensible.
- [x] Esquema Bearer visible en OpenAPI para operaciones protegidas y ausente
  en login anonimo.

## Condiciones de parada

- Producto requiere que ADMINISTRADOR pueda actuar como CLIENTE sin un flujo de
  auditoría definido.
- Aparece un requisito real de múltiples roles por usuario.
- Un endpoint existente necesita ser público pero no existe aprobación.

## Resultado esperado

Toda operación queda protegida por defecto y las capacidades iniciales se
evalúan mediante una matriz centralizada y probada.

## Evolución posterior

La matriz de 30 combinaciones describe los seis roles implementados por V003.
US015 aprueba `PREVENTISTA` como representante externo de una cartera en Web
B2B. Su implementación debe ampliar rol, bootstrap y pruebas mediante cambios
incrementales, agregar políticas específicas y validar cliente, cartera y
sucursal como recursos. `PREVENTISTA` no se incorpora a una política interna
amplia y no puede aprobar pedidos, ajustar inventario, comprar ni producir.
