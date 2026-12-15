# Grievance and Complaint Management Platform (GCMP)

A customer-independent, multi-tenant grievance and complaint management platform: one .NET 10 backend and one React + TypeScript SPA/PWA serve every institution. Each tenant's identity, organization, categories, workflows, legal references, appeal and panel rules, roles, SLA calendars, notification texts, dashboards and branding come from a **versioned, validated configuration package**. Nothing customer-specific is in the code.

The Harari People's National Regional State Office of the Attorney General is configured as the first tenant (`configuration/tenants/harari-ag`). A fictional second tenant (`demo-municipality`) with a completely different structure, workflow, language set, calendar and a **dedicated database** demonstrates customer independence.

| Document | Content |
|---|---|
| [docs/architecture.md](docs/architecture.md) | Architecture, design decisions, known limitations |
| [docs/configuration-guide.md](docs/configuration-guide.md) | How tenant configuration works and how to change it safely |
| [docs/api-contract.md](docs/api-contract.md) | REST API contract between frontend and backend |
| [docs/database-migrations.md](docs/database-migrations.md) | Schema changes, applying migrations in deployments, testing on SQL Server / PostgreSQL |
| [docs/notifications.md](docs/notifications.md) | Notification events, templates, and the email / SMS integrations managed by platform administrators |
| [src/frontend/README.md](src/frontend/README.md) | Frontend structure and conventions |

## Repository layout

```
configuration/
  platform/            platform catalogs: languages, modules/features, permissions, security defaults, notification events & placeholders
  tenants/<id>/        one configuration package per tenant (imported on first start)
  templates/<code>/    starting configurations for onboarding new tenants
  dev-seed/            development-only demo users
src/backend/           .NET 10 modular monolith (Gcmp.Api, .Application, .Configuration, .Domain, .Infrastructure, .SharedKernel)
                       and EF Core migrations per provider (Gcmp.Migrations.Sqlite / .SqlServer / .PostgreSQL)
scripts/               add-migration.ps1 (adds a migration for every provider)
src/frontend/          React 19 + TypeScript SPA/PWA (Vite)
tests/backend/         xUnit unit + in-process API integration tests
docs/
```

## Quick start (development)

Prerequisites: .NET SDK 10, Node.js 22+.

```bash
# 1. Backend — http://localhost:5080 (SQLite databases are created and migrated under ./data on start)
cd src/backend/Gcmp.Api
dotnet run

# 2. Frontend — http://localhost:5173 (proxies /api to the backend)
cd src/frontend
npm install
npm run dev
```

Open http://localhost:5173/?tenant=harari-ag (or `?tenant=demo-municipality`). The tenant is remembered for the browser session.

On first start the backend imports every package in `configuration/tenants`, creates the shared and dedicated tenant databases, seeds demo users and some sample complaints derived from each tenant's own configuration.

### Development accounts

Password for every development account: `Gcmp!Dev2026` (set in `appsettings.Development.json`; seeding is disabled outside Development).

| Tenant | User name | Role |
|---|---|---|
| harari-ag | `registry` | Registry officer (registers and classifies) |
| harari-ag | `office.head` | Complaint office head (assigns, supervises) |
| harari-ag | `investigator`, `investigator2` | Investigators |
| harari-ag | `reviewer` | Legal reviewer |
| harari-ag | `deputy` | Deputy Attorney General (approves decisions) |
| harari-ag | `ag` | Attorney General (appeals, final decisions, approves configuration) |
| harari-ag | `panel.chair`, `panel.member1`…`panel.member4` | Review panel |
| harari-ag | `ethics`, `auditor`, `admin` | Ethics officer, legal auditor, tenant administrator |
| demo-municipality | `desk`, `roads`, `sanitation`, `supervisor`, `admin` | Service desk, field officers, supervisor, administrator |
| platform | `platform.admin` (at `/platform/login`) | Platform administrator: manages tenants and the email / SMS integrations, cannot see case records |

To start over, stop the backend and delete the `data/` folder.

## Tests

