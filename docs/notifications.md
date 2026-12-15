# Notifications: email, SMS and in-app

GCMP tells complainants and staff about every workflow event by email, SMS and (for staff) in-app notifications.
Tenants decide what is sent and with which wording. Platform administrators decide which email server and SMS gateway
deliver the messages.

## How a notification is produced

1. A workflow transition lists the events it raises in `workflows.json` (`"notify": "event"` or `"notify": ["a", "b"]`).
   Submissions raise `complaint-submitted`, the SLA monitor raises `deadline-approaching` / `deadline-exceeded`, and a
   complainant's answer on the tracking page raises the `notify` events of the transition marked `complainantResponse`.
2. `notifications.json` enables the event and lists its channels (`email`, `sms`, `in-app`) and recipient types
   (`complainant`, `assigned-officer`, `responsible-role`, `supervising-officer`, `panel-member`, …).
3. For every channel and recipient, the dispatcher picks the active template for that event, channel and recipient type.
   It uses the recipient's preferred language, then the tenant's fallback language, then the language chain. The
   placeholders are filled in and the **rendered text is stored** with the message.
4. In-app messages are delivered immediately. Email and SMS messages are queued (`NotificationMessages`, status
   `Pending`) and sent by `NotificationDeliveryWorker` every 15 seconds.
5. Several API instances can deliver at the same time: each message is first claimed with a short database lease
   (`LeaseOwner`, `LeaseUntil`), so it is sent once.
6. Each message records the provider that accepted it and the provider's message id (`Provider`, `ProviderMessageId`).
   Temporary failures are retried (`delivery.maxRetries`, `delivery.retryDelaySeconds × attempt`). Permanent failures
   are marked `Failed` at once: an invalid address, a phone number the gateway rejects, or a recipient the mail server
   refuses.

Sensitive placeholders follow `notification-catalog.json#sensitivityRules`. Internal data such as `{Remarks}`,
`{ComplaintSubject}` or `{CaseLink}` can only appear in in-app messages. Staff emails and SMS therefore name the case
and ask the reader to sign in.

### Events

| Event | Raised by (shipped configuration) | Default recipients |
|---|---|---|
| `complaint-submitted` | public or staff submission | complainant |
| `complaint-registered` | register, accept-and-assign | complainant |
| `complaint-rejected` | reject-intake, dismiss, decline | complainant |
| `complaint-referred` | refer | complainant |
| `complaint-assigned` | assign, reassign, route | assigned officer / responsible role |
| `investigation-started` | assign (Harari AG) | complainant |
| `information-requested` | request-information | complainant |
| `information-received` | the complainant's answer, or staff recording it | complainant and the staff now responsible |
| `case-forwarded` | internal hand-overs (findings submitted, returned for correction, recommendation, panel concluded, remand, work completed, sent back) | staff now responsible |
| `complaint-escalated` | fast-track | responsible role |
| `panel-review-started` | convene-panel | panel chair and members |
| `decision-approved` | approve-decision | assigned officer |
| `decision-issued` | approve-decision, decide-appeal | complainant |
| `complaint-closed` | close (service requests) | complainant |
| `complaint-reopened` | reopen | complainant and the responsible role |
| `appeal-filed` | file-appeal | complainant and the responsible role |
| `deadline-approaching` / `deadline-exceeded` | SLA monitor (plus the SLA escalation role on all configured channels) | assigned officer, responsible role / supervisor |

`execution-order-issued` is in the catalog but nothing raises it yet. "Responsible role" means the people who hold the
task of the stage the case has just entered.

`ShippedConfigurationTests.Every_raised_event_is_delivered_by_email_and_sms` makes sure every event a shipped workflow
raises is enabled for email and SMS. It also checks that each channel and recipient has a template in the tenant's
default language and in English. The configuration validator warns (`template.missing`) when an enabled event has no
template for one of its recipients.

### Templates for tenants that already exist

Templates are copied from the configuration package into the tenant database, where the template editor manages and
versions them. Templates that the active configuration defines but the database lacks (matched by `code`) are imported:

* when a tenant is created;
* when a configuration version is activated;
* at start-up.

Templates that already exist are never overwritten. To roll new events and templates out to an existing tenant, change
`notifications.json` and `workflows.json` in a new configuration version. The version must then be approved by a
second person and activated. The templates are imported on activation.

### Delivery log (tenant administrators)

**Administration → Delivery log** (`admin.notifications`) lists every email and SMS with its status, attempts, last
error, provider and provider message id. Recipient addresses are masked and message bodies are not shown. After the
cause of a failure is fixed (provider settings, a wrong address), **Send again** queues a failed message again, and
**Send all failed again** queues every failed message.

## Delivery integrations (platform administrators)

Platform administrators configure delivery at **Platform → Integrations** (`/platform/integrations`). For each channel
(Email, SMS) they can set:

* a **platform default**, used by every tenant;
* a **tenant setting**, used by that tenant only. "Use these settings" can be switched off to fall back without
  deleting it.

