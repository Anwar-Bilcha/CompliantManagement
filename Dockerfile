# GCMP: one image with the API and the SPA (the API serves the SPA from wwwroot).
#
#   Build:    docker build -t gcmp:<version> .
#   Run:      docker run -p 8080:8080 --env-file gcmp.env -v gcmp-data:/app/data gcmp:<version>
#   Migrate:  docker run --rm --env-file gcmp.env gcmp:<version> --migrate
#             (applies migrations to the platform and every tenant database, then exits with 0, or 1 on failure)
#
# Runtime settings come from environment variables (or a secret store) and are never baked into the image.
# "__" in a variable name stands for ":" in the configuration key. See docs/operations.md.
#
#   Required
#     Jwt__SigningKey                     at least 32 bytes; the API refuses to start without it
#     Database__Provider                  Sqlite | SqlServer | PostgreSQL (SQLite only for trials and development)
#     ConnectionStrings__Platform         platform database
#     ConnectionStrings__TenantShared     shared tenant database
#     ConnectionStrings__<Name>           one per dedicated tenant database (tenant.json#connectionStringName); the
#                                         bundled demo-municipality package needs ConnectionStrings__DemoMunicipalityDb
#     App__PublicBaseUrl                  public URL of the site, used for links in email and SMS
#     DataProtection__KeysPath            default data/keys (/app/data/keys). Keys encrypt the stored email/SMS
#                                         secrets: keep them on persistent storage shared by all instances, back them up
#     Cors__Origins__0                    only when the SPA is served from another origin; the SPA in this image is
#                                         same-origin and needs no CORS entry
#   Optional
#     DataProtection__Certificate__Path   PFX certificate that encrypts the Data Protection keys at rest (mount it
#     DataProtection__Certificate__Password   as a secret file; back it up together with the keys)
#     Pdf__QuestPdfLicense                Community | Professional | Enterprise (QuestPDF licence of the operator)
#     OpenApi__Enabled                    true to publish the OpenAPI document outside Development
#     Database__AutoMigrate               default true; set false when the application's database account has no
#                                         DDL rights, and run the image with --migrate during deployment instead
#     Storage__Root                       evidence and attachment files, default data/storage (/app/data/storage)
#     Platform__ImportTenantsOnStartup    default true: packages in /app/configuration/tenants are imported on first
#                                         start. Mount your own packages over /app/configuration/tenants (read-only)
#     Logging__Console__FormatterName     json for one JSON object per log line on stdout
#     ASPNETCORE_FORWARDEDHEADERS_ENABLED true behind a TLS-terminating reverse proxy that is the only way in, so
#                                         client IPs (rate limits, audit) and https (secure cookies) are seen
#     Secrets__<secretRef>__<setting>     provider secrets referenced by a tenant package's integrations.json
#
# configuration/dev-seed (development demo accounts) is excluded from the image by .dockerignore.

# ---- Stage 1: SPA ------------------------------------------------------------------------------------------------
# The build output is plain static files, so it is built on the build machine's platform for any target platform.
FROM --platform=$BUILDPLATFORM node:22-alpine AS spa
WORKDIR /src/frontend
COPY src/frontend/package.json src/frontend/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY src/frontend/ ./
RUN npm run build

