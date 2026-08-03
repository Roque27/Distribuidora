# GitHub Copilot workspace instructions

## Project overview

This workspace contains the `Distribuidora` system: a wholesale distribution
platform for consumer products. The repository holds the full implementation —
backend, database scripts and three web clients — not just documentation.

```text
src/Distribuidora.Backend           ASP.NET Core 9 API (controllers, domain services, Npgsql repositories)
src/Distribuidora.Database          Versioned schema scripts, VNNN__descripcion.sql
src/Distribuidora.Database.Dev      Development seed and demo data, never applied by the migrator
src/Distribuidora.DatabaseMigrator  CLI that validates and applies the versioned scripts
src/Distribuidora.Web.Core          React + Vite internal back office
src/Distribuidora.Web.B2B           React + Vite customer portal
src/Distribuidora.Mobile            React + Vite mobile client
tests/                              xUnit test projects for the backend and the migrator
.github/docs/                       User stories, implementation plans and cross-cutting decisions
```

## Ground rules

- **No ORM.** Data access is Npgsql with parameterised SQL. There is no
  `DbContext`, no Entity Framework and no LINQ-to-SQL anywhere.
- **Schema changes are new versioned scripts.** Applied scripts are immutable;
  a correction means a new `VNNN` file, never an edit to an existing one.
- **Domain services never reference ASP.NET.** They return `Resultado<T>` with a
  domain error code, and controllers translate that code to an HTTP status.
- **Authorisation is by policy, not by role list.** Endpoints declare a policy
  from `AuthorizationPolicies`; the roles behind it live in decision D012.
- **Code, identifiers and comments are in Spanish** inside the domain modules,
  matching the surrounding files. Comments explain why, not what.

## Before implementing

Read the relevant story in `.github/docs/user-stories/` and its plan in
`.github/docs/implementation-plans/`. Cross-cutting rules — numeric types,
idempotency, document numbering, authorisation — live in
`.github/docs/architecture/decisiones-transversales.md` and take precedence over
inference from the code.

## Validation

```powershell
dotnet build .\DistribuidoraMayorista.sln
dotnet test .\DistribuidoraMayorista.sln
.\scripts\validate-database-scripts.ps1
dotnet run --project .\src\Distribuidora.DatabaseMigrator -- run
npm run lint --prefix .\src\Distribuidora.Web.Core
npm run build --prefix .\src\Distribuidora.Web.Core
```

Integration tests read the connection string from
`DISTRIBUIDORA_TEST_CONNECTION`; without it they return without asserting, so a
green run does not prove they executed. Application secrets live in User
Secrets, never in the repository.
