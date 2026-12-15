# Tenant configuration guide

A tenant is defined entirely by a configuration package: a folder of JSON files (one per section) plus small assets such as the logo. The same files are what the administration UI edits through structured forms; ordinary administrators never need to edit JSON.

* Reference tenant: `configuration/tenants/harari-ag/` (initial customer).
* Contrasting tenant: `configuration/tenants/demo-municipality/` (fictional; different hierarchy, workflow, language set, calendar, number format and a dedicated database).
* Onboarding template: `configuration/templates/general-grievance-office/`.
* Platform catalogs (not tenant-editable): `configuration/platform/` — supported languages, modules and features, permission catalog, security defaults, notification events and placeholders.

Every package is validated by `ConfigurationValidator`; `tests/backend/Gcmp.Tests/Configuration/ShippedConfigurationTests.cs` keeps all shipped packages valid.

## Conventions

* **Localized text** is an object keyed by language code: `{ "en": "Closed", "am": "ተዘግቷል" }`. Missing translations fall back along `localization.json#fallback`, then the tenant default language, then English.
* **Codes** (`code`, `key`) are stable identifiers: letters, digits, `.`, `_`, `-`. Labels can change freely; codes should not.
* **Rules** (`visibleWhen`, `condition`, `priorityRules[].when`) use `{ "field", "op", "value" }` with `all` / `any` / `not`. Operators: `eq neq in notIn gt gte lt lte exists notExists contains`. Facts: `fields.<key>`, `values.<key>`, `subcategory`, `category`, `complaintType`, `confidentiality`, `complaint.priority|category|type|confidentiality|channel`, `case.appealLevel`, `panel.status|outcome`.

## Sections

| File | Purpose |
|---|---|
| `tenant.json` | id, names, languages, time zone, calendar (`gregory`/`ethiopic`), deployment mode, host names, reference/decision number formats (`{TENANT_PREFIX}`, `{YEAR}`, `{MONTH}`, `{CATEGORY}`, `{SEQUENCE:n}`). |
| `branding.json` | logo/favicon asset, primary/secondary/accent colours (contrast-checked), header/footer/login texts, contact details. |
| `localization.json` | language fallback chains, terminology overrides (`terms.complaint`, …), locale per language. |
| `organization.json` | unit types and the unit hierarchy (`parent`), head roles, assignment eligibility. |
| `modules.json` | enabled modules and features (dependencies are enforced). |
| `reference-data.json` | controlled lists (priority, regions, closure reasons, evidence types, decision types…). Lists may depend on a parent list (`parentList` / `parent`). |
| `complaint-categories.json` | complaint types (→ workflow), categories, subcategories, dynamic fields, required attachments, routing unit, default priority, priority rules, duplicate detection. |
| `workflows.json` | central status presentation (label, tone, icon) and workflows: stages (responsible role/unit, SLA, task label, final) and transitions (from/to, roles, permission, condition, fields, checklist, confirmation, outcome text, effects, and the notification events they raise: `notify` takes one event code or a list). |
| `legal-framework.json` | legal instruments as reference metadata and configurable checklists. Legal text is never executed. |
| `appeal-rules.json` | appeal levels, deadlines, eligible petitioners, exceptional review, panel sizes, majority rule, tie-breaker, vote options. |
| `roles.json` / `permissions.json` | the tenant's **initial** roles with access scope (`tenant`, `unit`, `assigned`, `own`) and role → permission assignments from the platform catalog. They are seeded into the tenant database as system roles when the tenant is provisioned; roles added in a later version are seeded when that version is activated. From then on roles are managed on the **Roles** page (permission `admin.roles`), where administrators edit system roles and create new ones. Configuration changes never overwrite existing roles. Workflows refer to system role codes, so those roles cannot be deactivated. |
| `sla-rules.json` / `calendars.json` | processing targets in working days, warning threshold, escalation role, priority multipliers; working days/hours and public holidays. |
| `notifications.json` | event → channels → recipient types; initial templates (afterwards managed in the template editor and versioned in the database; templates missing from the database are imported when a version is activated, existing ones are never overwritten). |
| `document-templates.json` | document layouts with placeholders (rendering engine owned by the platform). |
| `integrations.json` | email provider (`log`, `smtp`) and SMS provider (`log`, `afromessage`, `twilio`, `africastalking`, `http`), sender address/name/id; secrets are referenced by name (`secretRef`) and stored in secure configuration. Settings made by platform administrators on the Integrations page take precedence (see [notifications.md](notifications.md)). |
| `data-retention.json`, `reporting.json`, `ui-configuration.json` | retention periods; dashboard widgets per role and available reports; navigation order/labels, listing page sizes, public portal text. |

## Workflow transition effects

| Property | Effect |
|---|---|
| `assignment: { mode: "user" \| "unit" \| "clear", field }` | Assigns the case to the selected user (and their unit) or unit. |
| `fields[].bind: "priority" \| "closureReason"` | Copies the value onto the case. |
| `decision: { typeField, summaryField }` | Issues a numbered decision. |
| `appeal: { typeField, petitionerField, groundsField }` | Files an appeal at the next level; enforces deadline and eligible petitioners (exceptional review by permission). |
| `panel: { chairField, membersField }` | Convenes a review panel; members declare conflicts and vote independently; the outcome is computed by the configured majority rule. |
| `checklist: "<code>"` | Requires the checklist answers (with comments where configured) before the action is accepted. |
| `to: "$previous"` | Returns to the stage before the current one (e.g. after information is received). |
| `complainantResponse: true` | The complainant can trigger this transition from the public tracking page. |

## Changing configuration safely

1. Configuration → *Create draft* (copy of the active version) and edit sections with the structured editors.
2. *Validate* — errors block submission; warnings are advisory (e.g. missing translations, low colour contrast).
3. Review the *difference* against the active version and *Submit for approval*.
4. A different authorised person *Approves* and *Activates*. The previous version is archived; open cases keep their pinned version.
