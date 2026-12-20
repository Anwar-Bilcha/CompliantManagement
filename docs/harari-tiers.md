# Harari Attorney General Bureau: four-tier grievance service

This describes how GCMP implements the Bureau's four workflow documents (Tier 1 Woreda / Branch Office, Tier 2 Directorate
/ Work Process, Tier 3 Deputy Bureau Head, Tier 4 Attorney General / Bureau Head). The gap survey that led to it is
`docs/audit/AGSurvey.html`; its last section gives the status of each finding. Points marked **to confirm** are working
assumptions: the documents do not settle them, and the Bureau should confirm or correct them before go-live.

## The applicant's journey

The public portal follows the documents' three steps for every tier:

1. **Start and read instructions.** The applicant chooses the language (header) and the service: one of the four tiers,
   or the other services the Bureau keeps (administrative complaint, ethics report). The tier's instructions are shown in
   the applicant's language, taken word for word from the documents, and must be acknowledged.
2. **Fill in the form.** Applicant profile (name, age, sex, address, phone, email), case and file references, prior
   decision details with the brief summary, document uploads (10 MB per file) and additional comments. The fields,
   their required/optional rules and their labels in English, Amharic, Afaan Oromoo and Harari are those of the
   documents' field tables: 18, 19, 21 and 23 fields. *Save as draft* keeps the application for 30 days; the applicant
   continues later, on any device, with the draft number and resume code (sent by email or SMS on request). *Back*
   returns to the previous step, up to the instructions.
3. **Confirmation and routing.** The form and every file are validated by the server: required documents, size, type
   and content. Only then is a tracking number issued, with a registration receipt (PDF with a QR code). The case goes to
   the head of the office the applicant chose (Tier 1 and 2), or to the Deputy Bureau Head or the Attorney General. They
   are notified by email, SMS and in-app.

When the tier's head issues the **written decision**, the decision letter (numbered, QR-verifiable) is produced
automatically. The applicant downloads it from the tracking page, can rate the service (1–5 stars, once for the
application and once for the decision), and, while the case is open, can add documents with the tracking code.

**Escalation.** On the tracking page of a decided case the applicant chooses *Apply to the next level*. The next tier's
form opens pre-filled: profile, file numbers, the earlier office and decision dates. The earlier decision letter (and the
earlier decisions already in the case) are attached to the matching document slots, so the applicant does not upload
what the Bureau already holds. The new application is a separate case with its own reference and tracking code, linked
to the earlier one; staff see both directions on the case page. An applicant whose earlier decision was given on paper
applies directly to the higher tier and uploads it, as the documents describe.

## Configuration (configuration/tenants/harari-ag)

| Item | Where | What |
|---|---|---|
| Services | `complaint-categories.json` → `complaintTypes` `tier-1` … `tier-4` | instructions, hidden subject/description, phone required, identity public or confidential only, routing field, receipt, escalation from the previous tier |
| Forms | `complaint-categories.json` → `commonFields` (shown for the tiers only), categories `TIER1-GRIEVANCE` … `TIER4-GRIEVANCE`, `fieldGroups` | document slots are `file` fields with their evidence types |
| Workflows | `workflows.json` → `tier-1-grievance` … `tier-4-grievance` | admissibility review → examination and decision → closed with the written decision (or declared not admissible); request information from the applicant; reopen. The decision action issues the decision letter |
| Units | `organization.json` | unit types `branch-office` and `work-process`; nine Woreda/Branch Offices under `BRANCH-OFFICES` |
| Roles | `roles.json`, `permissions.json` | `branch-head` (Tier 1), `directorate-head` (Tier 2), `decision-maker` = Deputy Bureau Head (Tier 3), `attorney-general` = Attorney General / Bureau Head (Tier 4) |
| Lists | `reference-data.json` | `sex`, `grievance-summary`, evidence types `detailed-petition`, `branch-response`, `tier1/2/3-decision` |
| SLA | `sla-rules.json` | `tier-intake` (5 working days), `tier-decision` (15 working days, extendable by 10) |
| Uploads | `tenant.json` → `uploads.maxFileSizeMb: 10` | stricter than the platform's 20 MB |
| Features | `modules.json` | `submissionDrafts`, `serviceRating` |
| Notifications | `notifications.json` | `complaint-submitted` now also tells the responsible head (email, SMS, in-app) |
| Reports | `reporting.json` | applications by service and tier; service ratings; dashboards for branch and directorate heads |

