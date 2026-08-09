# Plan de implementación US020

Historia: `../user-stories/US020.md`
Decisiones transversales: `../architecture/decisiones-transversales.md`

## Objetivo

Crear, modificar, inactivar y reactivar usuarios internos con cuentas propias, y
resolver el ciclo completo de la credencial: alta sin password, credencial
temporal de un solo uso, cambio obligatorio en el primer acceso, cambio propio y
reseteo administrativo, todo con revocación de sesiones y auditoría.

## Estado de partida

- US004 dejó `roles` y `usuarios`. V006 agregó los índices únicos funcionales
  sobre `LOWER(email)` y `LOWER(nombre_usuario)`: la unicidad sin distinguir
  mayúsculas ya está garantizada por el motor y no hay que agregarla.
- US008 dejó `PasswordHashVerifier`, que **solo verifica**. El formato
  persistido es `PBKDF2-SHA256$iteraciones$salt$hash`, con pepper concatenado al
  password y salt de 16 bytes. Falta el generador.
- US010 dejó `sesiones_usuario` y `SessionService`, con `LogoutAsync` y
  `RevokeAllForUserAsync` ya implementados. Falta revocar todas **menos una**.
- El token de US008 lleva `sub`, `name`, `email`, `role`, `jti` e `iat`. No
  lleva nada sobre el estado de la credencial.
- `usuarios.password_hash` es `NOT NULL`: hoy no existe un usuario sin password.
- **Los únicos usuarios que existen salen de `D001`**, que publica sus passwords
  a propósito. Esta historia es la que permite dejar de depender de eso.
- `PREVENTISTA` no existe todavía y **no se agrega acá**: lo incorpora US015 con
  su propia migración incremental. El intento de asignarlo falla porque el rol
  no está, que es exactamente lo que la historia espera.

## Decisiones

- **El alta deja `password_hash` en `NULL`.** La alternativa —guardar un valor
  que nunca pueda coincidir— es una mentira que alguna consulta futura va a
  creer, y obliga a inventar un centinela que nadie recuerda por qué existe. Un
  `NULL` dice lo que pasa: la cuenta existe y todavía no tiene credencial.
  `PasswordHashVerifier.Verify` ya devuelve `false` con un hash vacío, así que
  esa cuenta no autentica sin tocar el verificador.
- **El password temporal se guarda igual que cualquier otro**, hasheado con el
  mismo algoritmo, iteraciones y pepper. Lo temporal no está en cómo se guarda
  sino en dos columnas nuevas: `password_temporal` y `password_expira`. Nunca se
  persiste en claro, ni siquiera cifrado: se muestra una vez en la respuesta que
  lo generó y el servidor no vuelve a poder leerlo.
- **La puerta de cambio obligatorio es middleware, no un requisito de política.**
  La historia pide que el usuario no consuma ningún otro endpoint hasta cambiar
  el password, y marcarlos de a uno deja abierto el próximo controlador que
  alguien agregue. La política de respaldo no alcanza: **solo se aplica a los
  endpoints que no declaran autorización propia**, y en esta aplicación casi
  todos declaran `[Authorize(Policy = ...)]`, que la saltea. Habría que agregar
  el requisito a cada política, una por una, con el mismo olvido esperando en la
  siguiente. Como middleware después de `UseAuthorization`, lo nuevo nace
  cerrado y lo que se exime se exime a propósito: el cambio de password, el
  cierre de sesión y lo mínimo que el frontend necesita para saber a quién le
  está pidiendo el cambio.
- **La puerta responde `403`, no `401`.** La credencial es válida y la sesión
  existe. Un `401` haría que el cliente intente renovar el token, y la
  renovación devolvería otro token con el mismo claim, en un ciclo que no
  termina.
- **La señal viaja en el token y se confirma en la base al renovar.** El claim
  evita ir a la base en cada request; la renovación de US010 es la que corrige
  un token emitido antes de un reseteo. Es el mismo criterio que la historia
  aplica al cambio de rol: se refleja en la próxima renovación.
- **El último administrador se protege en una sola sentencia.** Dos
  inactivaciones simultáneas de los dos últimos administradores validan contra
  el estado previo y las dos pasan, exactamente como pasaba con la sobreentrega
  de US013 y con las vigencias solapadas de US014. La condición viaja dentro del
  `UPDATE`:

  ```sql
  UPDATE usuarios SET activo = FALSE
  WHERE id_usuario = @id
    AND EXISTS (
        SELECT 1 FROM usuarios u
        INNER JOIN roles r ON r.id_rol = u.id_rol
        WHERE u.activo AND r.codigo = 'ADMINISTRADOR' AND u.id_usuario <> @id);
  ```

  Cero filas afectadas significa "era el último", sin ventana en la que dejen de
  serlo los dos.
