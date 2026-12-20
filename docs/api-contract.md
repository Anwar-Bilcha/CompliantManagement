# GCMP REST API Contract (v1)

This is the binding contract between `src/frontend` and `src/backend`. Both sides implement exactly these shapes.
All JSON is camelCase. All timestamps are ISO-8601 UTC strings (`2026-03-14T08:30:00Z`); date-only values are `YYYY-MM-DD`.

## Conventions

### Headers (sent by the frontend on every request)

| Header | Value |
|---|---|
| `X-Tenant-Id` | Resolved tenant id (e.g. `harari-ag`). Omitted only for the very first `GET /api/v1/public/tenant` call, which lets the backend resolve the tenant from host or development default. |
| `Accept-Language` | Active UI language code (`en`, `am`, `om`, `har`). The backend resolves every configured label (categories, statuses, workflow actions, fields…) into this language using the tenant's fallback chain, so DTO `label` values are plain strings. |
| `Authorization` | `Bearer <accessToken>` for authenticated calls. |
| `X-Idempotency-Key` | Random UUID on every submission (complaint submit, workflow action) to prevent duplicate submissions. Retries reuse the same key. |

The refresh token is an HttpOnly cookie (`gcmp_rt`, path `/api/v1/auth`) — the frontend never sees it. The access token is kept **in memory only** (not localStorage).

The backend rejects authenticated requests whose `X-Tenant-Id` differs from the token's tenant claim (403, code `tenant.mismatch`).

### Common types

```ts
export type Tone = 'neutral' | 'info' | 'success' | 'warning' | 'danger' | 'accent';

export interface PagedResult<T> { items: T[]; page: number; pageSize: number; totalCount: number; totalPages: number }

export interface CodeLabel { code: string; label: string }
export interface Option { value: string; label: string; parent?: string | null; description?: string | null; tone?: Tone | null }
export interface StatusRef { code: string; label: string; tone: Tone; icon?: string | null }
export interface PriorityRef { code: string; label: string; tone: Tone; rank: number }
export interface UserRef { id: string; name: string }

// RFC 7807 problem details, returned for every 4xx/5xx
export interface ApiProblem {
  type?: string; title: string; status: number; detail?: string;
  code?: string;              // machine code, e.g. 'validation.failed', 'workflow.stale', 'tenant.mismatch'
  traceId?: string;
  errors?: ApiFieldError[];   // present for validation failures (400)
}
export interface ApiFieldError {
  field: string;              // e.g. 'description', 'fields.caseFileNumber', 'values.assignee', 'checklist.parties-heard'
  code: string;               // 'required' | 'minLength' | 'maxLength' | 'pattern' | 'min' | 'max' | 'invalidOption' | 'invalidDate' | 'dateAfter' | 'dateBefore' | 'minItems' | 'maxItems' | 'invalidFile' | 'fileTooLarge' | 'duplicate' | ...
  message: string;            // already localized by the backend
  params?: Record<string, unknown>;
}
```

### Listing query parameters (all listing + export endpoints)

`search`, `sort`, `page` (1-based), `pageSize`, plus endpoint-specific filters.
`sort` is a comma-separated list of `field:asc|desc` (multi-column), e.g. `sort=priority:desc,submittedAt:asc`. Sorting, filtering and paging are always server-side.

### Exports

Every listing has `GET <listing-url>/export?format=pdf|xlsx&scope=all|page&<same filters, sort, page, pageSize>`.
`scope=all` (default) exports the complete filtered + sorted result set (capped by tenant `maxExportRows`); `scope=page` exports only the given page.
Response is a file with `Content-Disposition: attachment; filename="..."`. Exports respect permissions and tenant boundaries.

### Dynamic fields and rules

```ts
export type FieldType = 'text' | 'textarea' | 'number' | 'date' | 'daterange' | 'datetime' | 'select' | 'multiselect'
  | 'checkbox' | 'radio' | 'email' | 'phone' | 'url' | 'file';

export interface FieldDefinition {
  key: string;
  type: FieldType;
  label: string;
  help?: string | null;
  placeholder?: string | null;
  required: boolean;
  minLength?: number | null; maxLength?: number | null;
  min?: number | null; max?: number | null;
  pattern?: string | null; patternMessage?: string | null;
  // categorical fields ALWAYS load options from lookups (never free text)
  options?: { list: string; dependsOn?: string | null; role?: string | null; searchable?: boolean } | null;
  visibleWhen?: RuleCondition | null;   // presentation only; backend re-evaluates and ignores hidden fields
  validation?: { notAfter?: string | null; notBefore?: string | null; minItems?: number | null; maxItems?: number | null } | null;
  // notAfter / notBefore: 'today' or 'field:<key>'
}

export type RuleCondition =
  | { all: RuleCondition[] }
  | { any: RuleCondition[] }
  | { not: RuleCondition }
  | { field: string; op: 'eq' | 'neq' | 'in' | 'notIn' | 'gt' | 'gte' | 'lt' | 'lte' | 'exists' | 'notExists' | 'contains'; value?: unknown };
```

In forms, rule `field` paths are: `fields.<key>` (dynamic field value), `subcategory`, `category`, `complaintType`, `confidentiality`, `values.<key>` (workflow action form values).
`dependsOn` names the sibling field key whose value is passed as `parent` when loading the options; when the parent changes, the child value must be cleared if it is no longer valid.

---

## Public endpoints (no authentication)

### `GET /api/v1/public/tenant` → `PublicTenantProfile`
```ts
export interface LanguageInfo { code: string; name: string; nativeName: string; direction: 'ltr' | 'rtl'; script: string; locale: string; uiFallback: string[] }
export interface PublicTenantProfile {
  tenantId: string; name: string; shortName: string;
  defaultLanguage: string; languages: LanguageInfo[];
  calendar: 'ethiopic' | 'gregory'; timezone: string;
  branding: {
    logoUrl: string | null; faviconUrl: string | null;
    primaryColor: string; secondaryColor: string; accentColor: string; fontFamily: string | null;
    headerTitle: string; headerSubtitle: string | null; footerText: string | null;
    loginTitle: string | null; loginMessage: string | null;
    contact: { address: string | null; phone: string | null; email: string | null; website: string | null };
  };
  publicPortal: { enabled: boolean; anonymousSubmission: boolean; confidentialSubmission: boolean; citizenRegistration: boolean; tracking: boolean; introText: string | null };
  terminology: Record<string, string>;   // e.g. { 'terms.complaint': 'ቅሬታ' }
  configurationVersion: number;
}
```
`logoUrl` / `faviconUrl` point to `GET /api/v1/public/tenant/assets/{file}?tenant=<id>` (usable directly in `<img src>`).

### `GET /api/v1/public/tenant/manifest.webmanifest?tenant=<id>` → tenant-branded PWA manifest.

### `GET /api/v1/public/complaint-form` → `ComplaintFormDefinition`
```ts
export interface CategoryDefinition {
  value: string; label: string; parent: string /* complaintType code */; description: string | null;
  subcategories: Option[];
  fields: FieldDefinition[];            // category-specific fields
  requiredAttachments: Option[];        // evidence types that must be uploaded
}
export interface UploadPolicy { allowedExtensions: string[]; maxFileSizeMb: number; maxFiles: number }
export interface ComplaintFormDefinition {
  complaintTypes: Option[];
  categories: CategoryDefinition[];
  commonFields: FieldDefinition[];
  confidentialityOptions: Option[];     // values: 'public' | 'confidential' | 'anonymous' (filtered by tenant features)
  subject: { minLength: number; maxLength: number };
  description: { minLength: number; maxLength: number };
  upload: UploadPolicy;
  evidenceTypes: Option[];
  intakeChannels: Option[] | null;      // only on the staff form
}
```

### `GET /api/v1/public/lookups/{list}?parent=&search=&page=&pageSize=` → `PagedResult<Option>`
Only lists flagged `public` in reference data plus `complaint-types`, `categories`, `subcategories`, `organization-units`.

### `POST /api/v1/public/complaints` (header `X-Idempotency-Key`) body `ComplaintSubmission` → `201 ComplaintSubmissionResult`
```ts
export interface ComplaintSubmission {
  complaintType: string; category: string; subcategory?: string | null;
  confidentiality: 'public' | 'confidential' | 'anonymous';
  subject: string; description: string;
  fields: Record<string, unknown>;      // dynamic values keyed by field key; dates 'YYYY-MM-DD'; multiselect string[]; checkbox boolean
  complainant?: { fullName: string; phone?: string | null; email?: string | null; preferredLanguage?: string | null } | null; // required unless anonymous
  intakeChannel?: string | null;        // staff endpoint only
}
export interface ComplaintSubmissionResult {
  id: string; referenceNumber: string; trackingCode: string;
  status: StatusRef; submittedAt: string;
  uploadToken: string | null;           // short-lived token to attach files (public portal)
  possibleDuplicate: boolean;
}
```

