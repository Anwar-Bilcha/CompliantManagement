# Operations runbook

For the people who deploy and run GCMP in production. Background: [architecture.md](architecture.md), schema
changes and migrations: [database-migrations.md](database-migrations.md), email and SMS: [notifications.md](notifications.md).

## Components and state

GCMP is one ASP.NET Core process (`Gcmp.Api`). It serves the REST API and the SPA, and runs two background workers:
notification delivery (every 15 seconds) and the SLA monitor (every 5 minutes). The process keeps nothing of its own;
everything that must survive a restart is in one of these places:

| What | Holds | Setting (default) | If it is lost |
|---|---|---|---|
| Platform database | tenants, configuration versions, platform administrators, refresh tokens (sessions), platform audit, email/SMS integration settings with their encrypted secrets | `ConnectionStrings:Platform` | every tenant and its configuration |
| Shared tenant database | users, roles, complaints and case history, evidence metadata, notification queue and delivery log, tenant audit trail, for every tenant with `deploymentMode: SharedDatabase` | `ConnectionStrings:TenantShared` | the case records of those tenants |
| Dedicated tenant databases | the same tenant schema, one database per tenant with `deploymentMode: DedicatedDatabase` | `ConnectionStrings:<connectionStringName>` (from the tenant's `tenant.json`) | that tenant's case records |
| File storage | evidence and attachments as `<tenant>/<area>/<yyyy>/<MM>/<id>.<ext>`, written once and set read-only; the databases hold each file's SHA-256 | `Storage:Root` (`data/storage`) | the files; downloads fail the integrity check |
| Data Protection keys | the keys that encrypt secrets stored in the databases: email/SMS integration secrets and users' MFA authenticator secrets | `DataProtection:KeysPath` (`data/keys`) | stored integration secrets become unreadable and must be entered again; users must set up MFA again |
| Configuration packages | platform catalogs, onboarding templates, tenant packages imported on first start | `Platform:ConfigurationRoot` (`configuration`, part of the image) | nothing once imported: active configuration versions live in the platform database |
| Secrets in the environment | JWT signing key, connection strings, Data Protection certificate and password, `Secrets:*` | environment variables or a secret store | see [Secret rotation](#secret-rotation) |

Relative paths are resolved against the content root (`/app` in the container), so by default the keys and the files
are in the `/app/data` volume. With SQLite (trials and development only) the database files are there too.

## Deployment

### Container image

The repository's `Dockerfile` builds one image with the SPA, the API and the `configuration/` folder (without the
development seed accounts in `configuration/dev-seed`).

* It runs as the non-root user `app` (UID 1654), listens on HTTP port 8080 and declares `/app/data` as a volume. A
  bind mount for `/app/data` must be writable by UID 1654.
* `ENTRYPOINT ["dotnet", "Gcmp.Api.dll"]`: arguments after the image name are passed to the API, for example `--migrate`.
* Its `HEALTHCHECK` probes `/api/health`. Kubernetes ignores it; configure probes as in [Health and monitoring](#health-and-monitoring).
* CI (`.github/workflows/ci.yml`) builds the image and starts it once on every push. Tag release images with the
  version or commit. `deploy/docker-compose.example.yml` is a single-server example with PostgreSQL.
* With a read-only root file system, mount a writable `/tmp` (ASP.NET Core buffers large uploads there).

### Settings

Provide settings as environment variables (`__` stands for `:`) or through a vault-backed configuration provider.
Never put them in the image or in tenant packages.

| Setting | Required | Notes |
|---|---|---|
| `Jwt__SigningKey` | yes | at least 32 random bytes; the API refuses to start without it; the same value on every instance |
| `Database__Provider` | yes | `SqlServer` or `PostgreSQL` (`Sqlite` for trials only) |
| `ConnectionStrings__Platform`, `ConnectionStrings__TenantShared` | yes | |
| `ConnectionStrings__<Name>` | per dedicated tenant | `<Name>` is the tenant's `tenant.json#connectionStringName` |
| `App__PublicBaseUrl` | yes | the public https address; used for links in email and SMS |
| `DataProtection__KeysPath` | yes | persistent, shared by all instances, backed up |
| `DataProtection__Certificate__Path`, `DataProtection__Certificate__Password` | recommended | PFX that encrypts the keys at rest, see [Data Protection keys](#data-protection-keys) |
| `Cors__Origins__0` (`__1`, …) | only for a separate SPA origin | the SPA in the image is served from the same origin and needs none |
| `Database__AutoMigrate` | no (`true`) | see [Migrations](#migrations) |
| `Storage__Root` | no (`data/storage`) | shared storage when several instances run |
| `Pdf__QuestPdfLicense` | no | `Community`, `Professional` or `Enterprise`, matching the operator's QuestPDF licence |
| `OpenApi__Enabled` | no | `true` publishes the OpenAPI document outside Development |
| `Logging__Console__FormatterName` | no | `json` for structured logs, see [Logging](#logging) |
| `Platform__ImportTenantsOnStartup` | no (`true`) | imports packages from `configuration/tenants` whose tenant does not exist yet |
| `BackgroundWorkers` | no (`true`) | `false` stops notification delivery and SLA monitoring on that instance |
| `Secrets__<secretRef>__<setting>` | if a package uses them | provider secrets for a package's `integrations.json` |

Keep `Seed__Enabled` false and `Tenancy__DevelopmentDefaultTenant` empty (the defaults outside Development).

### Reverse proxy

Terminate TLS at a reverse proxy or ingress and forward to port 8080.

* List the proxy so the API trusts its `X-Forwarded-For` and `X-Forwarded-Proto` headers:
  `ForwardedHeaders__KnownProxies__0=10.0.0.5` (one entry per proxy address) or
  `ForwardedHeaders__KnownNetworks__0=10.0.0.0/24` for a proxy subnet. Alternatively, when the proxy is the only way to
  reach the container, `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` trusts any sender. Without one of these the API sees
  every request as coming from the proxy: rate limits (for example 10 login attempts per minute per client address)
  are shared by all users, the audit trail records the proxy's address, and the refresh-token cookie is issued
  without the `Secure` flag.
* Allow request bodies of at least 25 MB for evidence uploads (nginx allows 1 MB by default: `client_max_body_size 25m;`).
* Do not cache responses under `/api/`.

### Tenant packages and first start

The image contains the repository's tenant packages in `/app/configuration/tenants`: Harari AG and the fictional
`demo-municipality`, which needs `ConnectionStrings__DemoMunicipalityDb`. A package is imported once, when its tenant
does not exist yet. After that, configuration changes go through versioned configuration in the application. For a
real deployment, mount only the intended packages read-only over `/app/configuration/tenants`, or set
`Platform__ImportTenantsOnStartup=false` and create tenants at Platform → Tenants.

Production starts create no user accounts. A tenant created at Platform → Tenants gets the first administrator entered
there; a package imported from disk starts without users. Creating the first platform administrator of a new
installation can be done once with `Bootstrap__PlatformAdmin__Enabled=true`, `Bootstrap__PlatformAdmin__UserName`,
and `Bootstrap__PlatformAdmin__Password` set in the host's secure per-site environment settings. Optionally set
`Bootstrap__PlatformAdmin__FullName` and `Bootstrap__PlatformAdmin__Email`. The bootstrap is disabled in Development,
refuses to start if the new account's password does not meet the configured policy, and does nothing if a platform
administrator already exists. After the first successful start, remove all `Bootstrap__PlatformAdmin__*` settings
from the host and restart the application. Never put these values in source control, deployment packages, or logs.

A tenant package imported from disk gets its first administrator the same way, once:
`Bootstrap__TenantAdmin__Enabled=true`, `Bootstrap__TenantAdmin__TenantId` (an active tenant),
`Bootstrap__TenantAdmin__UserName` and `Bootstrap__TenantAdmin__Password`, optionally `Bootstrap__TenantAdmin__FullName`
and `Bootstrap__TenantAdmin__Email`. The account gets the role that a tenant created at Platform → Tenants gives its
first administrator (the role holding `admin.users` and `admin.configuration`). The start-up stops if the settings are
incomplete, the tenant is not active or the password does not meet the policy; the bootstrap does nothing once the
tenant has any user. Remove the settings after the first start, as above. That administrator creates the other staff
accounts at Administration → Users.

### Shared IIS hosting (Web Deploy)

Where the host offers only an IIS site with Web Deploy (for example MonsterASP.NET, `*.siteasp.net`),
`scripts/deploy-webdeploy.ps1` builds the SPA and the API and deploys them with the host's `.publishSettings` file:

```powershell
./scripts/deploy-webdeploy.ps1 -PublishSettings <file>.publishSettings -Tenants harari-ag `
    -TenantHosts @{ 'harari-ag' = '<public host name>' } [-WebConfig <web.config with the settings>]
```

* The settings above go into the site's `web.config` as `<environmentVariables>` of the `aspNetCore` element, because
  such hosts offer no other secret store. Keep that file outside the repository and outside synced folders; the script
  installs it only with `-WebConfig` and otherwise leaves the server's `web.config` as it is.
* Only the listed tenant packages are deployed, never `configuration/dev-seed`. `-TenantHosts` adds the public host name
  to a package's `hosts`, so visitors get that institution without `?tenant=`; it only matters before the first import.
* The script never deletes `data` (keys and files), `logs` or `.well-known` (the host's certificate challenges) on the
  server, and takes the site offline (`app_offline.htm`) while it copies files.
* With one database for everything, `ConnectionStrings__Platform` and `ConnectionStrings__TenantShared` can be the same
  connection string: the two schemas have no table in common and separate migration history tables.
* IIS stops an idle site, and the background workers with it: notifications and SLA checks wait until the next request
  starts the application again. Messages are queued, so none are lost.

### Migrations

| Mode | How | Use when |
|---|---|---|
| Automatic (default) | `Database__AutoMigrate=true`: at start-up the API migrates the platform database, the shared tenant database and every dedicated tenant database. EF Core takes a lock, so instances starting together are safe. | one server, and the application's database account may change the schema |
| Separate step | `Database__AutoMigrate=false` for the API, and `docker run --rm <settings> gcmp:<version> --migrate` in the pipeline before the new version starts. Exit code 0: all databases are up to date; 1: at least one failed. | production with a restricted application account; only the migration step uses an account with DDL rights |
| SQL scripts | idempotent scripts reviewed by a DBA | change-controlled environments |

With `AutoMigrate=false` the API refuses to start while the platform database has pending migrations. Details:
[database-migrations.md](database-migrations.md).

### Upgrade procedure

1. Read the release notes for schema changes and new settings.
2. Back up databases, file storage and keys ([Backups](#backups)). Migrations are not rolled back automatically.
3. With `AutoMigrate=false`: run `--migrate` with the new image.
4. Replace the containers with the new image, one instance at a time when several run.
5. Check `/api/health/ready`, sign in, open a case, and look for errors in the log.

To roll back, deploy the previous image. If the release applied migrations, do not run the old version against the
newer schema unless the release notes say it is compatible; restore the backup from step 2 instead, and tell users
which period must be entered again.

## Backups

### What and how often

| Item | How | How often |
|---|---|---|
| Platform, shared tenant and every dedicated tenant database | native database backups (below) | full backup daily; transaction log or WAL continuously for point-in-time recovery |
| File storage (`Storage:Root`) | file-level backup or volume snapshot; files are written once, so incremental backups stay small | daily, or as often as the log backups |
| Data Protection keys (`DataProtection:KeysPath`) | copy of the folder (a few KB); the key certificate and its password are kept in the secret store | with every backup run |
| Settings and secrets | the secret store's own backup | on every change |
| Tenant packages mounted into the container | version control | on every change |

Backups contain personal data and the keys: encrypt them, restrict access and keep a copy off site. Retention follows
the institution's records policy.

### Consistency order

Database rows point to files in storage, and the integration and MFA secrets in the databases need the keys. Take each
backup set in this order:

1. all databases (platform, shared tenant, dedicated tenants), as close together in time as possible;
2. file storage;
3. Data Protection keys.

Files and keys are only ever added, so a file or key backup taken after the database backup contains everything those
databases refer to. In the opposite order a database row can point to a file or key that is not in the set.

### Native backups

SQL Server (databases in the FULL recovery model), for each database:

```sql
BACKUP DATABASE [gcmp_platform] TO DISK = N'/var/opt/mssql/backup/gcmp_platform.bak' WITH COMPRESSION, CHECKSUM;
BACKUP LOG [gcmp_platform] TO DISK = N'/var/opt/mssql/backup/gcmp_platform.trn' WITH COMPRESSION, CHECKSUM;
```

PostgreSQL, for each database, plus continuous WAL archiving (for example pgBackRest, or the managed service's
point-in-time recovery) when a daily dump is not enough:

```bash
pg_dump --format=custom --file=gcmp_platform.dump "host=db dbname=gcmp_platform user=gcmp"
```

File storage and keys in the Docker volume of the compose example (restore with `tar xzpf` to keep permissions):

```bash
docker run --rm -v gcmp_app-data:/data:ro -v "$PWD":/backup alpine \
  tar czf /backup/gcmp-data-$(date +%F).tar.gz -C /data storage keys
```

### Restore procedure

1. Stop every API instance, so no worker sends notifications or writes data during the restore.
2. Restore the Data Protection keys, and make the key certificate available.
3. Restore all databases from the same backup set (SQL Server: `RESTORE DATABASE … WITH REPLACE`, then the log
   backups; PostgreSQL: `pg_restore --clean --if-exists --dbname=<database> <file>`).
4. Restore the file storage.
5. Start one instance with `BackgroundWorkers=false`. If the restored databases are older than the image, the start
   (or `--migrate`) applies the missing migrations.
6. Check: `/api/health/ready` returns 200; a tenant user can sign in; a case with evidence opens and a file downloads
   (the download re-checks the SHA-256); Platform → Integrations shows the secrets as set and Check connection succeeds
   (this proves the keys match the databases).
7. Restart with background workers on, then scale out. Notifications that were still pending in the backup are sent
   now; some recipients may receive a message twice.

### Test restores

At least every quarter, and after any change to the backup setup, restore the latest backup set into a separate
environment, run the checks of step 6, and record how long it took and how old the restored data was.

## Health and monitoring

| Endpoint | Answers | Use as |
|---|---|---|
| `GET /api/health` | `200` while the process serves requests; checks nothing else | liveness: restart the container after repeated failures |
| `GET /api/health/ready` | `200` when the platform database is reachable, `503` when it is not | readiness: send traffic only to ready instances; alert when it stays `503` |

Both are anonymous. Do not use readiness for liveness: during a database outage the orchestrator would restart
working containers in a loop. A dedicated tenant database that is down affects only that tenant; it shows in the log,
not in readiness.

```yaml
# Kubernetes
startupProbe:   { httpGet: { path: /api/health, port: 8080 }, periodSeconds: 5, failureThreshold: 60 }  # start-up may migrate
livenessProbe:  { httpGet: { path: /api/health, port: 8080 }, periodSeconds: 30, failureThreshold: 3 }
readinessProbe: { httpGet: { path: /api/health/ready, port: 8080 }, periodSeconds: 10, failureThreshold: 3 }
```

Also monitor: TLS certificate expiry, free disk space on the database servers and the storage volume, the result of
every backup job, and the notification backlog in each tenant database:

```sql
-- PostgreSQL; Status 0 = Pending. On SQL Server drop the quotes and use DATEADD(minute, -15, SYSDATETIMEOFFSET()).
SELECT "Channel", COUNT(*) AS waiting, MIN("CreatedAt") AS oldest
FROM "NotificationMessages"
WHERE "Status" = 0 AND "CreatedAt" < now() - interval '15 minutes'
GROUP BY "Channel";
```

## Logging

* The API logs to stdout; the container runtime or a log agent collects it. Set
  `Logging__Console__FormatterName=json` for one JSON object per line and ship the lines to the central log system.
* Set `Logging__Console__FormatterOptions__IncludeScopes=true` so each line carries `RequestId` and `RequestPath`.
  The `traceId` that users see in error messages is the `RequestId`.
* The default level is `Information` (`Logging__LogLevel__Default`). Raise it only temporarily.
* Logs contain user names, tenant ids and provider error messages, which can include an email address or a phone
  number. Treat logs as personal data: restricted access and a defined retention period.

### What to alert on

| Alert on | How it shows | Action |
|---|---|---|
| Unhandled errors | `Error` from `Gcmp.Api.Infrastructure.ProblemExceptionHandler`: `Unhandled error for {Method} {Path}`; HTTP 500 at the proxy | read the exception; find the request by its `RequestId` |
| Notifications that failed permanently | `Warning` from `Gcmp.Infrastructure.Background.NotificationDeliveryWorker` whose message contains `giving up` | [Failed notifications](#failed-notifications) |
| Many delivery failures | the same warning without `giving up`, many per minute | provider outage or wrong credentials |
| Background worker errors | `Error`: `NotificationDeliveryWorker failed for tenant …`, `SlaMonitorWorker failed for tenant …`, `… cycle failed` | usually a tenant database problem |
| Tenant database unavailable | `Error` at start-up: `Database for tenant … is not available.` | the tenant's connection string and database server |
| Readiness failures | `/api/health/ready` returns 503 for more than a minute | platform database: connectivity, credentials, disk, connection limits |
| Login lockouts | not logged: audit action `auth.lockout` in the tenant audit trail (Administration → Audit); HTTP 429 on `/api/v1/auth/login` at the proxy | many locked accounts in a short time suggest password guessing |
| Migration failures | `--migrate` exits with 1; `Error`: `… could not be migrated` | do not start the new version |

## Failed notifications

Email and SMS messages are queued and sent by `NotificationDeliveryWorker`. Temporary failures (timeouts, rate limits,
authentication errors, server errors, an AfroMessage low balance) are retried with a growing delay up to the tenant's
`delivery.maxRetries`. Permanent failures (an invalid address or phone number, a recipient the server refuses) are
marked `Failed` at once. The log line of a message marked `Failed` ends with `giving up`.

| Who | Where | What |
|---|---|---|
| Tenant administrator | Administration → Notification deliveries (`/admin/notification-deliveries`) | failed messages with their error; retry once the cause is fixed |
| Platform administrator | Platform → Integrations (`/platform/integrations`) | which provider delivers each tenant's email and SMS; Check connection; Send test message; replace credentials |
| Operator | logs, provider dashboards | outages, account balance, sender id approval |

| Error | Usual cause | Fix |
|---|---|---|
| SMTP authentication failed | password changed; Gmail app password revoked | enter the new password or app password at Platform → Integrations |
| SMTP connection timeout | port 587 blocked by the network | use port 465 with `ssl`, or open the port |
| `… is a national number` | no default country code in the SMS settings | set the default country code (for example `251`) |
| HTTP 401 or 403 from the SMS gateway | wrong or expired token | replace the token |
| AfroMessage error with HTTP 200 | low balance | top up; messages retry until `maxRetries` |
| Messages stop after a few hundred a day | consumer Gmail sending limit | institutional mail server or a transactional email service |
| Secrets shown as not set | Data Protection keys missing or different | restore the keys, or enter the secrets again |

Messages still waiting for a retry are sent automatically once the cause is fixed. Messages marked `Failed` are only
sent again when retried from the delivery log.

## Scaling out

Several API instances can run behind a load balancer.

* Background workers claim work with database leases, so each queued notification and each SLA check is handled by
  one instance. Workers can also run on one instance only (`BackgroundWorkers=false` on the others).
* Each instance caches integration settings; a change at Platform → Integrations reaches every instance within seconds.
* Every instance needs the same `Jwt__SigningKey`, connection strings and configuration, the same
  `DataProtection__KeysPath` on shared storage (and the same key certificate), and the same `Storage__Root` on shared
  storage (NFS, SMB or a cloud file share mounted at the same path).
* No sticky sessions: access tokens are self-contained and refresh tokens are in the platform database.
* Rate limits are counted in memory per instance: with N instances a client can make up to N times the configured
  attempts.
* Tenant status is cached for 30 seconds per instance, so suspending a tenant takes effect on all instances within
  that time.
* SQLite supports one instance only.

## Data Protection keys

* The keys are XML files in `DataProtection:KeysPath`. ASP.NET Core creates a new key every 90 days and keeps the old
  ones, which are needed to read secrets protected with them. Never delete key files.
* Without protection the key files are stored unencrypted; the API logs a warning at start-up outside development. In
  production set `DataProtection__Certificate__Path` to a PFX mounted read-only from the secret store, and
  `DataProtection__Certificate__Password`. Alternatives: `DataProtection__Certificate__Thumbprint` (a certificate in the
  machine's certificate store) or, on a single Windows server, `DataProtection__UseWindowsDpapi=true`. The keys can then
  only be read with that certificate: back it up with its password, make it available to every instance, and do not
  replace it without a tested procedure.
* Several instances share one key folder. The application name is fixed in code (`gcmp`), so all instances use the
  same key ring.
* Back the keys up with every backup set, after the databases ([Consistency order](#consistency-order)).
* If the keys are lost: Platform → Integrations shows the stored secrets as not set. Enter them again for the platform
  defaults and every tenant setting, then retry the failed messages. Users with MFA must set it up again.

## Secret rotation

| Secret | How to rotate | Effect |
|---|---|---|
| JWT signing key (`Jwt__SigningKey`) | generate a new value (`openssl rand -base64 48`), update the secret store, restart all instances together (instances with different keys reject each other's tokens) | every access token (30 minutes) and every complainant upload link (60 minutes) stops working at once; users with a valid session get a new access token through their refresh token and normally stay signed in |
| Every session (suspected compromise) | rotate the signing key and revoke all refresh tokens (below) | everyone must sign in again |
| Database passwords | add the new password or a second login, update the connection strings, rolling restart, remove the old one | none with a rolling restart |
| Integration secrets (SMTP password, SMS tokens and API keys) | Platform → Integrations: enter the new value (an empty field keeps the stored one), Check connection, Send test message. Package-level `Secrets__*` values: update the environment and restart | effective on all instances within seconds |
| Gmail app password | Google revokes app passwords when the account password changes. Create a new one (Google account → Security → App passwords; 2-Step Verification must stay on) and enter it at Platform → Integrations | |
| Data Protection certificate | see [Data Protection keys](#data-protection-keys) | |

Revoke all refresh tokens in the platform database:

```sql
-- PostgreSQL
UPDATE "RefreshTokens" SET "RevokedAt" = now(), "RevokedReason" = 'logout' WHERE "RevokedAt" IS NULL;
-- SQL Server
UPDATE RefreshTokens SET RevokedAt = SYSDATETIMEOFFSET(), RevokedReason = 'logout' WHERE RevokedAt IS NULL;
```

Rotate secrets when someone with access to them leaves, when a leak is suspected, and on the schedule of the
institution's security policy.

## Security updates

* Dependabot (`.github/dependabot.yml`) opens grouped pull requests every week for NuGet, npm and GitHub Actions.
  Major versions of the .NET and EF Core packages are left out: they move with the target framework in a planned upgrade.
* CI fails on NuGet packages with known vulnerabilities (`dotnet list package --vulnerable --include-transitive`), on
  high or critical advisories in production npm packages (`npm audit --omit=dev --audit-level=high`), and on secrets in
  the git history (gitleaks).
* CodeQL (`.github/workflows/codeql.yml`) analyses the C# and TypeScript code on every push and pull request, and
  weekly. Results are under Security → Code scanning. Code scanning must be available for the repository (public
  repositories, or organisations with GitHub Code Security).
* The base images (`mcr.microsoft.com/dotnet/aspnet:10.0`, `node:22-alpine`) are floating tags that receive patches,
  but only a rebuild picks them up. Rebuild and redeploy at least monthly (.NET servicing releases usually come out on
  the second Tuesday of the month), and at once for a critical .NET or OS advisory.
* Database servers, the reverse proxy and the host OS are patched on the institution's schedule.
* Fix critical and high findings in internet-facing components within days; others go into the next regular release.

## Incident checklist

1. **Scope.** All tenants or one? The whole API, or one function (sign-in, notifications, exports)? Check
   `/api/health/ready`, the error rate, recent deployments and the errors in the log.
2. **Record.** Keep a timeline in UTC. Save container logs before restarting anything that does not ship its logs
   (`docker logs <container> > incident.log`). Do not change audit data.
3. **Inform.** Tell the institution's contacts. For a personal data breach, involve the data protection officer at
   once: legal notification deadlines may apply.
4. **Act.**

   | Symptom | Check | Action |
   |---|---|---|
   | `/api/health/ready` returns 503 everywhere | platform database: reachable, credentials, disk, connection limits | restore the database service; instances recover without a restart |
   | The API does not start | the first error in the log: missing `Jwt:SigningKey`, `ConnectionStrings:Platform is required.`, pending migrations with `AutoMigrate=false`, a package or settings error | fix the setting, or run `--migrate` |
   | One tenant fails, the others work | `Database for tenant … is not available`, worker errors for that tenant | its dedicated database and connection string |
   | 401 for everyone after a deployment | instances with different `Jwt__SigningKey` values | make them identical and restart |
   | Many users get 429 at sign-in | client addresses not forwarded: everyone shares the proxy's address | [Reverse proxy](#reverse-proxy) |
   | Notifications do not arrive | delivery log, `giving up` lines, Check connection at Platform → Integrations | fix the provider, retry the failed messages |
   | Integration secrets show as not set | keys folder mounted, the same on every instance, certificate available | restore the keys, or enter the secrets again |
   | An evidence download fails the integrity check | the file in storage was changed or is missing | restore the file from backup; treat an unexplained change as a security incident |
   | Suspected compromise (leaked secret, unknown administrator activity) | platform and tenant audit trails, proxy logs | rotate the signing key and revoke all refresh tokens; rotate database passwords and integration secrets; suspend affected tenants at Platform → Tenants; preserve logs |
   | Data loss or corruption | when it started | stop all instances, follow the [Restore procedure](#restore-procedure), tell users which period must be entered again |

5. **Review.** Write down cause, impact, timeline and follow-up actions. If data was restored, run the checks of the
   restore procedure and confirm the next backups succeed.