- **Reactivar borra el hash.** La historia exige un password nuevo antes de
  volver a operar. Conservar el anterior obligaría a recordar cuánto tiempo
  estuvo inactiva la cuenta y quién pudo haberse enterado del password mientras
  tanto. `password_hash = NULL` y el administrador genera una credencial nueva.
- **La auditoría es una sola tabla del padrón, no una de credenciales.** Alta,
  cambio de rol, baja, reactivación, credencial inicial, reseteo y cambio propio
  son todas cosas que le pasaron a la misma cuenta, y la pregunta que se hace
  quien audita es "qué pasó con este usuario", no "qué pasó con su password".
  La tabla nunca guarda el password ni fragmentos de él.
- **La política de password se valida en el backend y se declara una sola vez.**
  Mínimo ocho caracteres, con minúscula, mayúscula y dígito. Web Core la
  muestra, pero no la implementa: una validación de cliente que difiera de la
  del servidor produce un rechazo que el usuario no entiende. Ocho caracteres es
  el mínimo corporativo clásico y es bajo para un sistema con acceso a precios,
  stock y pedidos; queda asumido a conciencia y sube cambiando una constante.
- **El password temporal vive siete días y el plazo es configurable.** Va junto
  a las opciones de sesión, no como constante, para que un ambiente compartido
  pueda acortarlo. Una semana es cómodo para altas planificadas y es mucho
  tiempo para una credencial que viajó por chat: el plazo es el que hay que
  bajar primero si el ambiente lo pide.
- **`ADMINISTRACION` administra usuarios; el rol `ADMINISTRADOR` lo asigna solo
  un `ADMINISTRADOR`.** Es D012 y ya está escrito en la matriz. La comprobación
  vive en el servicio y compara el rol de quien llama contra el rol que se
  intenta asignar, en el alta y en la modificación.
- **`ADMINISTRACION` tampoco resetea el password de un `ADMINISTRADOR`.** La
  historia protege la asignación del rol pero no dice nada del reseteo, y sin
  esta regla la protección queda de adorno: quien resetea al administrador lee
  el password temporal que el sistema le muestra y entra como él. Un
  `ADMINISTRADOR` lo resetea otro `ADMINISTRADOR`; para `ADMINISTRACION` es
  `403`. Vale también para inactivar y reactivar, que son las otras dos formas
  de dejar sin acceso a una cuenta que no se puede tocar.
- **El alcance de sucursal se asigna desde la misma pantalla de usuarios.** El
  endpoint existe desde US012 y nunca tuvo interfaz. Un vendedor sin sucursales
  no puede operar en ninguna, así que crearlo sin alcance produce una cuenta que
  no sirve, y US015 va a dar por hecho que está cargado. No se exige en el alta:
  `DIRECTIVO` no opera por sucursal y obligarlo agregaría un paso vacío.

## Modelo de datos

```text
usuarios  (+) password_temporal BOOLEAN NOT NULL DEFAULT FALSE
          (+) password_expira   TIMESTAMPTZ NULL
          (~) password_hash     ahora admite NULL

evento_usuario(id_evento, id_usuario, tipo, id_usuario_ejecutor,
               valor_anterior, valor_nuevo, motivo, fecha)
```

Restricciones locales:

- `password_expira` solo tiene sentido con `password_temporal`:
  `CHECK (password_temporal OR password_expira IS NULL)`.
- Una cuenta sin credencial no puede estar marcada como temporal:
  `CHECK (password_hash IS NOT NULL OR NOT password_temporal)`.
- `tipo` acotado por `CHECK` a `ALTA`, `MODIFICACION`, `CAMBIO_ROL`,
  `INACTIVACION`, `REACTIVACION`, `CREDENCIAL_INICIAL`, `RESETEO` y
  `CAMBIO_PROPIO`.
- Índice por `(id_usuario, fecha DESC)`: la consulta natural es el historial de
  una cuenta.

`valor_anterior` y `valor_nuevo` son texto libre y **nunca** contienen el
password ni su hash. Para `CAMBIO_ROL` guardan los códigos de rol; para
`MODIFICACION`, el email anterior y el nuevo.

## Etapas

1. **Padrón.** Alta, modificación, cambio de rol, baja lógica y reactivación,
   con sus protecciones.
2. **Credenciales.** Credencial inicial, reseteo administrativo y cambio propio,
   con revocación de sesiones.