### `POST /api/v1/public/complaints/{referenceNumber}/attachments` (multipart: `file`, `evidenceType`, `description?`; header `X-Upload-Token`) → `EvidenceItem`

### `POST /api/v1/public/complaints/track` body `{ referenceNumber, trackingCode }` → `PublicTrackingResult`
```ts
export interface PublicTrackingResult {
  referenceNumber: string; status: StatusRef; stage: string; category: string;
  submittedAt: string; lastUpdatedAt: string;
  informationRequested: boolean; requestedInformation: string | null;
  timeline: { at: string; label: string }[];
  decision: { number: string; type: string; decidedAt: string } | null;
}
```

### `POST /api/v1/public/complaints/respond` body `{ referenceNumber, trackingCode, message }` → `PublicTrackingResult`
Allowed only while `informationRequested` is true.

---

## Authentication

| Method | Path | Body | Response |
|---|---|---|---|
| POST | `/api/v1/auth/login` | `{ userName, password }` | `LoginResponse` (sets refresh cookie) |
| POST | `/api/v1/auth/refresh` | – (cookie) | `LoginResponse` |
| POST | `/api/v1/auth/logout` | – | 204 |
| POST | `/api/v1/platform/auth/login` | `{ userName, password }` (no tenant header) | `LoginResponse` for platform administrators |
| GET | `/api/v1/me` | – | `CurrentUser` |
| PUT | `/api/v1/me/preferences` | `{ preferredLanguage?: string; preferredPageSize?: number }` | `CurrentUser` |

```ts
export interface LoginResponse { accessToken: string; expiresAt: string; user: CurrentUser }
export interface CurrentUser {
  id: string; userName: string; fullName: string; email: string | null; phone: string | null;
  tenantId: string | null; isPlatformAdmin: boolean;
  preferredLanguage: string | null; preferredPageSize: number | null;
  roles: CodeLabel[]; permissions: string[]; unit: CodeLabel | null;
}
```
401 → frontend calls `/auth/refresh` once, retries, otherwise routes to login (preserving the return URL).

## Client configuration

### `GET /api/v1/config/client` → `ClientConfiguration`
```ts
export interface NavItem { key: string; label: string; path: string; icon: string; order: number; group: 'main' | 'admin' | 'platform'; badge?: 'tasks' | null }
export interface ClientConfiguration {
  configurationVersion: number;
  modules: string[]; features: Record<string, boolean>;
  navigation: NavItem[];                // already filtered by permissions + enabled modules, sorted by order
  statuses: StatusRef[];                // central status presentation
  priorities: PriorityRef[];
  listing: { pageSizeOptions: number[]; defaultPageSize: number; maxPageSize: number };
  terminology: Record<string, string>;
  calendar: 'ethiopic' | 'gregory'; timezone: string;
}
```
Navigation keys/paths/icons: `dashboard` `/dashboard` `layout-dashboard`; `tasks` `/tasks` `inbox`; `complaints` `/complaints` `file-text`; `reports` `/reports` `bar-chart-3`; `admin-users` `/admin/users` `users`; `admin-roles` `/admin/roles` `key-round`; `admin-configuration` `/admin/configuration` `settings`; `admin-notification-templates` `/admin/notification-templates` `mail`; `admin-audit` `/admin/audit` `shield-check`; `platform-tenants` `/platform/tenants` `building-2`; `platform-integrations` `/platform/integrations` `plug`. Icons are lucide icon names.

## Lookups

### `GET /api/v1/lookups/{list}?parent=&search=&page=&pageSize=&role=` → `PagedResult<Option>`
`list` is any reference-data list code (`priority`, `region`, `woreda`, `closure-reason`, `evidence-type`, `decision-type`, …) or a system source:
`complaint-types`, `categories` (parent = complaint type), `subcategories` (parent = category), `organization-units` (option.parent = parent unit), `users` (assignable active staff; filter `role=`), `roles`, `statuses`, `languages`.
Only active values are returned. Values not in these sets are rejected by the backend on submit (`invalidOption`).

## Complaints and cases

### `GET /api/v1/complaints` → `PagedResult<ComplaintListItem>`
Filters: `status`, `complaintType`, `category`, `priority`, `unit`, `assignedTo` (user id or `me`), `confidentiality`, `submittedFrom`, `submittedTo` (dates), `overdue` (`true`), `open` (`true`).
Sort fields: `referenceNumber`, `submittedAt`, `category`, `status`, `priority`, `assignedUser`, `dueAt`, `unit`, `lastUpdatedAt`.
```ts
export interface ComplaintListItem {
  id: string; referenceNumber: string; subject: string;
  complaintType: CodeLabel; category: CodeLabel; status: StatusRef; priority: PriorityRef;
  confidentiality: 'public' | 'confidential' | 'anonymous';
  assignedUnit: CodeLabel | null; assignedUser: UserRef | null;
  complainantName: string | null;       // null when anonymous or not permitted
  submittedAt: string; lastUpdatedAt: string; dueAt: string | null; isOverdue: boolean;
}
```
### `GET /api/v1/complaints/export` (see Exports)
### `GET /api/v1/complaints/form` → `ComplaintFormDefinition` (staff; includes `intakeChannels`)
### `POST /api/v1/complaints` body `ComplaintSubmission` (+ `intakeChannel`) → `201 ComplaintSubmissionResult` — assisted registration, permission `complaints.create`.

### `GET /api/v1/complaints/{id}` → `ComplaintDetail`
```ts
export interface WorkflowActionDefinition {
  code: string; label: string; outcome: string | null;   // "what happens after I complete it"
  tone: 'primary' | 'secondary' | 'danger' | 'success';
  requiresConfirmation: boolean; confirmationMessage: string | null;
  fields: FieldDefinition[];
  checklist: ChecklistDefinition | null;
  nextStage: CodeLabel | null;
}
export interface ChecklistDefinition {
  code: string; name: string;
  questions: { code: string; text: string; responseType: 'yes-no' | 'yes-no-na' | 'text'; required: boolean; commentRequired: 'never' | 'always' | 'when-no' }[];
}
export interface PanelState {
  id: string; status: 'voting' | 'concluded';
  size: number; majorityRule: string;
  members: { userId: string; name: string; role: 'chair' | 'member'; conflict: 'pending' | 'cleared' | 'conflict'; hasVoted: boolean }[];
  voteOptions: Option[];
  me: { role: 'chair' | 'member'; conflict: 'pending' | 'cleared' | 'conflict'; vote: string | null } | null;
  outcome: CodeLabel | null;
  tally: { option: CodeLabel; count: number }[] | null;   // visible once concluded
  dissentingOpinions: { member: string; vote: string; opinion: string }[] | null;
}
export interface WorkflowState {
  workflowCode: string; workflowName: string;
  stage: CodeLabel; status: StatusRef;
  isFinal: boolean;
  responsible: { role: CodeLabel | null; unit: CodeLabel | null; user: UserRef | null; waitingOn: 'complainant' | null };
  pendingAction: string | null;         // task label for the current stage
  dueAt: string | null; isOverdue: boolean;
  availableActions: WorkflowActionDefinition[];   // only actions the current user may perform now
  panel: PanelState | null;
}
export interface ComplaintDetail {
  id: string; referenceNumber: string; subject: string; description: string;
  complaintType: CodeLabel; category: CodeLabel; subcategory: CodeLabel | null;
  priority: PriorityRef; status: StatusRef;
  confidentiality: 'public' | 'confidential' | 'anonymous';
  intakeChannel: CodeLabel | null;
  submittedAt: string; registeredAt: string | null; closedAt: string | null; lastUpdatedAt: string;
  dueAt: string | null; isOverdue: boolean;
  complainant: { name: string | null; phone: string | null; email: string | null; preferredLanguage: string | null; isAnonymous: boolean; masked: boolean } | null;
  assignedUnit: CodeLabel | null; assignedUser: UserRef | null;
  fields: { key: string; label: string; value: string; type: FieldType }[];   // display values, localized; type 'date' values are ISO YYYY-MM-DD for client-side locale/calendar formatting
  appealLevel: number;
  decisions: { id: string; number: string; type: CodeLabel; summary: string; decidedAt: string; decidedBy: string; appealLevel: number }[];
  workflow: WorkflowState;
  capabilities: { canAddNote: boolean; canAddInternalNote: boolean; canUploadEvidence: boolean; canViewEvidence: boolean };
}
```
### `POST /api/v1/complaints/{id}/actions/{actionCode}` (header `X-Idempotency-Key`)
Body `{ expectedStage: string; values: Record<string, unknown>; checklist?: Record<string, { answer: string; comment?: string | null }> }` → `ComplaintDetail`.
409 `workflow.stale` if `expectedStage` no longer matches; 403 if the action is not available to the user; 400 with `errors` (`values.<key>`, `checklist.<code>`) for invalid input.
Checklist answers: `yes` | `no` | `na` | free text for `text`.

