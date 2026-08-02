# Plan de implementación US008

Historia: `../user-stories/US008.md`

## Estado

Implementacion local completada para el modulo Identity. El backend compila y
ejecuta diez pruebas unitarias que cubren PBKDF2, hashes corruptos, claims y
firma JWT, rate limiting y usuarios inactivos. Se agrego V006 para indices de
busqueda case-insensitive.

Queda pendiente probar el login completo contra PostgreSQL con los usuarios de
prueba y validar el contrato HTTP con base accesible. Docker Desktop no estaba
activo durante esta etapa. El seed de esos usuarios se movio a
`src/Distribuidora.Database.Dev` y conserva sus credenciales por decision de
alcance de US005. En el host local se verificaron `GET /health/live` con 200,
la validacion de entrada con 400 y el sexto intento de login valido con 429;
los cinco intentos previos llegaron a la capa de acceso a datos y fallaron con
la conexion PostgreSQL deliberadamente no disponible.

## Objetivo

Implementar autenticación por usuario/email y password, con acceso SQL
parametrizado y access tokens JWT breves.

## Precondiciones

- US004 verificó `roles` y `usuarios`.
- US005 proporciona usuarios de prueba sin secretos versionados.
- US006 entrega `NpgsqlDataSource` y opciones seguras.
- US007 puede preparar una base de integración reproducible.

## Decisiones

- Organizar un módulo `Identity` dentro del backend, sin crear nuevos proyectos
  de capas hasta que la complejidad lo justifique.
- Usar controladores ASP.NET Core y DTOs inmutables.
- Implementar `UserAuthenticationRepository` con Npgsql y SQL parametrizado.
- Normalizar el identificador con `Trim()` y comparación PostgreSQL mediante
  `LOWER(email) = LOWER(@identifier)` o `LOWER(nombre_usuario) = ...` en esta
  etapa. Crear una migración de índices funcionales para sostener esa consulta.
- Mantener PBKDF2-HMAC-SHA256 y el formato legado; validar límites de iteraciones
  antes de derivar para evitar consumo arbitrario por hashes corruptos.
- Access token inicial: 15 minutos, configurable entre 1 y 60 minutos.
- Firma inicial HMAC-SHA256 con clave de al menos 256 bits desde secretos. La
  rotación asimétrica puede evaluarse antes de múltiples emisores/verificadores.
- Rate limit inicial: 5 intentos por minuto por combinación de IP normalizada y
  hash del identificador, con cola cero. Añadir un límite global secundario.
- No persistir JWT ni almacenar access tokens en cookies en esta historia.

## Archivos previstos

- `src/Distribuidora.Backend/Identity/` con contratos, repositorio, hashing,
  emisión de token y controlador.
- `src/Distribuidora.Backend/Configuration/JwtOptions.cs`
- `src/Distribuidora.Backend/Program.cs`
- `src/Distribuidora.Backend/appsettings*.json`, solo estructura no sensible.
- Nueva migración incremental para índices de búsqueda case-insensitive.
- `tests/Distribuidora.Backend.Tests/Identity/`
- Documentación de configuración local.

## Secuencia

1. Agregar paquetes JWT compatibles con .NET 9 y registrar opciones validadas al
   inicio: issuer, audience, signing key y duración.
2. Crear modelos internos separados de request/response; el modelo interno puede
   contener el hash, pero nunca salir del módulo.
3. Implementar consulta SQL que obtiene usuario y rol en una sola operación y
   filtra/retorna estados necesarios para una respuesta genérica.
4. Implementar parser de hash con límites de tamaño, algoritmo e iteraciones;
   verificar mediante `CryptographicOperations.FixedTimeEquals`.
5. Implementar emisor JWT con reloj inyectable, `jti` aleatorio y claims
   estándar definidos en US008.
6. Configurar autenticación Bearer antes de autorización en el pipeline.
7. Implementar rate limiter y `POST /api/auth/login` con validación de longitud:
   identificador 1-255 y password 1-1024 caracteres.
8. Uniformar respuesta `401` y tiempos de trabajo usando un hash señuelo para
   usuarios inexistentes; no prometer igualdad temporal perfecta.
9. Crear migración de índices `LOWER(email)` y `LOWER(nombre_usuario)` y revisar
   previamente duplicados por casing.
10. Agregar pruebas unitarias de hashing/token y pruebas de integración del
    contrato, estados, rate limit y logs.

## Comprobaciones realizadas

- [x] Opciones JWT y rate limiting con validacion al iniciar.
- [x] Verificacion PBKDF2-HMAC-SHA256 con pepper y comparacion constante.
- [x] Repositorio SQL parametrizado y filtro de usuario/rol activo.
- [x] Emision y validacion de access tokens Bearer con claims requeridos.
- [x] Rate limiting por IP e identificador, con limite global por IP.
- [x] `POST /api/auth/login` y respuestas genericas de credenciales invalidas.
- [x] V006 con indices unicos case-insensitive.
- [x] Pruebas unitarias del slice de identidad.
- [x] Validacion HTTP local de health, entrada invalida y sexto intento con 429.
- [x] Prueba HTTP de login valido contra PostgreSQL 17.10, por nombre de usuario
  y por email con distinta capitalizacion, ambas con 200 y access token de 416
  caracteres.
- [x] Password incorrecto y usuario inexistente devuelven 401 identico.
- [x] `GET /api/auth/me` devuelve los claims del token y 401 sin credenciales.
- [x] Prueba de usuario inactivo y rol inactivo contra PostgreSQL, con usuarios
  y roles propios de la prueba que se borran al terminar. Incluye un caso de
  control con usuario y rol activos: sin el, un hash mal construido haria pasar
  los rechazos por el motivo equivocado.
- [ ] Verificacion automatica de logs/DTOs sin secretos en una prueba de integracion.

## Validación

```powershell
dotnet build .\DistribuidoraMayorista.sln
dotnet test .\DistribuidoraMayorista.sln
```

Casos obligatorios:

- Username y email válidos con casing distinto.
- Password incorrecto, usuario inexistente, usuario inactivo y rol inactivo.
- Hash mal formado, iteraciones fuera de rango y pepper incorrecto.
- Firma, issuer, audience, expiración y claims.
- Sexto intento dentro de la ventana devuelve 429.
- Ningún DTO, OpenAPI o log contiene password hash o secretos.

## Condiciones de parada

- Existen duplicados de email/username que colisionan al normalizar casing.
- Los hashes seed no pueden regenerarse con un pepper seguro.
- No se dispone de configuración de firma de al menos 256 bits.

## Resultado esperado

La API autentica usuarios activos sin revelar su existencia y emite JWT válidos
de 15 minutos con configuración, rate limiting y cobertura automatizada.
