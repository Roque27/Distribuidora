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

US015 requiere un usuario de desarrollo `PREVENTISTA`. El bootstrap seguro
definido por este plan debe ampliar su catálogo cuando la migración incremental
del rol esté disponible. No se modifica V004 ni se versiona una credencial
conocida para incorporar ese usuario.
