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
| `issueDocument: "<template code>"` | Issues the document automatically when the action completes (e.g. `decision-letter` on the action that records the decision). The applicant can download it from the tracking page. |

An appeal level (`appeal-rules.json`) is applied as configured: a decision taken on an appealed case must come from a user
with the level's `reviewAuthorityRole` and use one of its `decisionTypes`; `requiredAttachments` must be on the case before
the appeal is filed; the deadline is counted from the decision date (`deadlineBasis: "decision-date"`).

## Services, forms and documents (complaint-categories.json)

A **complaint type** is a service the public applies for. Besides `code`, `label`, `description` and `workflow`:

| Property | Meaning |
|---|---|
| `tier` | Position in a tiered grievance ladder (shown to applicants and staff). |
| `instructions`, `acknowledgeInstructions` | Instructions and eligibility rules shown before the form (one paragraph per line; lines starting with `- ` are bullets). With `acknowledgeInstructions` the applicant must confirm them. |
| `subjectMode`, `descriptionMode` | `required` (default), `optional` or `hidden`. A hidden subject is composed from the service name and the option chosen in `summaryField`. |
| `contactRule` | `phone-or-email` (default), `phone`, `email` or `phone-and-email` (public applications). |
| `identityModes` | Which of `public`, `confidential`, `anonymous` the service accepts (limited further by the tenant's features). |
| `routingField` | A required select of `organization-units`: the unit the applicant chooses becomes the routing unit, so the case goes to that unit's head role. |
| `additionalEvidence` | `false` hides the general document uploader when the form has named document slots only. |
| `nameLabel` | Replaces the label of the applicant's name (e.g. "full name with grandfather's name"). |
| `receiptTemplate` | Document template issued automatically at submission (registration receipt with QR verification). |
| `escalation` | `{ from: [types], deadlineDays?, requireDecision, parentDecisionField?, prefill: { targetKey: source } }`: a decided case of a `from` service can be taken to this one from the tracking page. The new application is a separate case linked to the earlier one. Fields with the same key carry over; `prefill` adds others from `fields.<key>`, `files.<key>` (documents in a slot), `decision.date`, `decision.number` or `case.referenceNumber`. The earlier decision letter fills `parentDecisionField`. |

Fields may carry `group` (a code from `fieldGroups`, each with a `label` and the wizard `step` it appears on: `about`,
`details` or `attachments`) and `retain: true` (a statistical value kept when personal data is disposed of at the end of the
retention period). `options.unitTypes` limits an `organization-units` select to unit types (e.g. `["branch-office"]`).

**Document slots** are fields of type `file` with an `evidenceType` (and `multiple`/`maxFiles` when more than one file is
allowed). Applicants upload the files while filling in the form; the server checks type, size and content, and claims them
when the application is submitted, enforcing required slots and the category's `requiredAttachments`. File fields are not
allowed in workflow actions.

`tenant.json` may set `uploads: { maxFileSizeMb, maxFiles, allowedExtensions }` to make the platform upload policy stricter
for the tenant (never looser). Features `submissionDrafts` (save and resume an application) and `serviceRating` (1–5 star
rating of the intake and of the decision) are switched on in `modules.json`.

## Changing configuration safely

1. Configuration → *Create draft* (copy of the active version) and edit sections with the structured editors.
2. *Validate* — errors block submission; warnings are advisory (e.g. missing translations, low colour contrast).
3. Review the *difference* against the active version and *Submit for approval*.
4. A different authorised person *Approves* and *Activates*. The previous version is archived; open cases keep their pinned version.

The files under `configuration/tenants/<tenant>` are imported only when a tenant is first created. To bring a changed
package into a running installation, `scripts/push-config-draft.ps1 -BaseUrl <url> -Tenant <tenant> -UserName <administrator>`
does steps 1 to 3 for you: it creates a draft, replaces every section with the package's file, validates and submits.
It never approves, so step 4 stays with a second person. The account needs `admin.configuration` and must sign in
without two-step verification; otherwise use the Configuration page. Activation adds roles and notification templates that are new
in the package. Roles and templates that already exist are managed on their own pages, and a configuration change never
overwrites them.