### `GET /api/v1/complaints/{id}/history` → `TimelineEntry[]` (chronological, read-only)
```ts
export interface TimelineEntry {
  id: string; at: string; kind: 'submission' | 'transition' | 'assignment' | 'note' | 'evidence' | 'decision' | 'appeal' | 'panel' | 'system';
  action: string; actionCode: string | null;
  fromStage: string | null; toStage: string | null;
  actor: string; remarks: string | null;
}
```
### `GET /api/v1/complaints/{id}/notes` → `CaseNote[]`; `POST` body `{ body: string; isInternal: boolean }` → `CaseNote`
```ts
export interface CaseNote { id: string; body: string; isInternal: boolean; author: string; createdAt: string }
```
### `GET /api/v1/complaints/{id}/evidence` → `EvidenceItem[]`; `POST` multipart (`file`, `evidenceType`, `description?`) → `EvidenceItem`
```ts
export interface EvidenceItem { id: string; fileName: string; contentType: string; sizeBytes: number; evidenceType: CodeLabel; description: string | null; sha256: string; uploadedBy: string; uploadedAt: string }
```
### `GET /api/v1/evidence/{id}/content?disposition=inline|attachment` → file (authorized; access is audited). Fetch as blob with the bearer token.

### Panels
`POST /api/v1/panels/{panelId}/conflict` body `{ hasConflict: boolean; statement?: string | null }` → `ComplaintDetail`
`POST /api/v1/panels/{panelId}/vote` body `{ option: string; opinion?: string | null }` → `ComplaintDetail`

## Tasks (My Work)

### `GET /api/v1/tasks?scope=mine|team|all&status=open|completed&search=&priority=&overdue=&sort=&page=&pageSize=` → `PagedResult<TaskItem>`
Sort fields: `dueAt`, `assignedAt`, `priority`, `referenceNumber`, `title`.
```ts
export interface TaskItem {
  id: string; title: string; stage: CodeLabel;
  complaintId: string; referenceNumber: string; complaintSubject: string; category: CodeLabel;
  status: 'open' | 'completed' | 'cancelled'; caseStatus: StatusRef; priority: PriorityRef;
  assignedAt: string; dueAt: string | null; isOverdue: boolean; completedAt: string | null;
  assignedRole: CodeLabel | null; assignedUnit: CodeLabel | null; assignedUser: UserRef | null;
}
```
`GET /api/v1/tasks/export`; `POST /api/v1/tasks/{id}/claim` → `TaskItem`; `GET /api/v1/tasks/summary` → `{ open: number; overdue: number; dueSoon: number }`.

## Dashboard and reports

### `GET /api/v1/dashboard` → `DashboardWidget[]`
```ts
export interface DashboardWidget {
  code: string; type: 'stat' | 'bar' | 'list'; title: string; tone: Tone | null; link: string | null;
  value: number | null;
  series: { code: string; label: string; value: number }[] | null;
  items: { id: string; title: string; subtitle: string | null; link: string; status: StatusRef | null; dueAt: string | null; isOverdue: boolean }[] | null;
}
```
### `GET /api/v1/reports` → `ReportDefinition[]`
```ts
export interface ReportDefinition { code: string; title: string; description: string | null; exportable: boolean }
```
### `GET /api/v1/reports/{code}?from=&to=&unit=` → `ReportResult`; `GET /api/v1/reports/{code}/export?format=&from=&to=&unit=`
```ts
export interface ReportResult {
  code: string; title: string; generatedAt: string;
  columns: { key: string; label: string; type: 'text' | 'number' | 'date' | 'percent' }[];
  rows: Record<string, string | number | null>[];
  chart: { labelKey: string; valueKey: string } | null;
}
```

## Notifications (in-app)

`GET /api/v1/notifications?unreadOnly=&page=&pageSize=` → `PagedResult<NotificationItem> & { unreadCount: number }`
`GET /api/v1/notifications/unread-count` → `{ count: number }`
`POST /api/v1/notifications/{id}/read` → 204; `POST /api/v1/notifications/read-all` → 204
```ts
export interface NotificationItem { id: string; subject: string; body: string; eventCode: string; createdAt: string; readAt: string | null; link: string | null }
```

## Administration

### Users — permission `admin.users`
`GET /api/v1/admin/users?search=&role=&unit=&active=&sort=&page=&pageSize=` → `PagedResult<AdminUser>` (+ `/export`)
`POST /api/v1/admin/users` body `{ userName, fullName, email, phone, unit, roles: string[], preferredLanguage, password }` → `AdminUser`
`PUT /api/v1/admin/users/{id}` body `{ fullName, email, phone, unit, roles, preferredLanguage, isActive }` → `AdminUser`
`POST /api/v1/admin/users/{id}/reset-password` body `{ newPassword }` → 204
```ts
export interface AdminUser { id: string; userName: string; fullName: string; email: string | null; phone: string | null; unit: CodeLabel | null; roles: CodeLabel[]; isActive: boolean; preferredLanguage: string | null; lastLoginAt: string | null; createdAt: string }
```
User roles must be active roles of the tenant (`/lookups/roles` lists them).

### Roles — permission `admin.roles`
Roles live in the tenant database. Roles from the configuration package are seeded as **system roles** (workflows refer to their codes, so the code is fixed and they cannot be deactivated); administrators create the others. Permissions come from the **seeded permission table**: a copy of the platform permission catalog kept in every tenant database at start-up. A user's permissions are the union of the permissions of their active roles.

`GET /api/v1/admin/roles?search=&active=&type=system|custom&sort=&page=&pageSize=` → `PagedResult<RoleSummary>` (+ `/export`). Sort fields: `name`, `code`, `scope`, `isActive`, `isSystem`, `permissionCount`, `userCount`, `createdAt`, `modifiedAt`.
`GET /api/v1/admin/roles/permissions` → `PermissionGroup[]`: the permissions a role can grant (tenant scope, modules enabled for the tenant), grouped by module in catalog order and named in the request language.
`GET /api/v1/admin/roles/{id}` → `RoleDetail`
`POST /api/v1/admin/roles` body `SaveRoleRequest` (with `code`) → `RoleDetail`
`PUT /api/v1/admin/roles/{id}` body `SaveRoleRequest` (with `concurrencyStamp`; a different stamp → 409 `role.stale`) → `RoleDetail`
`POST /api/v1/admin/roles/{id}/activate` · `POST /api/v1/admin/roles/{id}/deactivate` body `{ concurrencyStamp? }` → `RoleDetail` (system roles → 400 `role.system`)

