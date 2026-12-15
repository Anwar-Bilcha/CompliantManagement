# Translations

This guide is for administrators and for whoever coordinates translators. It explains where GCMP's texts live, how a
missing translation falls back, and how to send texts out for translation and bring the translations back with
`scripts/translations.py` (Python 3.10 or later, no extra packages).

## Where the texts live

| Kind of text | Where | Built-in languages |
|---|---|---|
| **Interface**: screens, menus, buttons, form messages | `src/frontend/src/locales/<lang>/common.json`. Each language is loaded on demand, through the `LOADERS` map in `src/frontend/src/core/localization/i18n.ts`. | en, am, om |
| **Server texts**: validation and error messages, report columns, export headings, case history, main menu, identity choices | Written into the backend for en, am and om. Other languages come from `configuration/platform/server-translations/<lang>.json`. | en, am, om |
| **Office configuration**: complaint types and categories, workflow stages and actions, statuses, lists, units, roles, checklists, documents, reports, holidays, branding, terminology | Localized texts in the tenant package `configuration/tenants/<tenant>/*.json`, for example `{ "en": "Closed", "am": "ተዘግቷል" }` | per tenant |
| **Notifications**: SMS, email and in-app messages | One template per event, channel, recipients and language in `notifications.json`, copied into the tenant database (see [notifications.md](notifications.md)) | per tenant |
| **Language names** in the language menu | `configuration/platform/platform.json`, `languages[].nativeName` | all |

A language has full interface resources when `platform.json` sets `"uiResources": true` for it. A tenant offers the
languages listed in `tenant.json#supportedLanguages`.

## Language chain and fallbacks

Each language has a **chain**: the language itself, its fallbacks from `localization.json#fallback`, the tenant's default
language, and English. For Harari AG, Harari falls back to Amharic and then English (`har → am → en`), and Afaan Oromoo
falls back to English (`om → en`).

* **Interface**: any key missing from a language's `common.json` is taken from the next language in the chain. A language
  without its own file uses the chain for everything.
* **Server and configuration texts**: the first language in the chain that has a non-empty text is used.
* **Notifications**: the dispatcher uses a template in the recipient's preferred language. If there is none, it tries
  `notifications.json#fallbackLanguage` and then the chain. A message is never mixed: either the whole template exists
  in a language or the fallback template is used.
* Values inserted into messages, such as stage names or categories, come from the configuration texts in the same
  language, through the chain.

So a partial translation is safe: untranslated texts appear in the fallback language.

## The translation workbook

A workbook is one JSON file per tenant and language pair. Translators can edit it in any text editor that saves UTF-8.
It contains:

* `_instructions`: what translators must do, in English (and in Amharic when Amharic is the source);
* `meta`: source, target and reference languages, tenant, date and counts;
* `sections`, each with a `title`, a `source` and `entries`:

| Section | Entry name (id) | Example |
|---|---|---|
| `ui` | interface key | `portal.trackTitle` |
| `server` | server text id | `messages.required`, `reportColumns.status`, `navigation.reports` |
| `office-configuration` | `<file>:<place in the file>` (list items by code, key or date, else by position) | `appeal-rules:panels.voteOptions[uphold].label` |
| `notification-templates` | `<template code>.subject` or `.body` | `complaint-submitted-sms-am.body` |
| `language-name` | `languages.<code>.nativeName` | `languages.har.nativeName` |

Each entry has the source text, an empty field for the target language, the reference text and, where useful, a
`note`:

```json
"complaints.created": {
  "am": "ቅሬታ {{reference}} ተመዝግቧል።",
  "har": "",
  "en": "Complaint {{reference}} has been registered.",
  "note": "Keep unchanged: {{reference}}"
}
```

### Export

```
python scripts/translations.py export --tenant harari-ag --source am --target har --reference en --out GCMS-har.json
```

The workbook contains every text of the current repository. Translations already in the repository are filled in, so
translators can review them. For a later round, pass the workbook that was sent out last time (or the filled-in copy
that came back):

```
python scripts/translations.py export --tenant harari-ag --source am --target har --out GCMS-har-2.json --previous GCMS-har.json
```

With `--previous`:

* translations of unchanged texts are carried over;
* new entries get a note starting with `New`;
* entries whose source text changed get a note starting with `Changed since the previous workbook`. Their target field
  is left empty, and the note shows the previous source text and translation;
* a previous translation with wrong placeholders is not carried over, and the note says why.

Workbooks made before template codes were used (ids such as `complaint-submitted.sms.body`) are matched to the first
source-language template of that event and channel.

### What translators must and must not do

They must:

* fill in only the target-language field (for example `"har"`);
* keep every placeholder exactly as written, both `{ReferenceNumber}` and `{{count}}`. They may move a placeholder within
  the sentence;
