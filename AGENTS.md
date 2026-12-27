# AGENTS.md — RealEase

> Instrucciones para agentes de IA en este repo. Complementa la memoria global de Mario
> (`C:/Users/mario/ai-memory`). Si hay conflicto, **este archivo manda**.

## Proyecto
- **Tipo:** personal → código e identificadores en **inglés**; textos de interfaz, mensajes de error visibles al usuario y documentación local en **español** (como está establecido en el repo actual).
- **Descripción:** plataforma de gestión inmobiliaria y marketplace (propiedades en venta y alquiler, solicitudes de clientes a agentes, agenda de visitas, contratos de alquiler y pagos).
- **Estado:** en desarrollo.

## Stack
- **.NET 11 (`net11.0`)** en todos los proyectos, Dockerfiles, CI y VS Code. **No bajar a .NET 8 ni .NET 10.**
- **Backend API:** ASP.NET Core Web API, EF Core + Npgsql (`PostgreSQL` en Supabase), `EFCore.NamingConventions` (snake_case), Swagger, Rate Limiting (`auth-login`, `public-inquiries`), Health Checks (`/health`, `/health/ready`).
- **Frontend Web:** ASP.NET Core MVC (Razor Views + Blazor Server parcial), Bootstrap 5, jQuery, `RealEaseApiClient` (cookie HttpOnly + reenvío de Bearer token).
- **Autenticación:** Supabase Auth (`SupabaseBearerHandler` en API + Cookie auth en Web). Roles de BD `guest` / `host` / `administrator` normalizados a `client` / `agent` / `admin` mediante `UserRoles`.
- **Tests y CI:** xUnit (`RealEase.Tests`) y GitHub Actions (`.github/workflows/ci.yml`).

## Comandos
```powershell
dotnet restore RealEase.sln
dotnet format analyzers RealEase.sln --verify-no-changes --severity error --no-restore
dotnet build RealEase.sln --configuration Release --no-restore
dotnet test RealEase.sln --configuration Release --no-build --no-restore
dotnet list RealEase.sln package --vulnerable --include-transitive
```

## Estructura
- `RealEase.Domain/` — entidades, constantes y reglas de estado (`UserRoles`, `ContractStatuses`, `PaymentStatuses`, `VisitStatuses`, `InquiryStatuses`, `PropertyStatuses`).
- `RealEase.Persistence/` — `RealEaseDbContext`, `DatabaseConnection` y migraciones EF Core.
- `RealEase.Infraestructure/` — `RealEase.Infrastructure.csproj` (`UnitOfWork`, `BaseRepository`, repositorios concretos e interfaces). *Nota: conservar el nombre de carpeta `RealEase.Infraestructure` para no romper referencias.*
- `RealEase.Application/` — DTOs con `DataAnnotations` y servicios de negocio (`UserService`, `PropertyService`, `ContractService`, `PaymentService`, `VisitService`, `AgentInquiryService`, `AuthService`).
- `RealEase.API/` — controladores REST, `SupabaseBearerHandler`, rate limiting, health checks.
- `RealEase.Web/` — vistas MVC, controladores Web y `RealEaseApiClient`.
- `RealEase.Tests/` — pruebas unitarias xUnit.
- `sql/` — scripts SQL aditivos de referencia para Supabase.

## Reglas que siempre aplican
- **No romper lo que ya funciona:** cambios mínimos y localizados; verificar modelos Razor (`@model`) y flujos de API antes de editar vistas.
- **Capa Web vía API:** `RealEase.Web` consume `RealEase.API` exclusivamente a través de `RealEaseApiClient` (incluyendo validación de sesión con `GET /api/Auth/me`) y **nunca** referencia `RealEase.Persistence` ni `RealEaseDbContext`.
- **Seguridad:**
  - Nunca commitear `ConnectionStrings__DefaultConnection`, `Supabase__Url`, `Supabase__Key` ni `Supabase__ServiceRoleKey` en `appsettings*.json`; usar User Secrets o variables de entorno. (`Supabase:ServiceRoleKey` es opcional y habilita el cambio directo de contraseñas desde el panel Admin.)
  - Validar `Url.IsLocalUrl` en cualquier redirección (`returnUrl`) y usar `textContent` (no `.innerHTML`) al renderizar errores o datos dinámicos en vistas.
  - Mantener `AntiForgeryToken` en formularios POST/PUT/DELETE y rate limiting en endpoints `[AllowAnonymous]`.
- **Tests obligatorios:** toda regla nueva o corrección lleva test en `RealEase.Tests`; correr `build` (0 errores, 0 warnings) + `dotnet format analyzers` + `dotnet test` antes de cerrar.
- **Git Flow:** ramas `main`, `dev`, `feature/*`, `release/*`, `hotfix/*`; nunca trabajar directo en `main` ni `dev`. Commits con Conventional Commits.

## Particularidades de este proyecto
- Para usar RealEase como plantilla de Arquitectura Limpia .NET en proyectos nuevos, consultar únicamente el commit histórico `98ba728`, no el estado actual.
- La conexión a Supabase en desarrollo (solo necesaria en `RealEase.API`) usa `Database:PortOverride` (puerto `6543`, pooler) y `Database:DisableClientPooling`; ver `RealEase.API/appsettings.Development.example.json`.
- `SupabaseBearerHandler` cachea tokens validados durante 30 s por hash SHA-256 (`ITokenValidationCache`) e invalida por `userId` al editar o eliminar usuarios en `UsersController`.