Validation (400 with field errors): `code` (pattern `^[a-z][a-z0-9-]{2,49}# GCMP REST API Contract (v1)

This is the binding contract between `src/frontend` and `src/backend`. Both sides implement exactly these shapes.
All JSON is camelCase. All timestamps are ISO-8601 UTC strings (`2026-03-14T08:30:00Z`); date-only values are `YYYY-MM-DD`.

## Conventions

### Headers (sent by the frontend on every request)

| Header | Value |
|---|---|
| `X-Tenant-Id` | Resolved tenant id (e.g. `harari-ag`). Omitted only for the very first `GET /api/v1/public/tenant` call, which lets the backend resolve the tenant from host or development default. |
| `Accept-Language` | Active UI language code (`en`, `am`, `om`, `har`). The backend resolves every configured label (categories, statuses, workflow actions, fields…) into this language using the tenant's fallback chain, so DTO `label` values are plain strings. |
| `Authorization` | `Bearer <accessToken>` for authenticated calls. |
| `X-Idempotency-Key` | Random UUID on every submission (complaint submit, workflow action) to prevent duplicate submissions. Retries reuse the same key. |

The refresh token is an HttpOnly cookie (`gcmp_rt`, path `/api/v1/auth`) — the frontend never sees it. The access token is kept **in memory only** (not localStorage).

The backend rejects authenticated requests whose `X-Tenant-Id` differs from the token's tenant claim (403, code `tenant.mismatch`).

### Common types

```ts
export type Tone = 'neutral' | 'info' | 'success' | 'warning' | 'danger' | 'accent';

export interface PagedResult<T> { items: T[]; page: number; pageSize: number; totalCount: number; totalPages: number }

export interface CodeLabel { code: string; label: string }
export interface Option { value: string; label: string; parent?: string | null; description?: string | null; tone?: Tone | null }
export interface StatusRef { code: string; label: string; tone: Tone; icon?: string | null }
export interface PriorityRef { code: string; label: string; tone: Tone; rank: number }
export interface UserRef { id: string; name: string }

// RFC 7807 problem details, returned for every 4xx/5xx
export interface ApiProblem {
  type?: string; title: string; status: number; detail?: string;
  code?: string;              // machine code, e.g. 'validation.failed', 'workflow.stale', 'tenant.mismatch'
  traceId?: string;
  errors?: ApiFieldError[];   // present for validation failures (400)
}
export interface ApiFieldError {
  field: string;              // e.g. 'description', 'fields.caseFileNumber', 'values.assignee', 'checklist.parties-heard'
  code: string;               // 'required' | 'minLength' | 'maxLength' | 'pattern' | 'min' | 'max' | 'invalidOption' | 'invalidDate' | 'dateAfter' | 'dateBefore' | 'minItems' | 'maxItems' | 'invalidFile' | 'fileTooLarge' | 'duplicate' | ...
  message: string;            // already localized by the backend
  params?: Record<string, unknown>;
}
```

### Listing query parameters (all listing + export endpoints)

`search`, `sort`, `page` (1-based), `pageSize`, plus endpoint-specific filters.
`sort` is a comma-separated list of `field:asc|desc` (multi-column), e.g. `sort=priority:desc,submittedAt:asc`. Sorting, filtering and paging are always server-side.

### Exports

Every listing has `GET <listing-url>/export?format=pdf|xlsx&scope=all|page&<same filters, sort, page, pageSize>`.
`scope=all` (default) exports the complete filtered + sorted result set (capped by tenant `maxExportRows`); `scope=page` exports only the given page.
Response is a file with `Content-Disposition: attachment; filename="..."`. Exports respect permissions and tenant boundaries.

### Dynamic fields and rules

```ts
export type FieldType = 'text' | 'textarea' | 'number' | 'date' | 'daterange' | 'datetime' | 'select' | 'multiselect'
  | 'checkbox' | 'radio' | 'email' | 'phone' | 'url' | 'file';

export interface FieldDefinition {
  key: string;
  type: FieldType;
  label: string;
  help?: string | null;
  placeholder?: string | null;
  required: boolean;
  minLength?: number | null; maxLength?: number | null;
  min?: number | null; max?: number | null;
  pattern?: string | null; patternMessage?: string | null;
  // categorical fields ALWAYS load options from lookups (never free text)
  options?: { list: string; dependsOn?: string | null; role?: string | null; searchable?: boolean } | null;
  visibleWhen?: RuleCondition | null;   // presentation only; backend re-evaluates and ignores hidden fields
  validation?: { notAfter?: string | null; notBefore?: string | null; minItems?: number | null; maxItems?: number | null } | null;
  // notAfter / notBefore: 'today' or 'field:<key>'
}

export type RuleCondition =
  | { all: RuleCondition[] }
  | { any: RuleCondition[] }
  | { not: RuleCondition }
  | { field: string; op: 'eq' | 'neq' | 'in' | 'notIn' | 'gt' | 'gte' | 'lt' | 'lte' | 'exists' | 'notExists' | 'contains'; value?: unknown };
```

In forms, rule `field` paths are: `fields.<key>` (dynamic field value), `subcategory`, `category`, `complaintType`, `confidentiality`, `values.<key>` (workflow action form values).
`dependsOn` names the sibling field key whose value is passed as `parent` when loading the options; when the parent changes, the child value must be cleared if it is no longer valid.

---

## Public endpoints (no authentication)

### `GET /api/v1/public/tenant` → `PublicTenantProfile`
```ts
export interface LanguageInfo { code: string; name: string; nativeName: string; direction: 'ltr' | 'rtl'; script: string; locale: string; uiFallback: string[] }
export interface PublicTenantProfile {
  tenantId: string; name: string; shortName: string;
  defaultLanguage: string; languages: LanguageInfo[];
  calendar: 'ethiopic' | 'gregory'; timezone: string;
  branding: {
    logoUrl: string | null; faviconUrl: string | null;
    primaryColor: string; secondaryColor: string; accentColor: string; fontFamily: string | null;
    headerTitle: string; headerSubtitle: string | null; footerText: string | null;
    loginTitle: string | null; loginMessage: string | null;
    contact: { address: string | null; phone: string | null; email: string | null; website: string | null };
  };
  publicPortal: { enabled: boolean; anonymousSubmission: boolean; confidentialSubmission: boolean; citizenRegistration: boolean; tracking: boolean; introText: string | null };
  terminology: Record<string, string>;   // e.g. { 'terms.complaint': 'ቅሬታ' }
  configurationVersion: number;
}
```
`logoUrl` / `faviconUrl` point to `GET /api/v1/public/tenant/assets/{file}?tenant=<id>` (usable directly in `<img src>`).

### `GET /api/v1/public/tenant/manifest.webmanifest?tenant=<id>` → tenant-branded PWA manifest.

### `GET /api/v1/public/complaint-form` → `ComplaintFormDefinition`
```ts
export interface CategoryDefinition {
  value: string; label: string; parent: string /* complaintType code */; description: string | null;
  subcategories: Option[];
  fields: FieldDefinition[];            // category-specific fields
  requiredAttachments: Option[];        // evidence types that must be uploaded
}
export interface UploadPolicy { allowedExtensions: string[]; maxFileSizeMb: number; maxFiles: number }
export interface ComplaintFormDefinition {
  complaintTypes: Option[];
  categories: CategoryDefinition[];
  commonFields: FieldDefinition[];
  confidentialityOptions: Option[];     // values: 'public' | 'confidential' | 'anonymous' (filtered by tenant features)
  subject: { minLength: number; maxLength: number };
  description: { minLength: number; maxLength: number };
  upload: UploadPolicy;
  evidenceTypes: Option[];
  intakeChannels: Option[] | null;      // only on the staff form
}
```

### `GET /api/v1/public/lookups/{list}?parent=&search=&page=&pageSize=` → `PagedResult<Option>`
Only lists flagged `public` in reference data plus `complaint-types`, `categories`, `subcategories`, `organization-units`.

### `POST /api/v1/public/complaints` (header `X-Idempotency-Key`) body `ComplaintSubmission` → `201 ComplaintSubmissionResult`
```ts
export interface ComplaintSubmission {
  complaintType: string; category: string; subcategory?: string | null;
  confidentiality: 'public' | 'confidential' | 'anonymous';
  subject: string; description: string;
  fields: Record<string, unknown>;      // dynamic values keyed by field key; dates 'YYYY-MM-DD'; multiselect string[]; checkbox boolean
  complainant?: { fullName: string; phone?: string | null; email?: string | null; preferredLanguage?: string | null } | null; // required unless anonymous
  intakeChannel?: string | null;        // staff endpoint only
}
export interface ComplaintSubmissionResult {
  id: string; referenceNumber: string; trackingCode: string;
  status: StatusRef; submittedAt: string;
  uploadToken: string | null;           // short-lived token to attach files (public portal)
  possibleDuplicate: boolean;
}
```

### `POST /api/v1/public/complaints/{referenceNumber}/attachments` (multipart: `file`, `evidenceType`, `description?`; header `X-Upload-Token`) → `EvidenceItem`

### `POST /api/v1/public/complaints/track` body `{ referenceNumber, trackingCode }` → `PublicTrackingResult`
```ts
export interface PublicTrackingResult {
  referenceNumber: string; status: StatusRef; stage: string; category: string;
  submittedAt: string; lastUpdatedAt: string;
  informationRequested: boolean; requestedInformation: string | null;
  timeline: { at: string; label: string }[];
  decision: { number: string; type: string; decidedAt: string } | null;
}
```

### `POST /api/v1/public/complaints/respond` body `{ referenceNumber, trackingCode, message }` → `PublicTrackingResult`
Allowed only while `informationRequested` is true.

---

## Authentication

| Method | Path | Body | Response |
|---|---|---|---|
| POST | `/api/v1/auth/login` | `{ userName, password }` | `LoginResponse` (sets refresh cookie) |
| POST | `/api/v1/auth/refresh` | – (cookie) | `LoginResponse` |
| POST | `/api/v1/auth/logout` | – | 204 |
| POST | `/api/v1/platform/auth/login` | `{ userName, password }` (no tenant header) | `LoginResponse` for platform administrators |
| GET | `/api/v1/me` | – | `CurrentUser` |
| PUT | `/api/v1/me/preferences` | `{ preferredLanguage?: string; preferredPageSize?: number }` | `CurrentUser` |

```ts
export interface LoginResponse { accessToken: string; expiresAt: string; user: CurrentUser }
export interface CurrentUser {
  id: string; userName: string; fullName: string; email: string | null; phone: string | null;
  tenantId: string | null; isPlatformAdmin: boolean;
  preferredLanguage: string | null; preferredPageSize: number | null;
  roles: CodeLabel[]; permissions: string[]; unit: CodeLabel | null;
}
```
401 → frontend calls `/auth/refresh` once, retries, otherwise routes to login (preserving the return URL).

## Client configuration

### `GET /api/v1/config/client` → `ClientConfiguration`
```ts
export interface NavItem { key: string; label: string; path: string; icon: string; order: number; group: 'main' | 'admin' | 'platform'; badge?: 'tasks' | null }
export interface ClientConfiguration {
  configurationVersion: number;
  modules: string[]; features: Record<string, boolean>;
  navigation: NavItem[];                // already filtered by permissions + enabled modules, sorted by order
  statuses: StatusRef[];                // central status presentation
  priorities: PriorityRef[];
  listing: { pageSizeOptions: number[]; defaultPageSize: number; maxPageSize: number };
  terminology: Record<string, string>;
  calendar: 'ethiopic' | 'gregory'; timezone: string;
}
```
Navigation keys/paths/icons: `dashboard` `/dashboard` `layout-dashboard`; `tasks` `/tasks` `inbox`; `complaints` `/complaints` `file-text`; `reports` `/reports` `bar-chart-3`; `admin-users` `/admin/users` `users`; `admin-roles` `/admin/roles` `key-round`; `admin-configuration` `/admin/configuration` `settings`; `admin-notification-templates` `/admin/notification-templates` `mail`; `admin-audit` `/admin/audit` `shield-check`; `platform-tenants` `/platform/tenants` `building-2`. Icons are lucide icon names.

## Lookups

### `GET /api/v1/lookups/{list}?parent=&search=&page=&pageSize=&role=` → `PagedResult<Option>`
`list` is any reference-data list code (`priority`, `region`, `woreda`, `closure-reason`, `evidence-type`, `decision-type`, …) or a system source:
`complaint-types`, `categories` (parent = complaint type), `subcategories` (parent = category), `organization-units` (option.parent = parent unit), `users` (assignable active staff; filter `role=`), `roles`, `statuses`, `languages`.
Only active values are returned. Values not in these sets are rejected by the backend on submit (`invalidOption`).

## Complaints and cases

### `GET /api/v1/complaints` → `PagedResult<ComplaintListItem>`
Filters: `status`, `complaintType`, `category`, `priority`, `unit`, `assignedTo` (user id or `me`), `confidentiality`, `submittedFrom`, `submittedTo` (dates), `overdue` (`true`), `open` (`true`).
Sort fields: `referenceNumber`, `submittedAt`, `category`, `status`, `priority`, `assignedUser`, `dueAt`, `unit`, `lastUpdatedAt`.
```ts
export interface ComplaintListItem {
  id: string; referenceNumber: string; subject: string;
  complaintType: CodeLabel; category: CodeLabel; status: StatusRef; priority: PriorityRef;
  confidentiality: 'public' | 'confidential' | 'anonymous';
  assignedUnit: CodeLabel | null; assignedUser: UserRef | null;
  complainantName: string | null;       // null when anonymous or not permitted
  submittedAt: string; lastUpdatedAt: string; dueAt: string | null; isOverdue: boolean;
}
```
### `GET /api/v1/complaints/export` (see Exports)
### `GET /api/v1/complaints/form` → `ComplaintFormDefinition` (staff; includes `intakeChannels`)
### `POST /api/v1/complaints` body `ComplaintSubmission` (+ `intakeChannel`) → `201 ComplaintSubmissionResult` — assisted registration, permission `complaints.create`.

### `GET /api/v1/complaints/{id}` → `ComplaintDetail`
```ts
export interface WorkflowActionDefinition {
  code: string; label: string; outcome: string | null;   // "what happens after I complete it"
  tone: 'primary' | 'secondary' | 'danger' | 'success';
  requiresConfirmation: boolean; confirmationMessage: string | null;
  fields: FieldDefinition[];
  checklist: ChecklistDefinition | null;
  nextStage: CodeLabel | null;
}
export interface ChecklistDefinition {
  code: string; name: string;
  questions: { code: string; text: string; responseType: 'yes-no' | 'yes-no-na' | 'text'; required: boolean; commentRequired: 'never' | 'always' | 'when-no' }[];
}
export interface PanelState {
  id: string; status: 'voting' | 'concluded';
  size: number; majorityRule: string;
  members: { userId: string; name: string; role: 'chair' | 'member'; conflict: 'pending' | 'cleared' | 'conflict'; hasVoted: boolean }[];
  voteOptions: Option[];
  me: { role: 'chair' | 'member'; conflict: 'pending' | 'cleared' | 'conflict'; vote: string | null } | null;
  outcome: CodeLabel | null;
  tally: { option: CodeLabel; count: number }[] | null;   // visible once concluded
  dissentingOpinions: { member: string; vote: string; opinion: string }[] | null;
}
export interface WorkflowState {
  workflowCode: string; workflowName: string;
  stage: CodeLabel; status: StatusRef;
  isFinal: boolean;
  responsible: { role: CodeLabel | null; unit: CodeLabel | null; user: UserRef | null; waitingOn: 'complainant' | null };
  pendingAction: string | null;         // task label for the current stage
  dueAt: string | null; isOverdue: boolean;
  availableActions: WorkflowActionDefinition[];   // only actions the current user may perform now
  panel: PanelState | null;
}
export interface ComplaintDetail {
  id: string; referenceNumber: string; subject: string; description: string;
  complaintType: CodeLabel; category: CodeLabel; subcategory: CodeLabel | null;
  priority: PriorityRef; status: StatusRef;
  confidentiality: 'public' | 'confidential' | 'anonymous';
  intakeChannel: CodeLabel | null;
  submittedAt: string; registeredAt: string | null; closedAt: string | null; lastUpdatedAt: string;
  dueAt: string | null; isOverdue: boolean;
  complainant: { name: string | null; phone: string | null; email: string | null; preferredLanguage: string | null; isAnonymous: boolean; masked: boolean } | null;
  assignedUnit: CodeLabel | null; assignedUser: UserRef | null;
  fields: { key: string; label: string; value: string; type: FieldType }[];   // display values, localized; type 'date' values are ISO YYYY-MM-DD for client-side locale/calendar formatting
  appealLevel: number;
  decisions: { id: string; number: string; type: CodeLabel; summary: string; decidedAt: string; decidedBy: string; appealLevel: number }[];
  workflow: WorkflowState;
  capabilities: { canAddNote: boolean; canAddInternalNote: boolean; canUploadEvidence: boolean; canViewEvidence: boolean };
}
```
### `POST /api/v1/complaints/{id}/actions/{actionCode}` (header `X-Idempotency-Key`)
Body `{ expectedStage: string; values: Record<string, unknown>; checklist?: Record<string, { answer: string; comment?: string | null }> }` → `ComplaintDetail`.
409 `workflow.stale` if `expectedStage` no longer matches; 403 if the action is not available to the user; 400 with `errors` (`values.<key>`, `checklist.<code>`) for invalid input.
Checklist answers: `yes` | `no` | `na` | free text for `text`.

### `GET /api/v1/complaints/{id}/history` → `TimelineEntry[]` (chronological, read-only)
```ts
export interface TimelineEntry {
  id: string; at: string; kind: 'submission' | 'transition' | 'assignment' | 'note' | 'evidence' | 'decision' | 'appeal' | 'panel' | 'system';
  action: string; actionCode: string | null;
  fromStage: string | null; toStage: string | null;
  actor: string; remarks: string | null;
}
```
### `GET /api/v1/complaints/{id}/notes` → `CaseNote[]`; `POST` body `{ body: string; isInternal: boolean }` → `CaseNote`
```ts
export interface CaseNote { id: string; body: string; isInternal: boolean; author: string; createdAt: string }
```
### `GET /api/v1/complaints/{id}/evidence` → `EvidenceItem[]`; `POST` multipart (`file`, `evidenceType`, `description?`) → `EvidenceItem`
```ts
export interface EvidenceItem { id: string; fileName: string; contentType: string; sizeBytes: number; evidenceType: CodeLabel; description: string | null; sha256: string; uploadedBy: string; uploadedAt: string }
```
### `GET /api/v1/evidence/{id}/content?disposition=inline|attachment` → file (authorized; access is audited). Fetch as blob with the bearer token.

### Panels
`POST /api/v1/panels/{panelId}/conflict` body `{ hasConflict: boolean; statement?: string | null }` → `ComplaintDetail`
`POST /api/v1/panels/{panelId}/vote` body `{ option: string; opinion?: string | null }` → `ComplaintDetail`

## Tasks (My Work)

### `GET /api/v1/tasks?scope=mine|team|all&status=open|completed&search=&priority=&overdue=&sort=&page=&pageSize=` → `PagedResult<TaskItem>`
Sort fields: `dueAt`, `assignedAt`, `priority`, `referenceNumber`, `title`.
```ts
export interface TaskItem {
  id: string; title: string; stage: CodeLabel;
  complaintId: string; referenceNumber: string; complaintSubject: string; category: CodeLabel;
  status: 'open' | 'completed' | 'cancelled'; caseStatus: StatusRef; priority: PriorityRef;
  assignedAt: string; dueAt: string | null; isOverdue: boolean; completedAt: string | null;
  assignedRole: CodeLabel | null; assignedUnit: CodeLabel | null; assignedUser: UserRef | null;
}
```
`GET /api/v1/tasks/export`; `POST /api/v1/tasks/{id}/claim` → `TaskItem`; `GET /api/v1/tasks/summary` → `{ open: number; overdue: number; dueSoon: number }`.

## Dashboard and reports

### `GET /api/v1/dashboard` → `DashboardWidget[]`
```ts
export interface DashboardWidget {
  code: string; type: 'stat' | 'bar' | 'list'; title: string; tone: Tone | null; link: string | null;
  value: number | null;
  series: { code: string; label: string; value: number }[] | null;
  items: { id: string; title: string; subtitle: string | null; link: string; status: StatusRef | null; dueAt: string | null; isOverdue: boolean }[] | null;
}
```
### `GET /api/v1/reports` → `ReportDefinition[]`
```ts
export interface ReportDefinition { code: string; title: string; description: string | null; exportable: boolean }
```
### `GET /api/v1/reports/{code}?from=&to=&unit=` → `ReportResult`; `GET /api/v1/reports/{code}/export?format=&from=&to=&unit=`
```ts
export interface ReportResult {
  code: string; title: string; generatedAt: string;
  columns: { key: string; label: string; type: 'text' | 'number' | 'date' | 'percent' }[];
  rows: Record<string, string | number | null>[];
  chart: { labelKey: string; valueKey: string } | null;
}
```

## Notifications (in-app)

`GET /api/v1/notifications?unreadOnly=&page=&pageSize=` → `PagedResult<NotificationItem> & { unreadCount: number }`
`GET /api/v1/notifications/unread-count` → `{ count: number }`
`POST /api/v1/notifications/{id}/read` → 204; `POST /api/v1/notifications/read-all` → 204
```ts
export interface NotificationItem { id: string; subject: string; body: string; eventCode: string; createdAt: string; readAt: string | null; link: string | null }
```

## Administration

### Users — permission `admin.users`
`GET /api/v1/admin/users?search=&role=&unit=&active=&sort=&page=&pageSize=` → `PagedResult<AdminUser>` (+ `/export`)
`POST /api/v1/admin/users` body `{ userName, fullName, email, phone, unit, roles: string[], preferredLanguage, password }` → `AdminUser`
`PUT /api/v1/admin/users/{id}` body `{ fullName, email, phone, unit, roles, preferredLanguage, isActive }` → `AdminUser`
`POST /api/v1/admin/users/{id}/reset-password` body `{ newPassword }` → 204
```ts
, unique, fixed after creation), `name.<lang>` (required in the tenant default language and unique there, at most 100 characters), `description.<lang>` (at most 300), `scope` (`assigned` | `unit` | `tenant`), `permissions` (at least one, each grantable; a permission the role already has stays allowed if its module was switched off later). A change that would remove the current user's own `admin.roles` is refused (`roleSelfLockout`).
```ts
export type RoleScope = 'assigned' | 'unit' | 'tenant' | 'own';
export interface RoleSummary { id: string; code: string; name: string; description: string | null; scope: RoleScope; isSystem: boolean; isActive: boolean; permissionCount: number; userCount: number; createdAt: string; modifiedAt: string | null }
export interface RoleDetail { id: string; code: string; displayName: string; name: Record<string, string>; description: Record<string, string> | null; scope: RoleScope; isSystem: boolean; isActive: boolean; permissions: string[]; userCount: number; concurrencyStamp: string; createdAt: string; createdBy: string | null; modifiedAt: string | null; modifiedBy: string | null }
export interface SaveRoleRequest { code?: string; name: Record<string, string>; description: Record<string, string>; scope: RoleScope; permissions: string[]; concurrencyStamp?: string }
export interface PermissionItem { code: string; label: string; description: string | null }
export interface PermissionGroup { module: CodeLabel; permissions: PermissionItem[] }
```