```bash
cd tests/backend/Gcmp.Tests && dotnet test     # 95 tests: configuration validation, rule engine, SLA calendar,
                                               # Ethiopian calendar, panels, notifications, email (real MailKit
                                               # against an in-process SMTP server) and SMS gateways, evidence,
                                               # tenant isolation, sessions, role management, migrations, and full
                                               # API lifecycle integration tests (SQLite by default; SQL Server and
                                               # PostgreSQL via GCMP_TEST_PROVIDER, see docs/database-migrations.md)
cd src/frontend && npm test -- --run           # 40 tests: validation, rules, dependent dropdowns, permission picker, integrations page, API client, i18n parity, app smoke
cd src/frontend && npm run typecheck && npm run build
```

`ShippedConfigurationTests` validates every package under `configuration/tenants` and `configuration/templates`, so an invalid configuration cannot be merged unnoticed.

## Production notes

* **Secrets** never live in tenant configuration or the repository. Provide `Jwt:SigningKey` (≥ 32 bytes), connection strings (`Platform`, `TenantShared`, and one per dedicated tenant database) and any package-level provider secrets (`Secrets:<secretRef>:*`) through environment variables, user secrets or a vault-backed configuration provider. The API refuses to start without a signing key.
* **Email and SMS**: platform administrators set the mail server and SMS gateway (AfroMessage, Twilio, Africa's Talking or any HTTP API) at `/platform/integrations`, as a platform default and per tenant. Their secrets are encrypted with ASP.NET Core Data Protection: keep `DataProtection:KeysPath` on persistent, shared, backed-up storage and protect the keys at rest. See [docs/notifications.md](docs/notifications.md).
* **Database**: `Database:Provider` = `Sqlite` | `SqlServer` | `PostgreSQL` (SQLite for development only). The schema is managed with EF Core migrations. By default the API applies them at start-up. Where the application's database account must not change the schema, set `Database:AutoMigrate` to false and run `Gcmp.Api --migrate` (or the generated SQL scripts) during deployment. See [docs/database-migrations.md](docs/database-migrations.md).
* **Hosting the SPA**: `npm run build` and copy `src/frontend/dist/*` to `src/backend/Gcmp.Api/wwwroot/`; the API then serves the SPA with client-side route fallback and a strict Content-Security-Policy.
* **Tenant hosts**: map host names to tenants with `tenant.json#hosts` (e.g. `complaints.institution.gov`), so the public portal needs no `?tenant=` parameter.
* Keep `Seed:Enabled` false and `Tenancy:DevelopmentDefaultTenant` empty outside development.

## Status

Implemented and verified end to end (backend API tests, live API checks and a browser run of the SPA against the live backend): public portal (submission with dynamic fields, anonymous/confidential intake, attachments, tracking, responding to information requests), registry, configurable workflow engine with task inbox and SLA deadlines, checklists, review panels (COI, independent votes, majority, dissent), decisions and appeals, evidence integrity, in-app/SMS/email notifications for every workflow event with the plain-text template editor, email over SMTP and SMS through AfroMessage, Twilio, Africa's Talking or a custom HTTP gateway (configured by platform administrators, with connection checks and test messages), dashboards and reports with PDF/XLSX export, user administration, role management (roles built from the seeded permission catalog, grouped by module in the user's language), versioned configuration with validation, diff and four-eyes approval, audit trail, platform tenant onboarding from templates, English/Amharic/Afaan Oromoo UI with Ethiopian calendar support, PWA shell, EF Core migrations for SQLite, SQL Server and PostgreSQL (the full test suite passes on all three).

Not yet implemented: OTP / citizen self-registration, MFA, document (letter/receipt) PDF generation from document templates, QR verification, watermarked evidence copies. Amharic and Afaan Oromoo translations and the Harari legal references are marked for review by the institution. See [docs/architecture.md](docs/architecture.md#known-limitations--next-steps).

## Licences of bundled third-party assets

* Noto Sans and Noto Sans Ethiopic fonts (`src/backend/Gcmp.Infrastructure/Fonts`): SIL Open Font License 1.1 (`OFL.txt`).
* QuestPDF is used under its Community licence; confirm the licence terms apply to the operating organisation (the PDF exporter is isolated behind `IExportService`).
