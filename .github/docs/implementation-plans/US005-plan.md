# Plan de implementación US005

Historia: `../user-stories/US005.md`

## Objetivo

Conservar datos de prueba útiles sin mantener passwords, pepper ni hashes
reutilizables en el repositorio.

## Estado de partida

- V004 crea roles y usuarios defensivamente, duplicando responsabilidades de
  V003.
- V004 publica passwords de prueba, hashes y el pepper con que se generaron.
- `appsettings.Development.json` contiene el mismo pepper y una cadena de
  conexión con usuario superadministrador.
- V002 ya no publica una credencial de PostgreSQL: crea `admin` como `NOLOGIN`.
   El login y la contraseña deben aprovisionarse fuera del repositorio.
- Los seis roles ya existen en V003; la afirmación de US005 sobre roles
  faltantes está obsoleta.

## Decisiones

- Considerar expuestas todas las credenciales y secretos publicados y rotarlos.
- No editar V002/V004 silenciosamente si fueron aplicados. Crear migraciones
  correctivas y retirar su distribución futura mediante un baseline aprobado
  en US007.
- V004 no debe crear tablas ni roles; un seed depende de V003 y falla si falta.
- No versionar hashes ligados a un pepper compartido.
- Generar usuarios de desarrollo mediante un comando de bootstrap explícito,
  idempotente y bloqueado fuera de Development.
- Leer passwords y pepper desde entrada segura; nunca argumentos visibles,
  archivos versionados o logs.
- Los usuarios seed deben requerir cambio de password o quedar claramente
  excluidos de producción.

## Archivos previstos

- `.github/docs/user-stories/US005.md`
- `src/Distribuidora.Backend/appsettings.Development.json`
- `src/Distribuidora.Database/V002__create_admin_user.sql` solo si se requiere
   una corrección adicional después de reconciliar ambientes.
- `src/Distribuidora.Database/V004__seed_default_usuarios.sql`
- Nuevos scripts incrementales de remediación, con números asignados después de
  reconciliar el historial en US003/US007.
- Herramienta o comando de bootstrap de desarrollo, preferiblemente dentro de
  una utilidad administrativa separada de la API web.
- Pruebas de bootstrap y de bloqueo por ambiente.

## Secuencia

1. Inventariar dónde se usaron las credenciales publicadas y rotarlas fuera del
   repositorio. No registrar los valores nuevos.
2. Completar la reconciliación de V002 y V004 por ambiente.
3. Eliminar valores sensibles de `appsettings.Development.json`; US006
   configurará User Secrets.
4. Definir un script incremental que revoque o altere el rol PostgreSQL inseguro
   y establezca cuentas separadas para migración y aplicación. El script no
   contendrá passwords literales; el aprovisionamiento de roles puede quedar en
   infraestructura si PostgreSQL no admite el mecanismo seguro elegido.
5. Definir el tratamiento histórico de V004: no reescribir una versión aplicada;
   excluirla de nuevos baselines y reemplazarla por bootstrap dinámico.
6. Implementar un comando Development-only que reciba secretos por entrada no
   persistida, genere salt aleatorio y hash PBKDF2 compatible, y haga upsert de
   los seis usuarios solo bajo confirmación explícita.
7. Añadir una señal `debe_cambiar_password` mediante migración si los usuarios
   de prueba se usarán más allá de tests automatizados.
8. Actualizar US005 eliminando passwords, pepper, hashes y contradicciones de
   roles. Marcar V004 histórico como inseguro y reemplazado.
9. Buscar patrones sensibles en el árbol de trabajo y en artefactos generados.
   La limpieza del historial Git requiere un procedimiento aparte y coordinación
   con todos los clones.

## Validación

- Ningún archivo versionado contiene las credenciales o el pepper conocidos.
- El comando se niega a ejecutar fuera de Development.
- Dos ejecuciones no duplican usuarios.
- Cada usuario recibe salt distinto y un hash verificable por US008.
- La salida y los logs no contienen passwords, pepper ni hashes.
- Un ambiente de producción no crea usuarios seed automáticamente.

Comprobaciones mínimas:

```powershell
dotnet build .\DistribuidoraMayorista.sln
git grep -n -E "oracle09|mi_password_super_secreto|Pass(Admin|Directivo|Administrador|Vendedor|Repartidor|Cliente)27"
```

El segundo comando debe finalizar sin coincidencias en archivos rastreados.

## Condiciones de parada

- No se conoce qué ambientes ejecutaron V002 o V004.
- No existe un canal seguro para suministrar credenciales al aprovisionamiento.
- Se pretende conservar usuarios conocidos en producción.
- La remediación requiere reescribir historial Git sin coordinación del equipo.

## Resultado esperado

Los secretos expuestos están rotados y ausentes del árbol actual; los usuarios
de prueba se generan de forma explícita, segura e independiente del despliegue
productivo.

## Evolución posterior

US015 requiere un usuario de desarrollo `PREVENTISTA`. Debe agregarse como un
script nuevo en `src/Distribuidora.Database.Dev`, junto al resto del seed de
desarrollo, y la migración incremental del rol va en la cadena versionada.

## Estado de implementación

Decisión del equipo posterior a este plan: los passwords de prueba se conservan
publicados. En lugar de retirar las credenciales, el seed se aisló de la cadena
versionada para que ningún despliegue las aplique.

- [x] Paso 3: `appsettings.Development.json` y `appsettings.json` sin pepper ni cadena de conexión.
- [x] Seed fuera de la cadena versionada: `src/Distribuidora.Database.Dev/D001__seed_usuarios_desarrollo.sql`.
- [x] El seed ya no crea tablas ni roles; verifica sus requisitos previos y falla con un mensaje explícito.
- [x] El prefijo `D` impide que el catálogo del migrador acepte estos scripts.
- [x] El validador comprueba la separación entre ambas carpetas.
- [x] Hashes del seed regenerados: los originales no correspondían a los passwords documentados y ningún usuario de prueba habría podido iniciar sesión.
- [x] `DevelopmentSeedPasswordTests` verifica en cada build que cada hash del seed valide con su password documentado.
- [ ] Paso 1: inventario y rotación de las credenciales publicadas. **Descartado por decisión del equipo**; las credenciales siguen expuestas a propósito y solo deben usarse en bases locales.
- [ ] Paso 2: reconciliación de V002 y V004 por ambiente.
- [ ] Paso 4: script incremental con cuentas separadas de migración y aplicación con privilegios mínimos.
- [ ] Paso 6: comando de bootstrap Development-only con salt aleatorio y entrada segura.
- [ ] Paso 7: señal `debe_cambiar_password`.
- [ ] Paso 8: retirar passwords, pepper y hashes de la documentación. **Descartado**, misma decisión.

La comprobación `git grep` de la sección Validación sigue devolviendo
coincidencias, y así se mantiene mientras la decisión esté vigente. Los pasos 4
y 6 continúan pendientes y son los que harían falta para un ambiente compartido.
