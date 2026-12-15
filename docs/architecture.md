# Architecture

GCMP is a **configuration-driven, multi-tenant modular monolith**: one .NET 10 backend and one React SPA serve every customer. Customer-specific behaviour lives only in versioned tenant configuration packages under `configuration/tenants/<tenant-id>/`.

```
┌──────────────────────────── React + TypeScript SPA / PWA (src/frontend) ───────────────────────────┐
│ design system · shared listing/forms · workflow panel · i18n (en/am/om) · tenant branding            │
└───────────────▲──────────────────────────────────────────────────────────────────────────────────────┘
                │ REST /api/v1 (docs/api-contract.md) · X-Tenant-Id · Accept-Language · Bearer JWT
┌───────────────┴──────────── Gcmp.Api (ASP.NET Core) ──────────────────────────────────────────────────┐
│ JWT auth · TenantResolutionMiddleware · rate limiting · problem details · security headers · thin    │
│ controllers                                                                                           │
├──────────────────────────── Gcmp.Application ──────────────────────────────────────────────────────────┤
│ Complaints · Workflow engine · Tasks · Panels · Evidence · Notifications · Reporting · Administration │
│ · Platform/tenant provisioning · Identity (UserContext, permissions) · Localization                  │
├──────────────────────────── Gcmp.Configuration ────────────────────────────────────────────────────────┤
│ typed config model · loader · validator · declarative rule engine · diff · language fallback         │
├──────────────────────────── Gcmp.Domain / Gcmp.SharedKernel ───────────────────────────────────────────┤
│ generic entities (no customer-specific tables) · errors · paging · Ethiopian calendar                 │
├──────────────────────────── Gcmp.Infrastructure ───────────────────────────────────────────────────────┤
│ EF Core (SQLite / SQL Server / PostgreSQL) · tenant DbContext with isolation · shared or dedicated DB │
│ · JWT · PBKDF2 passwords · file storage · PDF (QuestPDF) & XLSX (ClosedXML) · SMS/email adapters ·   │
│ background workers (delivery retries, SLA monitor)                                                    │
└────────────────────────────────────────────────────────────────────────────────────────────────────────┘
```

## Key design decisions

| Concern | Decision |
|---|---|
| Customer independence | No tenant ids, names, categories, workflows, legal references or message texts in code. A tenant is onboarded by importing/creating a configuration package (`PlatformTenantService.CreateAsync`, `TenantProvisioningService`). |
| Tenant resolution | Authenticated: the token's `tenant` claim (a different `X-Tenant-Id` → 403). Anonymous: `X-Tenant-Id`, host mapping from `tenant.json#hosts`, or the development default. |
| Tenant isolation | Enforced in `TenantDbContext`: global query filter on every tenant-owned entity, automatic `TenantId` stamping, and any write to another tenant's row aborts the unit of work. Platform administrators are rejected on tenant endpoints. |
| Deployment strategies | Strategy A (shared database) and Strategy B (dedicated database per tenant) are selected per tenant (`tenant.json#deploymentMode`, `connectionStringName`). Connection strings live only in secure configuration. The demo municipality runs on a dedicated database. |
| Schema migrations | EF Core migrations per provider (`Gcmp.Migrations.Sqlite` / `.SqlServer` / `.PostgreSQL`), with separate history tables for the platform and tenant schemas. Applied at start-up (`Database:AutoMigrate`) or out of band (`Gcmp.Api --migrate`, SQL scripts); the tenant schema is applied to the shared and every dedicated database. See [database-migrations.md](database-migrations.md). |
| Configuration lifecycle | Draft → Validated → Pending approval → Approved → Active → Archived, with validation before submit and activation, a diff against the active version, and four-eyes approval (author ≠ approver). |
| Historical integrity | Every complaint stores the configuration version it started with (`ConfigurationVersionId`); its workflow, labels and rules are always evaluated against that pinned version, so configuration changes apply to new cases only. |
| Workflow engine | Generic interpreter of `workflows.json`: stages, transitions, roles, optional permission, declarative conditions, required inputs, checklists, assignment/decision/appeal/panel effects, `$previous` return, SLA tasks and notifications. Users can only change status through permitted transitions. |
| Rules | A controlled declarative rule engine (`all/any/not/field-op-value`, fixed operators). No scripts, expressions, SQL or code from configuration. |
| Input safety | Categorical values must come from lookups (`LookupService`) and are re-validated server-side (`OptionValidator`). `FieldValidator` enforces required/length/pattern/range/date rules, drops hidden fields and sanitises text while keeping any script (Ethiopic, Latin, Arabic…). |
| Authorization | Permissions are resolved per request from the user's roles and the tenant's `permissions.json`, restricted to the platform permission catalog. Case-level access (`CaseAccessService`) adds need-to-know scope (tenant / unit / assigned / own) and confidentiality. |
| Notifications | Tenant-managed plain-text templates with placeholders; the platform renders email HTML. Sensitive placeholders are blocked per channel. Every dispatched message stores the exact rendered text. External channels are delivered by a retrying background worker. |
| Delivery integrations | Email (SMTP via MailKit) and SMS (AfroMessage, Twilio, Africa's Talking, custom HTTP) are chosen per tenant: tenant setting → platform default → tenant package (`integrations.json` + `Secrets:*`) → development log. Platform administrators manage them at `/platform/integrations`; secrets are write-only and encrypted with Data Protection. Permanent failures stop retries; provider message ids are stored. See [notifications.md](notifications.md). |
| Evidence | Allow-listed types verified by content signature, size limits, SHA-256 at upload, read-only originals in tenant-namespaced storage, integrity re-check and access log on every download. |
| Exports | Server-side PDF and genuine XLSX over the full filtered + sorted result (or the current page), within the caller's permissions. Bundled OFL fonts render Ethiopic script. |

## Request flow (workflow action)

1. `POST /api/v1/complaints/{id}/actions/{code}` with `expectedStage`, values, checklist answers and `X-Idempotency-Key`.
2. Middleware authenticates, resolves the tenant from the token and sets the tenant context.
3. `CaseService` loads the case through `CaseAccessService` (404 if not visible), loads the **pinned** configuration and calls `WorkflowEngine.ExecuteAsync`.
4. The engine re-checks availability (roles, permission, condition, task ownership), validates input and checklist, applies effects, completes/creates tasks with SLA deadlines, records an immutable `CaseEvent`, audits and raises notifications — all in one transaction with optimistic concurrency.

## What is intentionally not in code

Institution names and branding, organizational hierarchy, categories and dynamic fields, workflows, legal references and checklists, appeal levels and panel rules, roles and permission assignments, SLA targets and calendars, notification events/recipients/texts, document templates, dashboards and report selection, navigation order and labels, reference lists, number formats.

## Known limitations / next steps

* OTP verification and citizen self-registration, MFA, watermarked working copies, QR verification and document (letter) generation are modelled in configuration but not yet implemented.
* SMS/email providers: `log`, `smtp` and a generic `http` SMS gateway adapter; production gateways need their secrets configured.
* The QuestPDF Community licence applies to organisations below the revenue threshold of its licence terms; procurement should confirm licensing (the exporter is isolated behind `IExportService`).
