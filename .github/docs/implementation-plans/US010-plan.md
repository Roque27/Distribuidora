# Plan de implementación US010

Historia: `../user-stories/US010.md`

## Objetivo

Agregar sesiones renovables con refresh tokens rotativos, revocación por familia
y cookies seguras para los clientes web/PWA.

## Precondiciones

- US007 aplica migraciones de forma confiable.
- US008 emite access tokens y US009 protege endpoints.
- Están aprobados los orígenes concretos de Core, B2B y Mobile por ambiente.

## Decisiones

- Refresh token opaco de 32 bytes aleatorios, codificado Base64Url.
- Persistir SHA-256 del token, nunca el token original.
- Access token: 15 minutos. Refresh con inactividad máxima de 7 días y vida
  absoluta de familia de 30 días; ambos valores configurables con máximos.
- Cookie `__Host-distribuidora-refresh` en producción: `HttpOnly`, `Secure`,
  `Path=/`, sin `Domain` y `SameSite=Strict` mientras frontend y API sean
  same-site. En desarrollo usar nombre sin prefijo `__Host-` si no hay HTTPS.
- Si el despliegue requiere cross-site, cambiar a `SameSite=None; Secure` solo
  junto con antiforgery token explícito; no rebajar la política automáticamente.
- CORS usa allowlist exacta y `AllowCredentials`; nunca `AllowAnyOrigin`.
- Rotación dentro de una transacción con bloqueo `SELECT ... FOR UPDATE`.
- Dos refresh simultáneos: el primero rota; el segundo detecta reutilización y
  revoca la familia. Los clientes deben coordinar una única renovación.
- Logout actual requiere cookie, es idempotente y no revela existencia.
- Logout-all requiere access token válido y revoca todas las familias del usuario.

## Archivos previstos

- Nueva migración incremental para `sesiones_usuario` e índices.
- Componentes de sesión dentro de `src/Distribuidora.Backend/Identity/Sessions/`.
- Extensión del login para crear sesión y cookie.
- Endpoints refresh, logout y logout-all.
- Opciones tipadas para duración, cookie y orígenes CORS.
- Pruebas unitarias e integración, incluyendo concurrencia PostgreSQL.
- Documentación pública de comportamiento de clientes, sin tokens reales.

## Modelo SQL mínimo

- `id_sesion UUID PRIMARY KEY`
- `id_usuario INTEGER NOT NULL REFERENCES usuarios(id_usuario)`
- `familia_token UUID NOT NULL`
- `refresh_token_hash BYTEA NOT NULL UNIQUE`
- `fecha_creacion TIMESTAMPTZ NOT NULL`
- `fecha_expiracion_inactividad TIMESTAMPTZ NOT NULL`
- `fecha_expiracion_absoluta TIMESTAMPTZ NOT NULL`
- `fecha_uso TIMESTAMPTZ NULL`
- `fecha_revocacion TIMESTAMPTZ NULL`
- `motivo_revocacion VARCHAR(50) NULL`
- `reemplazada_por UUID NULL REFERENCES sesiones_usuario(id_sesion)`

Crear índices por usuario activo, familia y expiración. No persistir IP o user
agent completos en esta etapa; requieren una política de privacidad.

## Secuencia

1. Crear migración y pruebas de constraints/índices.
2. Implementar generador, hasher y reloj inyectable.
3. Implementar repositorio transaccional de sesiones con creación, rotación,
   revocación de familia y revocación por usuario.
4. Extender login para crear sesión solo después de validar credenciales y
   establecer cookie según ambiente.
5. Implementar refresh: validar hash, lock de fila, usuario/rol activos,
   expiraciones, rotación y emisión del nuevo access token en una transacción.
6. Detectar reutilización y revocar todas las filas de la familia.
7. Implementar logout y logout-all.
8. Conectar revocación por usuario a futuras operaciones de cambio de password
   o baja; si esos endpoints aún no existen, exponer el servicio y probarlo sin
   inventar el ABM.
9. Configurar CORS y validación de `Origin` para endpoints con cookie. Agregar
   antiforgery solo si se aprueba un escenario cross-site.
10. Agregar limpieza mediante comando administrativo o background service con
  lock advisory transaccional, borrando sesiones vencidas/revocadas después de
  una retención inicial de 30 días. No iniciar múltiples limpiezas concurrentes.
11. Probar navegación con cookies en cada cliente/origen aprobado.

## Validación

```powershell
dotnet build .\DistribuidoraMayorista.sln
dotnet test .\DistribuidoraMayorista.sln
```

Casos obligatorios:

- Login persiste solo hash y configura atributos correctos de cookie.
- Refresh rota una vez y cambia el rol si cambió en base.
- Reutilización y dos requests concurrentes revocan la familia.
- Expiración inactiva y absoluta devuelven 401 genérico.
- Logout actual no afecta otro dispositivo; logout-all sí.
- Usuario/rol inactivo no renueva.
- Origen desconocido no recibe CORS con credenciales.
- La base no contiene access tokens ni refresh tokens originales.

## Condiciones de parada

- No se definieron orígenes y topología same-site/cross-site por ambiente.
- No puede garantizarse HTTPS en el ambiente objetivo.
- El frontend realiza renovaciones paralelas sin coordinación.
- Se solicita almacenar telemetría de dispositivo sin política de privacidad.

## Resultado esperado

Las sesiones se renuevan y revocan de forma transaccional, con cookies ajustadas
al despliegue, detección de reutilización y límites temporales comprobados.

## Estado de esta implementación

Implementado y probado localmente:

- Migración V007, índices y validación estructural del inventario V001-V007.
- Creación, rotación, reutilización, expiración, revocación por sesión y
  revocación global de sesiones.
- Cookies de desarrollo/producción, validación exacta de `Origin` y CORS con
  credenciales solo para orígenes configurados.
- Limpieza retenida mediante `BackgroundService` con `pg_try_advisory_xact_lock`.
- Login que devuelve el refresh únicamente mediante cookie y no en JSON.
- Suite backend: 57 pruebas correctas.
- Web Core, B2B y Mobile consumen login, refresh, logout y logout-all con
  `credentials: include`; el access token permanece solo en memoria y los
  refresh concurrentes se coordinan por cliente.

Verificado contra PostgreSQL 17.10:

- V007 aplicado por el migrador; `sesiones_usuario` operativa.
- Login crea sesión y entrega el refresh solo por cookie `distribuidora-refresh`.
- `POST /api/auth/refresh` rota el token y devuelve uno distinto del anterior.
- `POST /api/auth/logout` responde 204 y el refresh posterior devuelve 401.
- La base almacena únicamente hashes SHA-256 de 32 bytes, ningún token original.

- Dos rotaciones simultáneas del mismo refresh token: rota como máximo una, la
  familia queda revocada, ningún token emitido en la carrera sigue sirviendo y
  el original pasa a reconocerse como reutilización. La prueba tiene filo:
  quitando el `FOR UPDATE OF s` del repositorio falla en cuatro de cada seis
  corridas. Es una carrera real, así que no detecta la regresión siempre; no
  conviene relajar la aserción de que rota como máximo una.

Pendiente de verificación en infraestructura:
- Ejecutar comprobaciones HTTP con cookies y navegación desde Web Core, B2B y
  Mobile en los orígenes aprobados.
- Integrar la revocación con futuros cambios de contraseña o baja de usuario.