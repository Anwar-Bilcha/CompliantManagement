# GCMP Frontend

React 19 + TypeScript single-page application and PWA for the multi-tenant Grievance and Complaint Management Platform.
It implements `GrievanceAndComplaintMS-frontendspec.md` against the binding API contract in [`docs/api-contract.md`](../../docs/api-contract.md).

## Run

```bash
npm install
npm run dev        # http://localhost:5173 — proxies /api to the backend at http://localhost:5080
npm test -- --run  # unit + integration tests (vitest, jsdom)
npm run typecheck  # tsc project references (app, tests, vite config)
npm run build      # typecheck + production build with service worker (dist/)
npm run preview    # serve dist/ locally
```

Choose a tenant in development with `?tenant=<id>` (e.g. `http://localhost:5173/?tenant=harari-ag`); it is remembered for the browser session.
Without it the backend resolves the tenant from the host name or its development default.
Platform administration lives at `/platform/login`.

## Structure

```
src/
  app/            App, router (lazy routes), providers, layouts (AppShell, public, auth, platform), guards
  core/
    api/          fetch client (tenant/language/auth/idempotency headers, refresh-once), contracts.ts, transfers
    auth/         AuthProvider (access token in memory, HttpOnly refresh cookie), token store
    authorization/PermissionGuard (presentation only — the backend authorizes everything)
    configuration/TenantProvider (tenant resolution + branding), theme, useClientConfig
    localization/ i18next setup (en bundled, am/om lazy-loaded), LocaleProvider, Intl formatters
    notifications/Toasts
    error-handling/ErrorBoundary, error → localized message mapping
    offline/      online status + offline banner
  design-system/  tokens, typography, themes (contrast-safe branding), components, patterns, CSS
  shared/
    components/   StandardListing (+ DataTable, FilterPanel, ExportMenu, Pagination…), FormBuilder,
                  SelectField/Combobox, FileUploader, WorkflowActionPanel, WorkflowTimeline, TaskInbox,
                  NotificationCenter
    hooks/        listing URL state, form state, lookups, media queries, return paths
    validation/   central validation engine mirroring backend error codes
    utilities/    rule evaluation, paths, uploads
  features/       auth, dashboard, public-portal, assignments, complaints, case-management, evidence,
                  reviews, reports, notifications, administration/*, platform, errors
  locales/        en / am / om resources (identical key sets, enforced by tests)
  pwa/            service-worker registration with user-controlled updates
```

## Conventions

- **One of everything.** Every listing uses `StandardListing`; every form uses `FormBuilder` + `useFormState`; every status uses `StatusBadge`. Feature modules never define their own visual patterns.
- **No free text for categorical data.** Categorical fields render `SelectField` (native select, checkbox group or ARIA combobox) fed by `/lookups`. The combobox only submits selected option values.
- **Validation** runs client-side through `shared/validation/engine.ts` (same codes as the backend) and server errors (`ApiProblem.errors`) are mapped back onto fields. The backend remains authoritative.
- **No hardcoded user-facing text.** Every string comes from `locales/*/common.json`; tenant terminology overrides `terms.*`. A test fails if a literal `t('key')` is missing from `en` or if `am`/`om` drift from `en`.
- **Logical CSS properties only** (`margin-inline-start`, `inset-inline-end`, …). `dir`, `lang` and `data-script` are set on `<html>` from the active language, so RTL languages work without UI changes.
- **Design tokens** in `design-system/tokens/tokens.css`. Tenant branding may override only the brand colours; colours failing WCAG AA contrast against white are darkened automatically.
- **Listing state in the URL** (search, filters, multi-sort, page, page size) so back-navigation and deep links restore it. Preferred page size is saved via `PUT /me/preferences`.
- **Workflow changes only through workflow actions** returned by the backend for the current user; forms send `expectedStage` and an idempotency key, and 409 responses reload the case.
- **Security**: access token kept in memory only, refresh token is an HttpOnly cookie, evidence is fetched as blobs with the bearer token (never token-in-URL), email previews render in a fully sandboxed iframe, return URLs are restricted to same-app paths.
- **PWA**: only the app shell and static assets are precached; `/api/*` is `NetworkOnly`. Sensitive data is never cached and workflow actions are never queued offline. Updates are applied only when the user chooses.