# ---- Stage 2: API ------------------------------------------------------------------------------------------------
# A framework-dependent (portable) publish is platform-neutral IL, so it is also built on the build platform.
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
# Project files first, so the restore layer is reused until a project file changes. Add new projects here.
# The API project is restored rather than Gcmp.slnx: the solution also contains the test project, which the image
# does not need. Gcmp.Api references every other backend project, including the three migrations projects.
COPY src/backend/Directory.Build.props src/backend/
COPY src/backend/Gcmp.Api/Gcmp.Api.csproj src/backend/Gcmp.Api/
COPY src/backend/Gcmp.Application/Gcmp.Application.csproj src/backend/Gcmp.Application/
COPY src/backend/Gcmp.Configuration/Gcmp.Configuration.csproj src/backend/Gcmp.Configuration/
COPY src/backend/Gcmp.Domain/Gcmp.Domain.csproj src/backend/Gcmp.Domain/
COPY src/backend/Gcmp.Infrastructure/Gcmp.Infrastructure.csproj src/backend/Gcmp.Infrastructure/
COPY src/backend/Gcmp.Migrations.PostgreSQL/Gcmp.Migrations.PostgreSQL.csproj src/backend/Gcmp.Migrations.PostgreSQL/
COPY src/backend/Gcmp.Migrations.Sqlite/Gcmp.Migrations.Sqlite.csproj src/backend/Gcmp.Migrations.Sqlite/
COPY src/backend/Gcmp.Migrations.SqlServer/Gcmp.Migrations.SqlServer.csproj src/backend/Gcmp.Migrations.SqlServer/
COPY src/backend/Gcmp.SharedKernel/Gcmp.SharedKernel.csproj src/backend/Gcmp.SharedKernel/
RUN dotnet restore src/backend/Gcmp.Api/Gcmp.Api.csproj

COPY src/backend/ src/backend/
RUN dotnet publish src/backend/Gcmp.Api/Gcmp.Api.csproj -c Release --no-restore -o /app/publish -p:UseAppHost=false
# Fail the build if files the API loads at run time are missing: the bundled PDF fonts (copied from
# Gcmp.Infrastructure/Fonts) and the migrations assembly of each provider. Development settings are dropped so a
# container started with ASPNETCORE_ENVIRONMENT=Development cannot pick up the development signing key and seed data.
RUN test -f /app/publish/Gcmp.Api.dll \
    && test -f /app/publish/Fonts/NotoSans.ttf \
    && test -f /app/publish/Fonts/NotoSansEthiopic.ttf \
    && test -f /app/publish/Gcmp.Migrations.Sqlite.dll \
    && test -f /app/publish/Gcmp.Migrations.SqlServer.dll \
    && test -f /app/publish/Gcmp.Migrations.PostgreSQL.dll \
    && rm -f /app/publish/appsettings.Development.json

# ---- Stage 3: runtime --------------------------------------------------------------------------------------------
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
# The content root is the working directory (/app): configuration/, wwwroot/ and data/ are resolved against it.
ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_HTTP_PORTS=8080

COPY --from=build /app/publish ./
COPY --from=spa /src/frontend/dist ./wwwroot/
COPY configuration/ ./configuration/

# Everything above stays owned by root and read-only for the application. Only /app/data is writable: Data Protection
# keys (data/keys), file storage (data/storage) and, with the SQLite provider, the database files. A named volume
# takes this ownership on first use; a bind mount must be writable by UID 1654 (the image's non-root "app" user).
RUN mkdir -p /app/data && chown app:app /app/data
VOLUME ["/app/data"]

USER $APP_UID
EXPOSE 8080

# Liveness check against GET /api/health. The aspnet image has no curl or wget, and installing one would add packages
# that need security updates, so bash (always present in this Debian/Ubuntu-based image) sends a bare HTTP/1.0
# request over /dev/tcp and expects status 200. HTTP/1.0 without a Host header also passes AllowedHosts filtering.
# The port is the ASPNETCORE_HTTP_PORTS value above. Kubernetes ignores HEALTHCHECK: configure a liveness probe on
# /api/health and a readiness probe on /api/health/ready (503 while the platform database is unavailable) instead.
HEALTHCHECK --interval=30s --timeout=5s --start-period=60s --retries=3 \
    CMD ["bash", "-c", "exec 3<>/dev/tcp/127.0.0.1/8080 && printf 'GET /api/health HTTP/1.0\\r\\n\\r\\n' >&3 && head -n 1 <&3 | grep -q ' 200 '"]

ENTRYPOINT ["dotnet", "Gcmp.Api.dll"]