3. **Puerta.** Bloqueo de todo endpoint hasta completar el cambio obligatorio.
4. **Web Core.** Padrón, entrega del password temporal y cambio propio.

## Secuencia

1. Escribir `V014` con las tres columnas de `usuarios` y `evento_usuario`.
2. Registrar en la solución, validar y aplicar contra PostgreSQL.
3. Agregar el generador de hash con salt aleatorio junto a
   `PasswordHashVerifier`, reutilizando su formato y su configuración.
4. Extender `SessionService` con la revocación de todas las sesiones **menos**
   una, y usarla en el cambio de password propio.
5. Implementar el repositorio y el servicio de administración de usuarios.
6. Agregar el claim de credencial pendiente y la puerta como middleware, con sus
   exenciones.
7. Registrar la política `UsuariosAdministrar` de D012 y ampliar la matriz.
8. Exponer los endpoints del padrón y los tres de credencial.
9. Construir las pantallas de Web Core.
10. Escribir las pruebas de protección, revocación y puerta.

## Validación

```powershell
dotnet build .\DistribuidoraMayorista.sln
dotnet test .\DistribuidoraMayorista.sln
.\scripts\validate-database-scripts.ps1
dotnet run --project .\src\Distribuidora.DatabaseMigrator -- run
npm run lint --prefix .\src\Distribuidora.Web.Core
npm run build --prefix .\src\Distribuidora.Web.Core
```

Casos obligatorios:

- Alta con email o nombre de usuario que difiere solo en mayúsculas: se rechaza.
- Alta sin password: la cuenta existe, no autentica y no expone nada.
- Rol inactivo o inexistente al asignar: se rechaza. Incluye `PREVENTISTA`,
  que todavía no existe.
- Credencial inicial: el password temporal se devuelve una vez y una segunda
  consulta al mismo usuario no lo trae.
- Primer inicio de sesión con password temporal: autentica, y **cualquier otro
  endpoint responde el mismo rechazo** hasta completar el cambio.
- Cambio de password propio con el actual incorrecto: se rechaza y cuenta para
  el rate limit de US008.
- Cambio de password propio correcto: la sesión que lo originó sigue viva y las
  demás quedan revocadas.
- Reseteo administrativo: revoca **todas**, incluida la del propio usuario si la
  tenía, y queda auditado con ejecutor, fecha y destinatario.
- Reseteo sobre un usuario inactivo: se rechaza.
- Dos reseteos en paralelo sobre el mismo usuario: solo la última credencial
  generada autentica.
- Password temporal vencido: no autentica y exige un reseteo nuevo.
- **Dos inactivaciones concurrentes de los dos últimos administradores: solo una
  entra.** Verificar sacando la condición del `UPDATE` y comprobando que pasan
  las dos.
- Autoinactivación y autocambio de rol: se rechazan.
- `ADMINISTRACION` intentando crear o promover a `ADMINISTRADOR`: `403`, y el
  resto de la administración sigue funcionando para ese rol.
- `ADMINISTRACION` intentando resetear, inactivar o reactivar a un
  `ADMINISTRADOR`: `403` en los tres casos.
- Alcance de sucursal asignado desde la pantalla de usuarios, y un usuario sin
  alcance que intenta operar sobre una sucursal: rechazado como ya lo hace US012.
- Baja lógica: no inicia sesión, no renueva, y sus documentos anteriores siguen
  consultables.
- Reactivación: exige credencial nueva antes de operar.
- Ninguna respuesta, log ni documento OpenAPI incluye hash ni password. Revisar
  también el esquema generado, no solo las respuestas.
- Los usuarios de `D001` siguen autenticando sin cambios.
- Cada combinación de rol y política nueva.

## Riesgos

- **La puerta es global, así que un error deja a todos afuera.** Es el precio de
  que lo nuevo nazca cerrado. Las exenciones —cambio de password y cierre de
  sesión— necesitan prueba propia, y también la necesita el caso de que un
  usuario sin credencial pendiente no vea ningún cambio.
- **`password_hash` pasa a admitir `NULL`.** Cualquier lectura que hoy asuma lo
  contrario empieza a recibir nulos. `AuthenticatedUser.PasswordHash` pasa a ser
  anulable y el compilador marca el resto.
- **El password temporal viaja en el cuerpo de una respuesta.** Si alguien
  agrega registro de cuerpos de respuesta para depurar, se filtra. Conviene
  dejarlo anotado donde se genera, no solo en este plan.
- Un reseteo revoca todas las sesiones. Hacerlo sobre la cuenta equivocada
  desconecta a una persona en medio de su trabajo; la confirmación de Web Core
  tiene que nombrar al usuario afectado, no solo preguntar.

