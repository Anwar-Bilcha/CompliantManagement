# Database migrations

The database schema is managed with EF Core migrations. There are two schemas and three supported providers:

| Schema | Context | Holds | History table |
|---|---|---|---|
| Platform | `PlatformDbContext` | tenants, configuration versions, platform administrators, refresh tokens, platform audit | `__PlatformMigrationsHistory` |
| Tenant | `TenantDbContext` | users, roles, permissions, complaints and cases, evidence metadata, notifications, audit | `__TenantMigrationsHistory` |

Migrations are provider-specific, so each provider has its own project: `src/backend/Gcmp.Migrations.Sqlite`, `Gcmp.Migrations.SqlServer` and `Gcmp.Migrations.PostgreSQL`, each with a `Platform/` and a `Tenant/` folder. The API references all three and loads the one matching `Database:Provider`.

The tenant schema is applied to every tenant database: the shared database (`ConnectionStrings:TenantShared`) and each dedicated database named by a tenant's `connectionStringName`. Because the two schemas have separate history tables, an operator can also put the platform and tenant schemas in one physical database.

## Changing the schema

1. Change the entity or its mapping (`Gcmp.Domain/Entities.cs`, `Gcmp.Infrastructure/Persistence/DbContexts.cs`).
2. Add a migration for **every** provider in one step:

   ```powershell
   ./scripts/add-migration.ps1 -Name AddDocumentTemplates -Context Tenant
   ./scripts/add-migration.ps1 -Name SomethingInBoth -Context Platform,Tenant
   ```

   The script restores the pinned `dotnet-ef` tool (`dotnet-tools.json`), builds once and runs `dotnet ef migrations add` for each provider. No database server is needed.
3. Review the generated code. EF Core turns a rename into drop + add, so edit the migration to use `RenameColumn` / `RenameTable` (or a data-copy step) wherever data must survive.
4. Run the tests. `MigrationTests.Every_provider_has_migrations_matching_the_model` fails if any provider is missing a migration for a model change.

To undo the last migration before it is committed, run `dotnet ef migrations remove` against each migrations project (`--project` and `--startup-project` both set to it). That command checks whether the migration was applied, so set `GCMP_DESIGN_CONNECTION` to a reachable development database, or pass `--force`.

## Applying migrations

| Setting / command | Use |
|---|---|
| `Database:AutoMigrate = true` (default) | The API applies pending migrations at start-up and when a tenant is onboarded. Suitable for development and single-server deployments where the application's database account may change the schema. |
| `Gcmp.Api --migrate` | Applies pending migrations to the platform database, the shared tenant database and every dedicated tenant database (those of registered tenants and of packages in `configuration/tenants` that will be imported), then exits with code 0, or 1 if any database failed. It uses the same configuration (connection strings, provider) as the API, so run it from the deployment pipeline before starting the new version. |
| `Database:AutoMigrate = false` | The API never changes the schema. It refuses to start if the platform database has pending migrations, and logs a tenant database that is behind as unavailable. Use it with `--migrate` (or SQL scripts) when the application's own database account has no DDL rights. Before onboarding a tenant with a dedicated database through the platform pages, prepare that database: apply the tenant SQL script to it, or put the tenant's package in `configuration/tenants` and run `--migrate`. |
| SQL scripts (SQL Server, PostgreSQL) | For DBAs who review SQL before it runs: `dotnet ef migrations script --idempotent --project src/backend/Gcmp.Migrations.SqlServer/Gcmp.Migrations.SqlServer.csproj --startup-project src/backend/Gcmp.Migrations.SqlServer/Gcmp.Migrations.SqlServer.csproj --context TenantDbContext -o tenant.sql` (likewise `PlatformDbContext`, and the PostgreSQL project). Run the tenant script against every tenant database. EF Core cannot produce idempotent scripts for SQLite, which is meant for development only. |

Concurrent instances are safe: EF Core takes a database lock while migrating.

## Databases created before migrations

Builds before migrations were introduced created databases with `EnsureCreated`, which leaves no history table. On the first start (or `--migrate`), such a database is checked against the first migration: if every table and column of that migration exists, the migration is recorded as applied and the data is kept. The log says so with a warning. If the schema does not match (for example a database created before role management), the API refuses to use it and names the missing tables. Back it up and recreate it.

## Testing against SQL Server or PostgreSQL

The integration tests use temporary SQLite files by default. To run the whole suite against a server, set two environment variables. The connection string's database name must be the placeholder `{database}`; the tests create uniquely named databases and drop them afterwards. The account needs permission to create databases.

```powershell
$env:GCMP_TEST_PROVIDER = 'SqlServer'
$env:GCMP_TEST_CONNECTION = 'Server=localhost;Database={database};Integrated Security=true;TrustServerCertificate=true'
# or: 'PostgreSQL' and 'Host=localhost;Username=postgres;Password=...;Database={database}'
cd tests/backend/Gcmp.Tests; dotnet test
```

All tests passed against SQLite, SQL Server 2022 and PostgreSQL 18 when migrations were introduced.
