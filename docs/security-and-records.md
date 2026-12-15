# Security and records management

This guide covers how GCMP protects accounts and records, for administrators and operators: two-step verification,
the tamper-evident audit trail, records retention and legal hold, verifiable letters, citizen accounts and watermarked
evidence copies. It assumes the platform is already deployed. Deployment and backups are in
[operations.md](operations.md); notifications are in [notifications.md](notifications.md).

## Two-step verification (MFA)

Two-step verification is **set per user and optional by default**. There is no tenant-wide or platform-wide switch.

| Who | What they can do |
|---|---|
| Every staff user and platform administrator | **Account security** (user menu) → turn on two-step verification, change the method, get new recovery codes, turn it off with a code |
| Tenant administrator (`admin.users`) | Edit a user → **Require two-step verification**. That user must set it up at their next sign-in and cannot turn it off. **Reset two-step verification** (row action) helps a user who lost their phone. |

Methods:

* an authenticator app: TOTP (RFC 6238), 30-second codes, with replay protection;
* a code by email or SMS, sent through the tenant's delivery integration (valid 10 minutes, at most one every 45 seconds);
* ten **recovery codes** issued at enrolment, each usable once.

Sign-in:

1. The user enters their user name and password.
2. When the account uses two-step verification, the API answers `{ mfaRequired: true, challengeToken, … }` instead of a
   session. The challenge token is a signed token that is valid for 10 minutes and works for that sign-in only.
3. The user enters a code. Five wrong codes lock the account like five wrong passwords.

Authenticator keys are sealed with ASP.NET Core Data Protection. If the keys are lost, users enrolled with an
authenticator app must be reset. API: `/auth/mfa/{verify,send,setup}`, `/platform/auth/mfa/...` and `/me/mfa/...`
([api-contract.md](api-contract.md)).

## Tamper-evident audit trail

Every audit record (tenant and platform) stores a sequence number, the SHA-256 hash of its content, and the hash of the
previous record. A chain head per tenant, protected by a concurrency check, serialises writers so the chain never
forks.

* The application never changes or deletes audit records: such a save is refused.
* **Administration → Audit trail → Check integrity** (and **Platform → Tenants** for the platform trail) re-computes the
  chain and reports the first record that was changed, removed or inserted, including removal of the newest records.
  Records written before this feature existed are reported as unchecked.
* Retention may delete the oldest records. The oldest remaining record then anchors the chain, so the rest stays
  verifiable.

For stronger protection, let the application's database account only insert and read audit records. Run the retention
purge with a separate account, or turn the purge off by setting a long `auditRetentionYears`.

```sql
-- SQL Server
DENY UPDATE, DELETE ON dbo.AuditRecords TO gcmp_app;
DENY UPDATE, DELETE ON dbo.PlatformAudit TO gcmp_app;
-- PostgreSQL
REVOKE UPDATE, DELETE ON "AuditRecords", "PlatformAudit" FROM gcmp_app;
```

## Records retention and legal hold

`data-retention.json` in each tenant package sets the policy. A background worker applies it every six hours. Instances
coordinate through the database, so the worker is safe to run on several instances.

| Setting | Effect |
|---|---|
| `archiveAfterClosureMonths` | Closed complaints are marked archived. |
| `evidenceRetentionYears` | Evidence files of complaints closed for longer are deleted. The record and its hash stay. |
| `complaintRetentionYears` | When it ends, the complaint is proposed for disposal, or disposed of directly if `disposalRequiresApproval` is false. |
| `auditRetentionYears` | Older audit records are deleted. The purge itself is audited. |
| `legalHoldEnabled` | Allows legal holds. |

* **Legal hold** (`records.legal-hold`): the case's side panel → **Place legal hold** with a reason. A held case is never
  disposed of, and its evidence is never purged.
* **Disposal decisions** (`records.dispose`): **Administration → Records retention** lists the proposals.
  * Approve: the case is disposed of at once.
  * Reject: give a reason. The case is proposed again after a year.
* **Disposal removes:**
  * the complainant's name and contact details;
  * the subject, description and form values;
  * notes, event remarks, decision summaries and appeal grounds;
  * checklist answers;
  * the bodies of notification messages;
  * evidence and document files.

  It **keeps:**
  * the reference number, category, status, dates and decision numbers, for statistics;
  * every audit record of the disposal.

## Letters and receipts with verification

Templates live in `document-templates.json`. Staff with `documents.issue` issue documents from the case → **Documents**
tab, in the complainant's language or a chosen one. The decision letter is offered only once a decision exists.

* Each document is rendered as PDF and stored unchanged. Its SHA-256 fingerprint is recorded.
* Each document gets a verification code such as `K7Q2-M9XD-4HPA`, printed with a QR code when the template has
  `"qrVerification": true`.
* Anyone can open `<PublicBaseUrl>/verify/<code>?tenant=<id>`. The check shows whether the document is valid or was
  revoked, with the title, the case reference, the issuer, the issue date and the fingerprint. It shows no personal data.
* **Revoke** (with a reason) makes the check report the document as revoked. Revoking never deletes the document.

## Citizen accounts (optional)

Citizen accounts are available where the tenant switches on the feature `citizenRegistration` in `modules.json`. It is
on for the demo municipality and off for Harari AG.

* On the public portal, **My complaints** → enter an email address or phone number → enter the one-time code. This
  creates the account on first use and verifies the contact. Codes are valid 10 minutes; at most five codes per hour
  per address, and five wrong attempts per code.
* A signed-in citizen sees:
  * the complaints they submitted while signed in;
  * complaints recorded with the same verified email address or phone number.

  They can follow them and answer information requests without the tracking code.
* Citizen sessions use their own refresh cookie and are refused on every staff endpoint. Citizen accounts never appear
  in staff user lists or lookups.

## Watermarked evidence copies

For PDF, JPEG and PNG evidence, the evidence list offers a **watermarked copy**. It is a PDF that names the case, the
person and the time on every page, for sharing or printing.

* PDF pages are kept and overlaid with the watermark, using QuestPDF's document operations (qpdf).
* Images are placed on a PDF page.
* Before the copy is made, the original's integrity is checked. Each copy is recorded in the evidence access log.
* The original file is never modified.

## Operating checklist

* Encourage every administrator and approver to turn on two-step verification, and require it per user where policy
  demands.
* Protect the Data Protection keys (certificate, see [operations.md](operations.md#data-protection-keys)) and back them
  up with the databases.
* Check audit integrity regularly, for example monthly, and after any database maintenance.
* Review pending disposals at least monthly. Check legal holds when the related proceedings end.