The institution is named "Attorney General Bureau" and the Tier 3/4 roles carry the documents' titles in all
languages. The earlier `legal-appeal` service (an appeal on a criminal justice decision) is retired, because the tiers
replace it. Its cases stay readable on the configuration version they were filed under.

## Assumptions to confirm with the Bureau

| # | Assumption | Where to change it |
|---|---|---|
| A1 | One branch office per administrative woreda (Amir-Nur, Abadir, Shenkor, Jin'Eala, Aboker, Hakim, Sofi, Erer, Dire-Teyara). **To confirm**: the real list of branch offices and their heads. | `organization.json`, users |
| A2 | Tier 2 can be addressed to any directorate (Complaint Handling, Criminal Justice, Civil Justice, Ethics and Discipline, Legal Audit). No work processes are configured yet: **to confirm** which exist. | `organization.json` (type `work-process`) |
| A3 | Tier 1 is decided by the head of the branch office the grievance is about, as the documents say. The federal model routes it to a separate monitoring directorate. **To confirm.** | `workflows.json` (role), `complaintTypes[tier-1].routingField` |
| A4 | Options of "Brief Summary of Grievance" (the documents give none): decision not to prosecute or to close the file, undue delay, objection to the charge, refusal to receive a petition, conduct of a prosecutor or staff member, other. **To confirm.** | `reference-data.json` → `grievance-summary` |
| A5 | Time limits (the documents give none): 5 working days to accept a grievance, 15 to decide (extendable by 10); no deadline for escalating to the next tier. **To confirm.** | `sla-rules.json`, `complaintTypes[].escalation.deadlineDays` |
| A6 | The Deputy Bureau Head is the role that also approves other decisions (`decision-maker`). **To confirm** it is the same office. | `roles.json` |
| A7 | Sex is recorded as male/female; age in years (1–120). **To confirm.** | `reference-data.json`, field `age` |
| A8 | Harari texts come only from the documents (service names, instructions, field and document labels). The rest of the interface falls back to Amharic until the translation workbook returns. | `docs/translations.md` |
| A9 | Afaan Oromoo spelling follows the documents ("Daayirektoreetii", "Abbaa Alangaa Waliigalaa", "Biiroo"). **To confirm** with an Afaan Oromoo reviewer. | all `om` texts |
| A10 | "Date Petition Submitted" is read as the date of the original petition (to the prosecutor or police), a field the applicant fills in. **To confirm.** | field `petitionDate` |

## Switching it on in an existing installation

New installations import the package on first start. An installation that already runs Harari AG needs five steps:

1. **Deploy the new build and restart.** The database migration `AddTiersDraftsRatings` is applied automatically
   (`Database:AutoMigrate`), or with `Gcmp.Api --migrate`. It only adds tables and columns.
2. **Create the configuration version** from the package:
   `./scripts/push-config-draft.ps1 -BaseUrl <url> -Tenant harari-ag -UserName <tenant administrator>`. This creates a
   draft, loads every section, validates it and submits it for approval. The account must sign in without two-step
   verification. Otherwise, or by choice, use the structured editors on Administration → Configuration.
3. **Approve and activate** (a second person: the Attorney General, permission `admin.configuration.approve`). Activation
   adds the new roles (`branch-head`, `directorate-head`) and the new notification templates. Roles and templates that
   already exist are never overwritten by a configuration change.
4. **Update the two existing roles** on Administration → Roles. For *Deputy Attorney General* (`decision-maker`) and
   *Attorney General* (`attorney-general`), add the permissions *Close cases* and *Reopen closed cases*, which the Tier 3
   and Tier 4 "declare not admissible" and "reopen" actions require. Rename them to *Deputy Bureau Head* and *Attorney
   General / Bureau Head*, as the documents title them; the package texts are in `roles.json`.
5. **Create the head users** on Administration → Users: one `branch-head` per branch office (unit = that office) and one
   `directorate-head` per directorate (Complaint Handling, Criminal Justice, Civil Justice, Ethics and Discipline, Legal
   Audit). A fresh development database gets these users from `configuration/dev-seed/harari-ag.users.json` (for example
   `branch.abadir`, `head.criminal`).

Cases filed before activation continue on their own configuration version.
