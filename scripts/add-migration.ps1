<#
.SYNOPSIS
    Adds an EF Core migration for every supported database provider (SQLite, SQL Server, PostgreSQL).

.DESCRIPTION
    Migrations are provider-specific, so each provider has its own migrations project under src/backend.
    Run this after changing an entity or its mapping, for the schema(s) the change touches:
      Platform - PlatformDbContext (tenants, configuration versions, platform users, refresh tokens)
      Tenant   - TenantDbContext   (users, roles, complaints, cases, notifications, audit)
    A test (MigrationTests) fails if any provider's migrations are out of step with the model.

.EXAMPLE
    ./scripts/add-migration.ps1 -Name AddDocumentTemplates -Context Tenant

.EXAMPLE
    ./scripts/add-migration.ps1 -Name RenameAuditColumns -Context Platform,Tenant
#>
param(
    [Parameter(Mandatory = $true)][ValidatePattern('^[A-Za-z][A-Za-z0-9_]*$')][string]$Name,
    [Parameter(Mandatory = $true)][ValidateSet('Platform', 'Tenant')][string[]]$Context
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Push-Location $root
try {
    dotnet tool restore | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'dotnet tool restore failed.' }
    dotnet build src/backend/Gcmp.Api/Gcmp.Api.csproj --nologo -v quiet
    if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }

    foreach ($provider in 'Sqlite', 'SqlServer', 'PostgreSQL') {
        $project = "src/backend/Gcmp.Migrations.$provider/Gcmp.Migrations.$provider.csproj"
        foreach ($schema in $Context) {
            Write-Host "Adding $Name ($schema, $provider)..."
            # The output folder also sets the namespace (Gcmp.Migrations.<Provider>.<Schema>) and holds the model snapshot.
            dotnet ef migrations add $Name --project $project --startup-project $project --context "${schema}DbContext" `
                --output-dir $schema --no-build
            if ($LASTEXITCODE -ne 0) { throw "Adding the $schema migration for $provider failed." }
        }
    }
    Write-Host 'Review the generated migrations (especially data-preserving steps such as renames) before committing.'
}
finally {
    Pop-Location
}