### Configuration — permission `admin.configuration` (approve/activate: `admin.configuration.approve`)
```ts
export type ConfigStatus = 'Draft' | 'Validated' | 'PendingApproval' | 'Approved' | 'Active' | 'Archived';
export interface ConfigVersionSummary {
  id: string; versionNumber: number; status: ConfigStatus; changeDescription: string | null;
  createdBy: string; createdAt: string; modifiedBy: string | null; modifiedAt: string | null;
  approvedBy: string | null; approvedAt: string | null; activatedAt: string | null; effectiveDate: string | null;
  isValid: boolean | null;
}
export interface ValidationIssue { section: string; path: string; code: string; message: string }
export interface ValidationReport { isValid: boolean; errors: ValidationIssue[]; warnings: ValidationIssue[] }
export interface ConfigVersionDetail extends ConfigVersionSummary { sections: string[]; validation: ValidationReport | null }
export interface ConfigDiffEntry { section: string; path: string; change: 'added' | 'removed' | 'modified'; before: string | null; after: string | null }
```
| Method | Path | Body → Response |
|---|---|---|
| GET | `/api/v1/admin/configuration/versions?status=&page=&pageSize=` | → `PagedResult<ConfigVersionSummary>` |
| GET | `/api/v1/admin/configuration/versions/{id}` | → `ConfigVersionDetail` |
| GET | `/api/v1/admin/configuration/versions/{id}/sections/{section}` | → `{ section: string; content: any }` |
| PUT | `/api/v1/admin/configuration/versions/{id}/sections/{section}` | `{ content: any }` → `ConfigVersionDetail` (Draft only) |
| POST | `/api/v1/admin/configuration/drafts` | `{ baseVersionId?: string; changeDescription: string }` → `ConfigVersionDetail` |
| POST | `/api/v1/admin/configuration/versions/{id}/validate` | → `ValidationReport` |
| GET | `/api/v1/admin/configuration/versions/{id}/diff?against=active` | → `ConfigDiffEntry[]` |
| POST | `/api/v1/admin/configuration/versions/{id}/submit` | → `ConfigVersionDetail` (requires valid) |
| POST | `/api/v1/admin/configuration/versions/{id}/approve` | → `ConfigVersionDetail` |
| POST | `/api/v1/admin/configuration/versions/{id}/activate` | → `ConfigVersionDetail` (previous Active → Archived) |
| DELETE | `/api/v1/admin/configuration/versions/{id}` | → 204 (Draft only) |

