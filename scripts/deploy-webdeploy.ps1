<#
.SYNOPSIS
  Builds GCMP (SPA + API) and deploys it to an IIS site with Web Deploy, using the host's .publishSettings file.

.DESCRIPTION
  For shared IIS hosting (for example MonsterASP.NET / *.siteasp.net) where the site is reached only through
  Web Deploy. The package is a framework-dependent publish of Gcmp.Api with the SPA in wwwroot and the
  configuration folder, without configuration/dev-seed and without the tenant packages that are not listed.

  On the server, these are never deleted or overwritten by a deployment:
    data\         Data Protection keys and evidence/attachment files (see docs/operations.md)
    logs\         ASP.NET Core Module stdout logs
    .well-known\  the host's certificate (ACME) challenges
    web.config    holds the site's settings and secrets as environment variables; it is replaced only when
                  -WebConfig is given. Keep that file outside the repository and outside synced folders.

  The site is taken offline (app_offline.htm) while files are copied, so the running application releases them.

.EXAMPLE
  ./scripts/deploy-webdeploy.ps1 -PublishSettings C:\secure\site.publishSettings -Tenants harari-ag `
      -TenantHosts @{ 'harari-ag' = 'hararicompliants.flyasp.net' } -WebConfig C:\secure\web.config

.EXAMPLE
  # Redeploy a new build and keep the server's web.config (and therefore its settings) as it is.
  ./scripts/deploy-webdeploy.ps1 -PublishSettings C:\secure\site.publishSettings -Tenants harari-ag `
      -TenantHosts @{ 'harari-ag' = 'hararicompliants.flyasp.net' }
#>
[CmdletBinding()]
param(
  [Parameter(Mandatory)] [string] $PublishSettings,
  # Tenant packages from configuration/tenants to include; the others are left out of the package.
  [Parameter(Mandatory)] [string[]] $Tenants,
  # Host names added to a tenant package's tenant.json "hosts", so anonymous visitors of that host get that tenant.
  # Only takes effect when the package is imported, that is when the tenant does not exist in the database yet.
  [hashtable] $TenantHosts = @{},
  # A web.config to install on the site (settings as <environmentVariables>). Omit to keep the server's.
  [string] $WebConfig,
  # Show what would change on the server without changing it.
  [switch] $WhatIf
)

$ErrorActionPreference = 'Stop'

# Windows PowerShell turns a native program's stderr output into a terminating error under 'Stop', which cuts off
# msdeploy's (multi-line) error messages and npm's warnings. Native programs are judged by their exit code instead.
function Invoke-Native([string] $What, [scriptblock] $Command) {
  $previous = $ErrorActionPreference
  $ErrorActionPreference = 'Continue'
  try { & $Command 2>&1 | ForEach-Object { "$_" } } finally { $ErrorActionPreference = $previous }
  if ($LASTEXITCODE) { throw "$What failed with exit code $LASTEXITCODE." }
}

$repo = Split-Path -Parent $PSScriptRoot
$msdeploy = Join-Path $env:ProgramFiles 'IIS\Microsoft Web Deploy V3\msdeploy.exe'
if (-not (Test-Path $msdeploy)) { throw "Web Deploy V3 is not installed ($msdeploy)." }

[xml] $settings = Get-Content -LiteralPath $PublishSettings -Raw
$publishProfile = $settings.publishData.publishProfile | Where-Object { $_.publishMethod -eq 'MSDeploy' } | Select-Object -First 1
if (-not $publishProfile) { throw "No MSDeploy profile in $PublishSettings." }
$site = $publishProfile.msdeploySite
$server = $publishProfile.publishUrl -replace ':\d+$', ''
$destination = "contentPath=$site,computerName=https://${server}:8172/msdeploy.axd?site=$site,userName=$($publishProfile.userName),password=$($publishProfile.userPWD),authType=Basic"

