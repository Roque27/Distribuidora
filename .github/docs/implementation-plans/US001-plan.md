# Plan de implementación US001

Historia: `../user-stories/US001.md`

## Objetivo

Reconciliar y validar la solución base ya creada. No volver a ejecutar
scaffolding sobre los proyectos existentes.

## Estado de partida

- Existen Backend, Web Core, Web B2B y Mobile bajo `src/`.
- El backend usa .NET 9 y compila.
- Los tres clientes usan React y Vite, con puertos 3000, 3001 y 3002.
- Mobile configura `vite-plugin-pwa`, pero el manifiesto referencia
  `pwa-192x192.png` y `pwa-512x512.png`, que no están en la ruta pública.
- Web Core no tiene `package-lock.json`; Mobile y B2B sí.
- La historia llama B2C a Web Core, contradiciendo la arquitectura vigente,
  donde Web Core es la aplicación interna.
- El backend publica el documento OpenAPI, no una interfaz Swagger UI.

## Decisiones

- Mantener los frontends fuera de la solución Visual Studio y gestionarlos con
  npm.
- Usar la arquitectura como fuente de verdad: Web Core es interno y Web B2B es
  el portal comercial.
- Estandarizar todos los clientes con npm y lockfile versionado.
- Considerar OpenAPI suficiente solo si se corrige la referencia a Swagger en
  la historia; instalar Swagger UI requiere una decisión independiente.
- No agregar Docker, monorepo tooling ni lógica de negocio en esta historia.

## Archivos previstos

- `.github/docs/user-stories/US001.md`
- `README.md`
- `src/Distribuidora.Web.Core/package-lock.json`
- `src/Distribuidora.Mobile/public/pwa-192x192.png`
- `src/Distribuidora.Mobile/public/pwa-512x512.png`
- Opcionalmente configuraciones Vite, solo si la validación encuentra un
  conflicto real de puertos o assets.

## Secuencia

1. Verificar versiones instaladas de .NET, Node y npm contra los rangos
   soportados por los proyectos; documentar requisitos mínimos sin forzar una
   versión global exacta innecesaria.
2. Ejecutar instalación reproducible en cada frontend. Generar el lockfile
   faltante de Web Core sin actualizar dependencias de los otros clientes.
3. Crear o adaptar iconos PWA reales de 192 y 512 píxeles en `public/` y
   verificar que coincidan con el manifiesto.
4. Compilar backend y clientes.
5. Ejecutar lint de cada cliente.
6. Levantar los cuatro procesos en puertos independientes y comprobar que
   responden. No dejar servidores activos después de la validación.
7. Validar el manifiesto y service worker sobre `vite preview`, no solo en dev.
8. Corregir US001: Web Core interno, OpenAPI real, estado comprobado de cada
   casilla y procedimiento reproducible.
9. Ampliar el README raíz con prerrequisitos y comandos de bootstrap, build y
   ejecución.

## Validación

```powershell
dotnet build .\DistribuidoraMayorista.sln
npm ci --prefix .\src\Distribuidora.Web.Core
npm ci --prefix .\src\Distribuidora.Web.B2B
npm ci --prefix .\src\Distribuidora.Mobile
npm run lint --prefix .\src\Distribuidora.Web.Core
npm run lint --prefix .\src\Distribuidora.Web.B2B
npm run lint --prefix .\src\Distribuidora.Mobile
npm run build --prefix .\src\Distribuidora.Web.Core
npm run build --prefix .\src\Distribuidora.Web.B2B
npm run build --prefix .\src\Distribuidora.Mobile
```

Además, comprobar manual o automáticamente:

- Web Core en 3000, B2B en 3001 y Mobile en 3002.
- Documento OpenAPI del backend en Development.
- Manifiesto, iconos y service worker en el preview de Mobile.
- Instalación PWA en un navegador compatible.

## Condiciones de parada

- Una versión de Node incompatible con Vite 8.
- Dependencias que requieran una actualización mayor no solicitada.
- Conflicto entre la responsabilidad de un cliente y una decisión de producto
  posterior a la arquitectura documentada.

## Resultado esperado

Los cuatro proyectos se restauran, compilan y ejecutan de forma reproducible;
la PWA contiene assets válidos y US001 refleja el estado real.

## Estado de implementación

- [x] Versiones locales verificadas: .NET 9.0.315, Node 24.14.1 y npm 10.9.8.
- [x] Lockfiles disponibles para Web Core, Web B2B y Mobile.
- [x] Web Core compila y pasa lint.
- [x] Web B2B compila y pasa lint.
- [x] Mobile compila, pasa lint y genera manifest/service worker.
- [x] Iconos PWA de 192x192 y 512x512 generados en `public/`.
- [x] Validar los tres servidores en sus puertos mediante ejecución local.
- [x] Validar `vite preview`, instalación PWA, service worker e inicio offline.
- [x] Ampliar la documentación de ejecución de la solución en el README raíz.