The provider is chosen in this order: the tenant setting, the platform default, the tenant package's `integrations.json`
(secrets from secure configuration, see below), and finally the development log.

The summary table on the page shows, for every tenant, which provider delivers each channel and where that setting
comes from. The page also offers:

* **Check connection**: signs in to the mail server, or checks the credentials with Twilio or Africa's Talking, without
  sending anything.
* **Send test message**: sends a short message to an address or phone number you enter.

The result of the last test is kept and shown. All changes and tests are recorded in the platform audit trail without
secret values.

### Secrets

Passwords, tokens and API keys are write-only. The API reports whether a secret is set, never its value. Leaving a
secret field empty keeps the stored value.

Secrets are encrypted with ASP.NET Core Data Protection (purpose `Gcmp.Integrations.Secrets.v1`). The keys live in
`DataProtection:KeysPath` (default `data/keys`).

* Put the keys on persistent storage that every API instance shares.
* Protect the keys at rest, for example with a certificate or a cloud key vault. The development setup stores them
  unprotected, and logs a warning saying so.
* Back up the keys. Without them the stored secrets cannot be decrypted, and the Integrations page then reports them as
  not set so they can be entered again.

### Email (SMTP)

| Setting | Notes |
|---|---|
| Host, port, encryption | `starttls` (port 587), `ssl` (implicit TLS, port 465) or `none` |
| User name, password | For Gmail, use an **app password** (Google account, Security, App passwords) |
| Sender address / name | Gmail always sends from the signed-in account. Leave the name empty to use each tenant's name (`integrations.json#email.fromName`, otherwise the tenant name) |
| Reply-to, timeout | Optional |
| Send every message to | Testing only: every message goes to this address, and the subject names the real recipient |

Emails are multipart: the plain text written in the template editor, plus the platform's branded HTML layout. They
carry `Auto-Submitted: auto-generated`.

Some networks block port 587. The development machine used here could reach `smtp.gmail.com` on 465 but not on 587, so
the development setting uses `ssl` on port 465. A consumer Gmail account has a daily sending limit (about 500
recipients). For production, use an institutional mail server or a transactional email service.

### SMS gateways

Phone numbers are converted to international format before sending. With the **default country code** (default `251`),
`0911223344` becomes `+251911223344`.

| Provider | Request | Needs |
|---|---|---|
| AfroMessage | `POST {baseUrl}/api/send`, JSON `{to, message, from, sender}`, `Authorization: Bearer <token>`. Success means `acknowledge = success`, and the message id comes from `response.message_id`. | API token; optional identifier id and sender name |
| Twilio | `POST /2010-04-01/Accounts/{sid}/Messages.json` (form), basic authentication. A sender starting with `MG` is used as a messaging service. | Account SID, auth token, sender |
| Africa's Talking | `POST /version1/messaging` (form) with the `apiKey` header. Each recipient's `statusCode` 100–102 means accepted. The sandbox environment uses `api.sandbox.africastalking.com`. | User name, API key, optional sender id |
| Custom HTTP | Any API: GET or POST (JSON or form), with bearer, API-key header, basic or no authentication. The URL or body uses `{to}`, `{toDigits}`, `{message}` and `{sender}`, which are URL-encoded or JSON-escaped as needed. Optional checks: text the response must contain, and the path of the message id in the response (for example `response.message_id`). | URL, body template, credentials |

HTTP 4xx answers (except 401, 403, 408 and 429) are treated as permanent. Authentication errors, rate limits, server
errors and AfroMessage errors returned with HTTP 200 (such as a low balance) are retried.

### Configuring integrations in the tenant package instead

Deployments that keep everything in configuration can set the provider in `integrations.json`. The secrets stay in
secure configuration:

```json
{ "email": { "provider": "smtp", "fromAddress": "no-reply@institution.gov.et", "fromName": "Complaint Office", "secretRef": "inst-smtp" },
  "sms":   { "provider": "afromessage", "senderId": "INST", "secretRef": "inst-sms" } }
```

```
Secrets__inst-smtp__host=smtp.institution.gov.et
Secrets__inst-smtp__port=587
Secrets__inst-smtp__userName=no-reply@institution.gov.et
Secrets__inst-smtp__password=…
Secrets__inst-sms__token=…
```

Every setting name in the tables above can be given this way, as `Secrets:<secretRef>:<setting>`. Settings made on the
Integrations page take precedence over the package.

## Tests

* `SmsGatewayTests` records the HTTP requests of every SMS adapter, checking URLs, authentication, encoding, response
  parsing and which errors are retried. It also covers phone-number conversion.
* `NotificationDeliveryTests` runs the real MailKit sender against an in-process SMTP server (`FakeSmtpServer`). It
  covers:
  * an information request reaching the complainant by email, and their answer reaching the responsible staff in their
    own language;
  * a forwarded case notifying the next handler rather than the previous one;
  * write-only secrets, validation, connection checks and test messages;
  * tenant settings taking precedence over the platform default;
  * access limited to platform administrators.
