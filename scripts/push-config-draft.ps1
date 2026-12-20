<#
.SYNOPSIS
    Loads a tenant configuration package from disk into a new configuration draft of a running GCMP instance, validates it
    and submits it for approval.

.DESCRIPTION
    Packages under configuration/tenants are imported only when their tenant is created. Later changes to a package reach
    an existing tenant as a new configuration version, which follows the four-eyes rule: this script acts as the author
    (create draft -> replace every section -> validate -> submit). A different authorised person (for Harari AG the
    Attorney General, permission admin.configuration.approve) then reviews the difference, approves and activates it on
    Administration -> Configuration. The script never approves or activates.

    The account must hold admin.configuration and must not require a second sign-in step (two-step verification is not
    supported by this script; use the Configuration page instead). Assets such as the logo are not part of sections.

.EXAMPLE
    ./scripts/push-config-draft.ps1 -BaseUrl http://localhost:5000 -Tenant harari-ag -UserName admin `
        -Description "Four-tier grievance services (Harari AG workflow documents)"
#>
param(
    [Parameter(Mandatory = $true)][string]$BaseUrl,
    [Parameter(Mandatory = $true)][string]$Tenant,
    [Parameter(Mandatory = $true)][string]$UserName,
    [string]$Description = 'Configuration package update',
    [string]$PackageDirectory,
    # Prompted for when not given.
    [securestring]$Password
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (-not $PackageDirectory) { $PackageDirectory = Join-Path $root "configuration/tenants/$Tenant" }
if (-not (Test-Path $PackageDirectory)) { throw "Package folder not found: $PackageDirectory" }
$api = $BaseUrl.TrimEnd('/') + '/api/v1'
$headers = @{ 'X-Tenant-Id' = $Tenant; 'Accept-Language' = 'en' }

function Invoke-Api([string]$Method, [string]$Path, [byte[]]$Bytes, [hashtable]$Extra = @{}) {
    $h = $headers.Clone(); foreach ($k in $Extra.Keys) { $h[$k] = $Extra[$k] }
    try {
        Invoke-RestMethod -Method $Method -Uri "$api$Path" -Headers $h -ContentType 'application/json; charset=utf-8' -Body $Bytes
    }
    catch {
        $detail = if ($_.ErrorDetails -and $_.ErrorDetails.Message) { $_.ErrorDetails.Message } else { $_.Exception.Message }
        throw "$Method $Path failed: $detail"
    }
}

function Send-Json([string]$Method, [string]$Path, $Body, [hashtable]$Extra = @{}) {
    $bytes = if ($null -ne $Body) { [Text.Encoding]::UTF8.GetBytes(($Body | ConvertTo-Json -Depth 3 -Compress)) } else { [Text.Encoding]::UTF8.GetBytes('{}') }
    Invoke-Api $Method $Path $bytes $Extra
}

if (-not $Password) { $Password = Read-Host -AsSecureString "Password for $UserName" }
$plain = [Runtime.InteropServices.Marshal]::PtrToStringAuto([Runtime.InteropServices.Marshal]::SecureStringToBSTR($Password))
$login = Send-Json 'POST' '/auth/login' @{ userName = $UserName; password = $plain }
if (-not $login.accessToken) { throw 'Sign-in needs a second step. Use the Configuration page instead.' }
$auth = @{ Authorization = "Bearer $($login.accessToken)" }

$draft = Send-Json 'POST' '/admin/configuration/drafts' @{ changeDescription = $Description } $auth
Write-Host "Draft version $($draft.versionNumber) created."

foreach ($file in Get-ChildItem $PackageDirectory -Filter *.json) {
    $section = [IO.Path]::GetFileNameWithoutExtension($file.Name)
    # The section content is sent as raw JSON so that every value (and its language texts) is kept exactly.
    $content = [IO.File]::ReadAllText($file.FullName, [Text.Encoding]::UTF8)
    $body = [Text.Encoding]::UTF8.GetBytes('{"content":' + $content.TrimStart([char]0xFEFF) + '}')
    $null = Invoke-Api 'PUT' "/admin/configuration/versions/$($draft.id)/sections/$section" $body $auth
    Write-Host "  $section"
}

$report = Send-Json 'POST' "/admin/configuration/versions/$($draft.id)/validate" $null $auth
if (-not $report.isValid) {
    $report.errors | ForEach-Object { Write-Host "  ERROR $($_.section) $($_.path): $($_.message)" -ForegroundColor Red }
    throw "The package is not valid; draft $($draft.versionNumber) was left as a draft."
}
$report.warnings | ForEach-Object { Write-Host "  warning $($_.section) $($_.path): $($_.message)" -ForegroundColor Yellow }
$null = Send-Json 'POST' "/admin/configuration/versions/$($draft.id)/submit" $null $auth
Write-Host "Version $($draft.versionNumber) submitted for approval. A second person approves and activates it on Administration -> Configuration."