## Condiciones de parada

- Se pide recuperación de password por correo o segundo factor: fuera del
  alcance.
- Se piden múltiples roles por usuario o permisos granulares: fuera del alcance;
  US004 fija un rol por usuario.
- Se pide autorregistro de cuentas `CLIENTE` o `PREVENTISTA`: pertenece a US015.
- Se pide federación de identidad, SSO o directorio corporativo: fuera del
  alcance.
- Se pide crear el rol `PREVENTISTA`: pertenece a US015, con su propia
  migración incremental.

## Resultado esperado

Una instalación nueva puede crear su personal sin ejecutar un solo script de
desarrollo. Cada persona entra con su cuenta, cambia el password que le
entregaron y opera. Ninguna credencial queda en un archivo del repositorio, y
toda operación que invalida una credencial deja escrito quién la ejecutó.

## Estado de implementación

- [x] `V014` escrito, registrado y aplicado contra PostgreSQL 17.10:
  `password_hash` anulable, `password_temporal`, `password_expira` y
  `evento_usuario`. Verificado con ocho casos contra el motor: alta sin
  credencial, temporal sin hash rechazado, vencimiento sin temporal rechazado,
  credencial temporal con vencimiento aceptada, tipo de evento fuera del
  conjunto rechazado, y los seis usuarios del seed intactos.
- [x] Padrón de usuarios internos con sus protecciones. Último administrador y
  cambio de rol resueltos dentro del `UPDATE`; autoinactivación y autocambio de
  rol rechazados en el servicio.
- [x] Generador de hash con salt aleatorio, en la misma clase que verifica.
- [x] Credencial inicial, reseteo y cambio propio, con revocación de sesiones.
  El motivo de revocación distingue el origen —`reseteo`, `inactivacion`,
  `cambio_rol`, `cambio_password`— para que la auditoría de sesiones no lo
  confunda con un cierre de sesión.
- [x] Puerta de cambio obligatorio como middleware, con `AuthController` exento.
- [x] Política `UsuariosAdministrar` y matriz de autorización ampliada.
- [x] Endpoints: padrón, roles, eventos, credencial y cambio propio.
- [x] Pantallas de Web Core: padrón con detalle, entrega del password temporal
  una sola vez, cambio obligatorio en el primer acceso, cambio propio y el
  alcance de sucursal que US012 había dejado sin interfaz.
- [x] Pruebas de protección, revocación y puerta: 16 casos de integración contra
  PostgreSQL, 15 de política de password y hash, y 6 de la puerta.

## Ajustes al plan durante la ejecución

- **La puerta es middleware, no un requisito de política.** El motivo está
  arriba, en la decisión corregida: `[Authorize(Policy = ...)]` saltea la
  política de respaldo.
- **El cambio de rol y la inactivación revocan las sesiones.** La historia dice
  que el cambio de rol "se refleja en la próxima renovación"; dejar las sesiones
  vivas le daría al usuario hasta quince minutos operando con el rol anterior.
- **`UsuarioInterno` no tiene dónde guardar un hash.** Es la garantía de que
  ninguna respuesta lo exponga: no una aserción sobre el contenido, sino una
  propiedad del tipo que viaja.
- **US012 había dejado `POST /api/organizacion/alcance` sin forma de consultarlo
  ni de revertirlo.** Se agregaron el `GET` y el `DELETE`, y al quitar la
  sucursal predeterminada otra toma el lugar: un usuario con sucursales y sin
  predeterminada obliga a que cada pantalla invente cuál elegir.
- **El frontend decide la pantalla leyendo el claim del token**, no con una
  consulta extra: el dato ya viajó firmado. Quien decide de verdad sigue siendo
  el backend.

## Punto de retomada

**US020 terminada.** Los diez pasos de la secuencia están hechos y verificados:
314 pruebas en verde, `npm run lint` y `npm run build` limpios, y el ciclo
completo recorrido contra la aplicación levantada —alta sin password, credencial
temporal, puerta bloqueando el catálogo con `403`, exenciones pasando, cambio
obligatorio y renovación devolviendo un token ya sin el claim.

Lo que sigue es **US015**, clientes, cuyo plan ya está escrito. Con esta historia
terminada, sus carteras se asignan a usuarios reales y no a los del seed de
desarrollo, que era la razón por la que D008 puso US020 primero.

Lo que US015 va a encontrar resuelto y no tiene que rediseñar: el alta de
usuarios internos, su alcance de sucursal con pantalla propia, y el mecanismo
para crear el usuario `PREVENTISTA` que esa historia necesita. Lo único que le
queda de este lado es agregar el rol.