$stage = Join-Path ([IO.Path]::GetTempPath()) ("gcmp-deploy-" + [Guid]::NewGuid().ToString('N').Substring(0, 8))
$app = Join-Path $stage 'app'
try {
  Write-Host "== Building the SPA"
  Push-Location (Join-Path $repo 'src\frontend')
  try {
    if (-not (Test-Path 'node_modules\.bin\tsc*') -or -not (Test-Path 'node_modules\.bin\vite*')) {
      Invoke-Native 'npm ci' { npm ci --no-audit --no-fund }
    }
    Invoke-Native 'SPA build' { npm run build }
  } finally { Pop-Location }

  Write-Host "== Publishing the API"
  # A separate artifacts path, so a running development server's bin folder does not block the build.
  Invoke-Native 'dotnet publish' {
    dotnet publish (Join-Path $repo 'src\backend\Gcmp.Api\Gcmp.Api.csproj') -c Release -o $app -p:UseAppHost=false `
      --artifacts-path (Join-Path $repo 'bin\artifacts')
  }
  foreach ($required in 'Gcmp.Api.dll', 'Fonts\NotoSans.ttf', 'Fonts\NotoSansEthiopic.ttf', 'Gcmp.Migrations.SqlServer.dll') {
    if (-not (Test-Path (Join-Path $app $required))) { throw "Publish output is missing $required." }
  }
  # Never ship development settings (development signing key, seeding) or the generated web.config.
  Remove-Item (Join-Path $app 'appsettings.Development.json'), (Join-Path $app 'web.config') -ErrorAction SilentlyContinue

  Write-Host "== Assembling the package"
  # The publish output can carry an old SPA copy from src/backend/Gcmp.Api/wwwroot (git-ignored): replace it whole.
  $wwwroot = Join-Path $app 'wwwroot'
  if (Test-Path $wwwroot) { Remove-Item $wwwroot -Recurse -Force }
  Copy-Item (Join-Path $repo 'src\frontend\dist') $wwwroot -Recurse
  $configuration = Join-Path $app 'configuration'
  New-Item -ItemType Directory (Join-Path $configuration 'tenants') -Force | Out-Null
  foreach ($folder in 'platform', 'templates') { Copy-Item (Join-Path $repo "configuration\$folder") $configuration -Recurse }
  foreach ($tenant in $Tenants) {
    $source = Join-Path $repo "configuration\tenants\$tenant"
    if (-not (Test-Path (Join-Path $source 'tenant.json'))) { throw "No tenant package configuration/tenants/$tenant." }
    Copy-Item $source (Join-Path $configuration 'tenants') -Recurse
  }
  foreach ($tenant in $TenantHosts.Keys) {
    $file = Join-Path $configuration "tenants\$tenant\tenant.json"
    if (-not (Test-Path $file)) { throw "TenantHosts names $tenant, which is not in -Tenants." }
    $json = [IO.File]::ReadAllText($file, [Text.Encoding]::UTF8) | ConvertFrom-Json
    $json.hosts = @(@($json.hosts) + @($TenantHosts[$tenant]) | Where-Object { $_ } | Select-Object -Unique)
    [IO.File]::WriteAllText($file, ($json | ConvertTo-Json -Depth 32), (New-Object Text.UTF8Encoding $false))
  }

  $arguments = @('-verb:sync', "-source:contentPath=$app", "-dest:$destination", '-enableRule:AppOffline',
    '-skip:objectName=dirPath,absolutePath=\\data$', '-skip:objectName=filePath,absolutePath=\\data\\',
    '-skip:objectName=dirPath,absolutePath=\\logs$', '-skip:objectName=filePath,absolutePath=\\logs\\',
    '-skip:objectName=dirPath,absolutePath=\\\.well-known$', '-skip:objectName=filePath,absolutePath=\\\.well-known\\')
  if ($WebConfig) { Copy-Item -LiteralPath $WebConfig (Join-Path $app 'web.config') }
  else { $arguments += '-skip:objectName=filePath,absolutePath=\\web\.config$' }
  if ($WhatIf) { $arguments += '-whatif' }

  Write-Host "== Deploying to $($publishProfile.destinationAppUrl) (site $site)"
  Invoke-Native 'msdeploy' { & $msdeploy @arguments }
} finally {
  # The staged web.config may hold secrets.
  Remove-Item $stage -Recurse -Force -ErrorAction SilentlyContinue
}