* keep `\n` line breaks in multi-line texts (emails, letters);
* translate both `_one` (singular) and `_other` (plural) forms;
* keep SMS texts short. The note gives the limit;
* use the formal register and the official names of offices, directorates and laws;
* leave a field empty when unsure, and add `"comment": "..."` to the entry for questions.

They must not:

* change the source or reference texts, the entry names, or the file structure (quotes, commas, braces);
* translate, rename or remove placeholders, or add new ones;
* add HTML or formatting. Emails get the platform layout automatically.

### Import

Always check first with `--dry-run`, which writes nothing:

```
python scripts/translations.py import --workbook GCMS-har-filled.json --dry-run
python scripts/translations.py import --workbook GCMS-har-filled.json
```

The import uses `meta.targetLanguage` and the tenant named in `meta`. `--tenant` overrides the tenant.

For each entry it does the following:

* An empty translation is skipped, so that text keeps falling back.
* An entry is **rejected** when its placeholders differ from the source text, when it contains a stray brace, or when
  its id no longer exists.
* For notification templates, the result must also pass the configuration validator's template rules: allowed
  placeholders, sensitivity per channel, mandatory placeholders, and a subject for email and in-app. A new email or
  in-app template needs both the subject and the body translated. SMS texts longer than the tenant's
  `delivery.smsMaxSegments` produce a warning.
* A warning is shown when the source text changed after the workbook was exported. Translator comments are listed.

The import prints a table per section (applied, changed, empty, rejected). If any entry is rejected, **nothing is
written** and the exit code is 1. Correct the workbook, or run with `--allow-partial` to apply the valid entries anyway
(exit code 0). Running the same import again changes nothing.

### What an import changes in the repository

| Section | Change |
|---|---|
| `ui` | Creates or updates `src/frontend/src/locales/<lang>/common.json` with the translated keys only. When the language is new, it also adds a loader line to `LOADERS` in `i18n.ts` and sets `"uiResources": true` for the language in `platform.json`. |
| `server` | Writes `configuration/platform/server-translations/<lang>.json` as `{ "<id>": "<text>" }`. The backend reads it for languages that are not built in. |
| `office-configuration` | Adds or updates the `"<lang>"` value in each translated text of `configuration/tenants/<tenant>/*.json`. |
| `notification-templates` | Adds a template per translated message to `notifications.json`. Its code is the source template's code with the language suffix replaced (`…-sms-am` → `…-sms-har`), and its name, event, channel and recipients are copied from the source template. Existing templates in the target language are updated. |
| `language-name` | Updates `nativeName` in `platform.json`. |

Server text ids map to the backend as follows:

| Workbook id | Backend text |
|---|---|
| `messages.<key>` | `ServerMessages` key `<key>` (for example `messages.mfa.invalidCode` → `mfa.invalidCode`) |
| `caseHistory.<x>` | `ServerMessages` key `event.<x>` |
| `reportColumns.<x>` | `ServerMessages` key `col.<x>` |
| `exportHeadings.<x>` | `ServerMessages` key `export.<x>` |
| `navigation.<key>` | main menu item `<key>` in `ClientConfigurationService` |
| `identityMode.<code>` | identity choice in `ComplaintSubmissionService.ConfidentialityLabel` (`standard` is the default branch) |

Hand-written files keep their layout. Only the translated values are inserted, one-line objects stay on one line, and
line endings are kept. Before writing, the tool checks that each edited file contains exactly the previous data plus
the translations.

Note: once a language has `"uiResources": true`, the backend tests expect permission and module names in that language
(`permission-catalog.json`, `feature-catalog.json`). These texts are not part of the workbook yet.

## Reviewing a translation

1. Run the import with `--dry-run`. Settle the rejected entries, the source-changed warnings and the translator
   comments with the translator.
2. Import, then review the change with `git diff`. Look for untranslated text copied over, wrong names, and SMS
   warnings.
3. Run the tests: the frontend locale tests, and the backend `ShippedConfigurationTests`, which validate every shipped
   configuration package.
4. Have a native speaker check the result in a test environment. They should switch the language in the interface,
   walk through the public portal and the main case screens, and send test notifications from the template editor.
5. Commit the change, naming the workbook it came from.

## Bringing translations to users

* **Interface resources, server translations and `platform.json`** are part of the platform. They reach users with the
  next platform build and deployment.
* **A running tenant does not read its package files.** It uses its active configuration version, which is stored in
  the database. To use the new office-configuration texts and templates, apply the same changes to a new configuration
  version:
  1. *Create draft*.
  2. Update the changed sections.
  3. *Validate*, then *Submit for approval*.
  4. A **second authorised person** approves and activates it (four-eyes rule).

  See [configuration-guide.md](configuration-guide.md#changing-configuration-safely).
* Notification templates are imported into the tenant database on activation **only if they are missing**. To change
  the wording of a template the tenant already has, use the template editor, which keeps a version history.
* The changed package files are used as they are for tenants created afterwards.