Section names = configuration file names without `.json` (`branding`, `organization`, `complaint-categories`, `workflows`, `roles`, `permissions`, `sla-rules`, `calendars`, `reference-data`, …). The content shape is exactly the tenant JSON file (see `configuration/tenants/harari-ag/*.json`). Localized texts are objects `{ "en": "...", "am": "..." }`.
`GET /api/v1/admin/configuration/permission-catalog` → `{ code: string; module: string; description: string }[]` (for the permission matrix editor).

### Notification templates — permission `admin.notifications`
```ts
export interface NotificationCatalog {
  channels: { code: string; label: string; external: boolean; requiresSubject: boolean }[];
  recipientTypes: Option[];
  languages: Option[];                  // tenant languages
  events: { code: string; label: string; enabled: boolean; mandatoryPlaceholders: string[];
            placeholders: { key: string; label: string; group: string; sample: string; channels: string[] }[] }[];
}
export interface TemplateSummary {
  id: string; code: string; name: string; event: CodeLabel; channel: CodeLabel; language: CodeLabel;
  recipients: CodeLabel[]; isActive: boolean; version: number; modifiedBy: string | null; modifiedAt: string | null;
}
export interface TemplateDetail extends TemplateSummary {
  subject: string | null; body: string;
  versions: { version: number; subject: string | null; body: string; modifiedBy: string; modifiedAt: string; changeNote: string | null }[];
}
export interface TemplatePreview {
  subject: string | null; body: string; html: string | null;   // html = email rendered in the platform layout (display in sandboxed iframe srcDoc)
  characterCount: number; smsSegments: number | null; encoding: 'GSM-7' | 'UCS-2' | null;
  validation: { isValid: boolean; issues: { code: string; message: string; placeholder: string | null }[] };
}
```
| Method | Path | Body → Response |
|---|---|---|
| GET | `/api/v1/admin/notification-catalog` | → `NotificationCatalog` |
| GET | `/api/v1/admin/notification-templates?search=&event=&channel=&language=&active=&sort=&page=&pageSize=` | → `PagedResult<TemplateSummary>` |
| GET | `/api/v1/admin/notification-templates/{id}` | → `TemplateDetail` |
| POST | `/api/v1/admin/notification-templates` | `{ name, event, channel, language, recipients: string[], subject, body }` → `TemplateDetail` |
| PUT | `/api/v1/admin/notification-templates/{id}` | `{ name, recipients, subject, body, changeNote? }` → `TemplateDetail` (new version) |
| POST | `/api/v1/admin/notification-templates/{id}/activate` \| `/deactivate` \| `/duplicate` | → `TemplateDetail` |
| POST | `/api/v1/admin/notification-templates/{id}/restore/{version}` | → `TemplateDetail` |
| POST | `/api/v1/admin/notification-templates/preview` | `{ event, channel, language, subject, body }` → `TemplatePreview` |
| POST | `/api/v1/admin/notification-templates/{id}/test` | → `{ sentTo: string; channel: string }` |

