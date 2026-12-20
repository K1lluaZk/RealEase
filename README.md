# RealEase
RealEase is a comprehensive real estate management platform that simplifies the listing of properties, scheduling of visits, rental contract administration, and rent payment processing.

## Features

### Property Listings: Allows real estate agents to list properties with detailed descriptions and images.

### Visit Scheduling: Efficiently manages property visit appointments.

### Contract Management: Generates and stores rental contracts securely.

### Rent Payments: Manages rental payments and keeps track of all transactions.

### filters: The filter allows users to search and retrieve specific user data based on provided criteria, such as name or role, helping to quickly find relevant records.

## Tech Stack

- **Language:** C# (.NET 11)
- **Backend:** ASP.NET Core Web API (`RealEase.API`)
- **Frontend:** ASP.NET Core MVC with Razor views and Bootstrap 5 (`RealEase.Web`)
- **Database:** PostgreSQL hosted on Supabase, accessed with EF Core + Npgsql
- **Authentication:** Supabase Auth

## Installation and Usage

1. Clone the repository:

   ```bash
   git clone https://github.com/K1lluaZk/RealEase.git
   ```

2. Configure secrets with [user secrets](https://learn.microsoft.com/aspnet/core/security/app-secrets) (recommended) or with a local `appsettings.Development.json`, which is ignored by git. Copy `appsettings.Development.example.json` in each project as a starting point.

   ```bash
   cd RealEase.API
   dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Host=<host>;Port=5432;Database=postgres;Username=<user>;Password=<password>;SSL Mode=Require"
   dotnet user-secrets set "Supabase:Url" "https://<project>.supabase.co"
   dotnet user-secrets set "Supabase:Key" "<anon/publishable key>"

   cd ../RealEase.Web
   dotnet user-secrets set "ConnectionStrings:DefaultConnection" "<same connection string>"
   ```

3. Apply the marketplace changes to the existing Supabase database (see *Public property browsing* below).

4. Run both projects (API on `http://localhost:5035`, Web on `http://localhost:5259`). In VS Code use the **Iniciar Todo (API + Web)** launch configuration; in Visual Studio start both projects.

> **Note:** the EF Core migrations only contain the marketplace changes. The base tables (`users`, `properties`, `visits`, `contracts`, `payments`) already exist in Supabase and are not created by `dotnet ef database update`.

### Docker

```bash
docker build -t realease-api .
docker build -f Dockerfile.web -t realease-web .
```

Pass the configuration as environment variables (`ConnectionStrings__DefaultConnection`, `Supabase__Url`, `Supabase__Key` for the API; `ConnectionStrings__DefaultConnection` and `Api__BaseUrl` for the Web app). The API exposes `GET /health` for health checks.

## API Documentation (Preview)

The API follows RESTful principles and uses DTOs (Data Transfer Objects) for communication.

## Authentication and roles

Sign-in uses the existing Supabase Auth account. The Web app keeps the session in a protected, HttpOnly cookie and forwards the access token server-to-server; the API validates the token with Supabase and checks the matching active user profile before authorizing a request.

The application maps the existing stored roles to its access roles without changing the database enum:

- `guest` → `client`: browse properties, schedule visits, and view their own visits, contracts, and payments.
- `host` → `agent`: publish and manage their own properties, manage visits for those properties, handle the inquiries assigned to them, and manage contracts assigned to them; agents cannot delete contracts or change contract approval status.
- `administrator` → `admin`: manage all records and assign supported roles.

Accounts must already exist in Supabase Auth and have a matching active user profile. Provision the first administrator through a trusted administrative process; the public login does not create accounts or grant roles. Contract approval remains restricted until a trusted payment-verification flow is implemented.

Both `RealEase.Web` and `RealEase.API` require `ConnectionStrings:DefaultConnection`. Configure it as the `ConnectionStrings__DefaultConnection` environment variable with a PostgreSQL key/value connection string for Supabase, for example `Host=<host>;Port=5432;Database=<database>;Username=<user>;Password=<password>;SSL Mode=Require`. Do not use a `postgres://` URL or commit credentials to `appsettings.json`.

`RealEase.Web` uses `http://localhost:5035/` for the API when running in Development, matching the API's local launch profiles. In other environments, set `Api__BaseUrl` to the HTTPS base URL of `RealEase.API`.

### Public property browsing

The customer pages separate properties for sale from rentals. Apply the additive marketplace migration in `sql/20261114_customer_marketplace.sql` (or the matching EF Core migration) before deploying the updated API and Web app. Existing properties default to rentals to preserve their current behavior. Set `listing_type` to `sale` and provide `sale_price` for sale listings; add each listing's city. For location-based seller inquiries, set each agent's `service_area` to one or more comma-separated city/area names that match the location entered by customers. Rental inquiries are routed to the agent assigned as the property's owner when that user has the agent role.

## Endpoints

Swagger UI is available at `/swagger` in Development. Use **Authorize** with the access token returned by `POST /api/Auth/login` to call protected endpoints.

| Area | Endpoints | Access |
| --- | --- | --- |
| Auth | `POST /api/Auth/login` | Public |
| Properties | `GET /api/Properties`, `GET /api/Properties/{id}`, `GET /api/Properties/filter` | Public |
| Properties | `GET /api/Properties/mine` | Agent |
| Properties | `GET /api/Properties/manage`, `GET /api/Properties/manage/{id}` | Admin (agents: only their own by id) |
| Properties | `POST`, `PUT`, `DELETE /api/Properties` | Admin, or an agent for their own properties |
| Agent inquiries | `POST /api/AgentInquiries` | Public (rate limited) |
| Agent inquiries | `GET /api/AgentInquiries?status=`, `PUT /api/AgentInquiries/{id}/status` | Agent (own inquiries) or Admin |
| Visits | `GET`, `GET /{id}`, `GET /filter`, `POST`, `PUT`, `DELETE /api/Visits` | By role (see *Authentication and roles*) |
| Contracts | `GET`, `GET /{id}`, `GET /clients`, `POST`, `PUT`, `DELETE /api/Contracts` | By role |
| Payments | `GET`, `GET /{id}`, `POST`, `PUT`, `DELETE /api/Payments` | Read by role, write Admin |
| Users | `GET`, `GET /{id}`, `GET /filter`, `POST`, `PUT`, `DELETE /api/Users` | Admin |

Allowed statuses:

- Inquiries: `pending`, `contacted`, `scheduled`, `closed`.
- Visits: `pending`, `confirmed`, `completed`, `cancelled`. Visits must be in the future and at least one hour apart from other active visits to the same property.

## Local database and diagnostics

Configure `ConnectionStrings:DefaultConnection` using .NET User Secrets for both
RealEase.API and RealEase.Web in Development. Use the connection details shown
in your Supabase dashboard. If you need to override the port without changing
the connection string, set `Database:PortOverride` in development configuration
or `Database__PortOverride` in the environment. The local development files
use port 6543 for the transaction pooler. Remove the override when using a
different connection mode.

The API exposes `/health` for liveness and `/health/ready` for PostgreSQL
connectivity. Login logs include separate timings for Supabase Auth and the
local user lookup. Avoid committing credentials and rotate any that have
previously been shared.

Run `dotnet test RealEase.sln` to execute the automated tests. CI also runs
code analyzers and builds the solution.

## Contributing

Contributions are welcome! If you’d like to help improve RealEase, please:

1 - Fork the repo.

2 - Create a new branch.

3 - Make your changes and test them.

4 - Open a pull request with a clear explanation.

## License
This project is licensed under the MIT License. See the LICENSE file for details.

## Updates may be made in the future.