### Audit — permission `audit.view`
`GET /api/v1/admin/audit?search=&action=&from=&to=&sort=&page=&pageSize=` → `PagedResult<AuditEntry>` (+ `/export`)
```ts
export interface AuditEntry { id: string; at: string; user: string | null; action: string; entityType: string; entityId: string | null; details: string | null; ipAddress: string | null }
```

## Platform administration — permission `platform.tenants` (platform token, no tenant header)
```ts
export interface TenantSummary { tenantId: string; name: string; status: 'Active' | 'Suspended' | 'Onboarding'; deploymentMode: 'SharedDatabase' | 'DedicatedDatabase'; activeConfigurationVersion: number | null; createdAt: string }
```
| Method | Path | Body → Response |
|---|---|---|
| GET | `/api/v1/platform/tenants?search=&page=&pageSize=` | → `PagedResult<TenantSummary>` |
| GET | `/api/v1/platform/templates` | → `{ code: string; name: string; description: string }[]` |
| POST | `/api/v1/platform/tenants` | `{ tenantId, name, defaultLanguage, deploymentMode, connectionStringName?, templateCode, admin: { userName, fullName, email, password } }` → `TenantSummary` |
| POST | `/api/v1/platform/tenants/{id}/activate` \| `/suspend` | → `TenantSummary` |
| POST | `/api/v1/platform/tenants/{id}/configuration/validate` | → `ValidationReport` (active version) |

Platform administrators can manage tenants but have **no** access to tenant case records.

### Email and SMS integrations (platform token, no tenant header)

`scope` is `platform` (the default for every tenant) or a tenant id (that tenant only). `channel` is `email` or `sms`.

```ts
export interface IntegrationFieldDef { key: string; type: 'text' | 'password' | 'number' | 'email' | 'url' | 'phone' | 'select' | 'textarea'; required: boolean; secret: boolean; default?: string | null; options?: string[] | null; visibleWhenField?: string | null; visibleWhenValues?: string[] | null; min?: number | null; max?: number | null }
export interface IntegrationOverview {
  catalog: { channel: 'email' | 'sms'; providers: { code: string; delivers: boolean; fields: IntegrationFieldDef[] }[] }[];
  scopes: { scope: string; name: string; status?: string | null }[];
  // source: tenant | platform | package | default
  items: { scope: string; channel: 'email' | 'sms'; provider: string; source: string; hasOverride: boolean; overrideEnabled?: boolean | null; lastTestedAt?: string | null; lastTestSucceeded?: boolean | null }[];
}
export interface IntegrationSetting {
  scope: string; channel: 'email' | 'sms'; exists: boolean; provider: string; isEnabled: boolean;
  settings: Record<string, string | null>; secrets: Record<string, boolean>;   // secret values are never returned
  updatedAt?: string | null; updatedBy?: string | null; lastTestedAt?: string | null; lastTestSucceeded?: boolean | null; lastTestMessage?: string | null;
  effectiveProvider: string; effectiveSource: string;
}
```
| Method | Path | Body → Response |
|---|---|---|
| GET | `/api/v1/platform/integrations` | → `IntegrationOverview` |
| GET | `/api/v1/platform/integrations/{channel}?scope=` | → `IntegrationSetting` |
| PUT | `/api/v1/platform/integrations/{channel}?scope=` | `{ provider, isEnabled, settings: Record<string,string>, secrets: Record<string,string> }` → `IntegrationSetting`. An omitted secret keeps the stored value, and `""` clears it. Field errors use the setting key as `field`. |
| DELETE | `/api/v1/platform/integrations/{channel}?scope=` | → 204 (the scope falls back to the platform default or the tenant package) |
| POST | `/api/v1/platform/integrations/{channel}/test?scope=` | `{ mode: 'verify' \| 'send', recipient? }` → `{ succeeded, message, testedAt }`. Uses the saved settings. |

## Additional conventions (agreed during integration)

* **Sort fields** beyond those listed above: users `userName fullName email unit isActive lastLoginAt createdAt`; notification templates `name event channel language isActive modifiedAt`; audit `at user action entityType`.
* **Filters**: users `active=true|false`; templates `active=true|false`; audit `from`/`to` (dates); notifications `unreadOnly=true`; configuration versions `status`.
* **Exports** also exist for `/tasks/export`, `/admin/users/export` and `/admin/audit/export` (same `format` / `scope` parameters).
* **Sessions**: platform administrators refresh through the same `POST /auth/refresh` without `X-Tenant-Id`. Refresh tokens rotate on every use; a just-rotated token is accepted again for 30 seconds so parallel refreshes (several tabs) do not log the user out. A locked account returns 401 with code `auth.locked`.
* **Rule conditions** are serialized with only the keys of their shape (`all`, `any`, `not`, or `field`/`op`/`value`); unused keys are omitted.
* **Assisted registration** (staff) may record a complainant without phone or email; public submissions require at least one.

## Security, records and documents (added 16 December 2026)

Types are in `src/frontend/src/core/api/contracts.ts` (`MfaChallenge`, `MfaStatus`, `RecordsState`, `DisposalItem`, `IssuedDocument`, `DocumentVerification`, `DeliveryItem`, `AuditVerification`, `Citizen*`).

| Method | Path | Body → Response |
|---|---|---|
| POST | `/api/v1/auth/login` (and `/platform/auth/login`) | as before, or `MfaChallenge` (`mfaRequired: true`) when the account uses two-step verification |
| POST | `/api/v1/auth/mfa/verify` (and `/platform/auth/mfa/verify`) | `{ challengeToken, method: 'totp' \| 'email' \| 'sms' \| 'recovery', code }` → `LoginResponse` (+ `recoveryCodes` after required enrolment); 401 `auth.mfaInvalid` / `auth.locked` / `auth.mfaExpired` |
| POST | `/api/v1/auth/mfa/send` | `{ challengeToken }` → 204 (sends the email/SMS sign-in code) |
| POST | `/api/v1/auth/mfa/setup` | `{ challengeToken, method }` → `MfaSetupResult` (enrolment required by an administrator) |
| GET | `/api/v1/me/mfa` | → `MfaStatus` |
| POST | `/api/v1/me/mfa/setup` · `/confirm` · `/send` · `/disable` · `/recovery-codes` | `{ method }` → `MfaSetupResult` · `{ code }` → `MfaEnabledResult` · → 204 · `{ method, code }` → `MfaStatus` · `{ method, code }` → `MfaEnabledResult` |
| PUT | `/api/v1/admin/users/{id}` | adds `mfaRequired?: boolean`; `AdminUser` adds `mfaEnabled`, `mfaMethod`, `mfaRequired` |
| POST | `/api/v1/admin/users/{id}/reset-mfa` | → `AdminUser` |
| GET | `/api/v1/admin/audit/verify` · `/api/v1/platform/audit/verify` | → `AuditVerification` |
| GET | `/api/v1/complaints/{id}/records` | → `RecordsState` |
| POST | `/api/v1/complaints/{id}/records/legal-hold` · `/legal-hold/release` | `{ reason }` → `RecordsState` (permission `records.legal-hold`) |
| GET | `/api/v1/admin/retention` | → `DisposalSummary` (permission `records.dispose`) |
| GET | `/api/v1/admin/retention/disposals?status=&search=&page=&pageSize=` | → `PagedResult<DisposalItem>` |
| POST | `/api/v1/admin/retention/disposals/{id}/approve` · `/reject` | `{ note }` → `DisposalItem` (approve disposes at once) |
| GET | `/api/v1/complaints/{id}/documents` | → `ComplaintDocuments` |
| POST | `/api/v1/complaints/{id}/documents` | `{ templateCode, language? }` → `IssuedDocument` (permission `documents.issue`) |
| GET | `/api/v1/complaints/{id}/documents/{documentId}/file` | → PDF |
| POST | `/api/v1/complaints/{id}/documents/{documentId}/revoke` | `{ reason }` → `IssuedDocument` |
| GET | `/api/v1/public/documents/verify/{code}` | → `DocumentVerification` (anonymous, rate-limited) |
| GET | `/api/v1/evidence/{id}/copy` | → watermarked PDF copy (PDF, JPEG, PNG evidence) |
| GET | `/api/v1/admin/notification-deliveries?status=&channel=&event=&search=` · `/summary` | → `PagedResult<DeliveryItem>` · `DeliverySummary` (permission `admin.notifications`) |
| POST | `/api/v1/admin/notification-deliveries/{id}/retry` · `/retry-failed` | → `{ requeued }` |
| POST | `/api/v1/citizen/auth/code` · `/auth/verify` · `/auth/refresh` · `/auth/logout` | `{ channel, destination }` → `CitizenCodeSent` · `{ channel, destination, code, fullName? }` → `LoginResponse` (cookie `gcmp_crt`) · → `LoginResponse` · → 204 |
| GET/PUT | `/api/v1/citizen/me` | → `CitizenProfile` |
| GET | `/api/v1/citizen/complaints` · `/complaints/{id}` | → `CitizenComplaintItem[]` · `PublicTrackingResult` |
| POST | `/api/v1/citizen/complaints/{id}/respond` | `{ message }` → `PublicTrackingResult` |
| GET | `/api/health/ready` | → 200 `{ status: 'ready' }` or 503 |

Citizen tokens are accepted only on `/api/v1/citizen/*` and `/api/v1/public/*` (403 `citizen.noStaffAccess` elsewhere). A citizen token sent with `POST /api/v1/public/complaints` links the complaint to the citizen account.


---

## Tier services: staged uploads, drafts, escalation, ratings and applicant documents (added 2026-12-20)

These additions implement the Harari Attorney General Bureau's four-tier grievance service (see `docs/harari-tiers.md`).
Every new field is optional for existing clients; new endpoints are additive.

### Form definition and submission (additions)
```ts
export interface FieldDefinition {            // existing fields plus:
  group?: string | null;                      // field group (heading + wizard step), see fieldGroups
  evidenceType?: string | null;               // file fields: evidence type of the files in this slot
  multiple?: boolean; maxFiles?: number | null; // file fields: how many files the slot takes
  options?: { list: string; dependsOn?: string | null; role?: string | null; searchable?: boolean; unitTypes?: string[] | null } | null;
}
export interface ComplaintTypeDefinition extends Option {   // ComplaintFormDefinition.complaintTypes items
  tier: number | null; instructions: string | null; acknowledgeInstructions: boolean;
  subjectMode: 'required' | 'optional' | 'hidden'; descriptionMode: 'required' | 'optional' | 'hidden';
  contactRule: 'phone-or-email' | 'phone' | 'email' | 'phone-and-email';
  identityModes: ('public' | 'confidential' | 'anonymous')[]; additionalEvidence: boolean;
  nameLabel: string | null; escalatesFrom: CodeLabel[];
}
export interface ComplaintFormDefinition {     // existing fields plus:
  fieldGroups: { code: string; label: string; step: 'about' | 'details' | 'attachments' }[];
  drafts: boolean;                            // "Save as draft" offered (public portal)
  // upload: the tenant's effective policy (it may be stricter than the platform's)
}
export interface ComplaintSubmission {         // existing fields plus:
  // fields[<file field key>]: string[] of upload tokens (see POST /public/uploads)
  attachments?: { upload: string; evidenceType: string; description?: string | null }[]; // general documents (tokens)
  escalation?: { referenceNumber: string; trackingCode: string } | null;               // decided earlier-tier case
  draft?: { draftNumber: string; resumeCode: string } | null;                          // removed after submission
}
export interface ComplaintSubmissionResult {   // existing fields plus:
  hasReceipt: boolean; escalatedFrom: string | null; attachedFiles: number;
}
```
The server enforces each service's rules: required document slots and the category's `requiredAttachments`, the
contact rule, the identity modes, `subjectMode`/`descriptionMode`, and the escalation (the earlier case must be decided,
not already escalated and within the deadline, if one is configured). Uploaded files are claimed in the same unit of work
as the case. The routing unit comes from the service's `routingField` when configured. Errors use the usual field paths:
`fields.<key>`, `attachments`, `attachments[i]`, `complainant.phone`, `escalation`.

### `POST /api/v1/public/uploads` (multipart `file`) → `StagedUpload` — rate limit `tracking`
### `POST /api/v1/complaints/uploads` (multipart `file`; permission `complaints.create`) → `StagedUpload`
```ts
export interface StagedUpload { token: string; fileName: string; contentType: string; sizeBytes: number; expiresAt: string }
```
Type, size and content are checked against the tenant's effective upload policy. Unused uploads expire after 24 hours
(or with the draft they belong to).

### `GET /api/v1/public/lookups/organization-units?types=branch-office` (also on `/api/v1/lookups`)
`types` (comma-separated) limits organisational units to those types; values are checked the same way on submission.

### Drafts (feature `submissionDrafts`) — rate limit `tracking`
| Method | Path | Body | Result |
|---|---|---|---|
| POST | `/api/v1/public/drafts` | `{ draftNumber?, resumeCode?, complaintType?, data, uploads?: string[], sendToEmail?, sendToPhone? }` | `{ draftNumber, resumeCode /* only when created */, expiresAt, codeSent }` |
| POST | `/api/v1/public/drafts/open` | `{ draftNumber, resumeCode }` | `{ draftNumber, complaintType, data, expiresAt }` (404 `draft.notFound`) |
| POST | `/api/v1/public/drafts/delete` | `{ draftNumber, resumeCode }` | 204 |

`data` is opaque JSON of at most 256 KB, kept for 30 days after the last save. Only the hash of the resume code is stored.

### Applicant actions on a tracked case (body includes `referenceNumber` and `trackingCode`) — rate limit `tracking`
| Method | Path | Body | Result |
|---|---|---|---|
| POST | `/api/v1/public/complaints/documents/{documentId}` | `{ referenceNumber, trackingCode }` | the PDF (receipt or decision letter) |
| POST | `/api/v1/public/complaints/escalation` | `{ referenceNumber, trackingCode }` | `EscalationPrefill` (400 with the reason code, e.g. `escalation.noDecision`, when not available) |
| POST | `/api/v1/public/complaints/rating` | `{ referenceNumber, trackingCode, stage: 'intake' \| 'decision', stars: 1..5, comment? }` | `PublicTrackingResult` |
| POST | `/api/v1/public/complaints/attachments` (multipart) | `file, referenceNumber, trackingCode, evidenceType, description?` | `EvidenceItem` (only while the case is open; rate limit `public-submit`) |

```ts
export interface EscalationPrefill {
  parentReference: string; target: CodeLabel; decisionNumber: string | null; decisionDate: string | null;
  fields: Record<string, unknown>;            // carried-over values for the next-tier form
  complainant: { fullName; phone; email; preferredLanguage } | null; confidentiality: string;
  autoAttachedFields: string[];               // file slots filled from the earlier case (decision letter, documents)
}
export interface PublicTrackingResult {        // existing fields plus:
  service: string | null; tier: number | null;
  documents: { id: string; title: string; issuedAt: string; verificationCode: string }[];
  escalation: { available: boolean; reason: string | null; target: CodeLabel; deadline: string | null } | null;
  escalatedFrom: string | null; escalatedTo: string | null;
  ratingStages: ('intake' | 'decision')[] | null; ratings: { stage; stars; comment; ratedAt }[] | null;
  canUpload: boolean; upload: UploadPolicy | null; evidenceTypes: Option[] | null;
}
```

### Staff case detail (additions)
`ComplaintDetail` gains `tier`, `escalatedFrom` and `escalatedTo` (`{ id, referenceNumber, complaintType, status, accessible }`) and
`ratings`. File fields in `fields` show the attached file names. `PublicTenantProfile.publicPortal` gains `drafts` and `rating`.

### Reports
New metrics: `complaints.byType` (applications per service and tier) and `ratings.byService` (number of ratings and average
stars for the intake and for the decision, per service).
