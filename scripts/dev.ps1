<#
.SYNOPSIS
  Start or stop the Smoke MKK stack locally without Docker (docs/PLAN.md §4.4, §8).

.DESCRIPTION
  Starts SQL Server LocalDB (MSSQLLocalDB) and makes sure the database SmokeMkk exists, then
  starts Umbraco (http://localhost:5000, backoffice /umbraco) and Nuxt (http://localhost:5174),
  each in its own window, with the variables from .env. Missing generated values (local test
  admin, Delivery API key) are added to .env on first run; values are never printed.

.EXAMPLE
  .\scripts\dev.ps1           # start everything
  .\scripts\dev.ps1 -Reset    # drop the local SmokeMkk database first (fresh install + seed)
  .\scripts\dev.ps1 -Stop     # stop Umbraco and Nuxt
#>
param([switch]$Stop, [switch]$Reset)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

$apiPort = 5000; $webPort = 5174
$instance = '(localdb)\MSSQLLocalDB'; $database = 'SmokeMkk'

function Test-Port([int]$port) {
    [bool](Get-NetTCPConnection -LocalPort $port -State Listen -ErrorAction SilentlyContinue)
}
function Stop-Port([int]$port, [string]$name) {
    Get-NetTCPConnection -LocalPort $port -State Listen -ErrorAction SilentlyContinue |
        Select-Object -ExpandProperty OwningProcess -Unique |
        ForEach-Object { Stop-Process -Id $_ -Force -ErrorAction SilentlyContinue; Write-Host "stopped $name (pid $_)" }
}
function Invoke-Sql([string]$query) {
    & sqlcmd -S $instance -E -b -Q $query | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "sqlcmd failed: $query" }
}

if ($Stop) {
    Stop-Port $webPort 'Nuxt'
    Stop-Port $apiPort 'Umbraco'
    return
}

# 1. Secrets: add the generated values .env is missing (names in .env.example).
$rng = [Security.Cryptography.RandomNumberGenerator]::Create()
function New-Secret([int]$bytes) { $b = New-Object byte[] $bytes; $rng.GetBytes($b); [Convert]::ToBase64String($b).TrimEnd('=').Replace('+', '-').Replace('/', '_') }
if (-not (Test-Path '.env')) {
    "# Local secrets, generated $(Get-Date -Format yyyy-MM-dd). Never commit.`nVENDON_API_KEY=`nVENDON_BASE_URL=https://cloud.vendon.net/rest/v1.9.0/`n" |
        Set-Content -Path '.env' -Encoding ascii -NoNewline
    Write-Host 'created .env; add your VENDON_API_KEY to it'
}
$envVars = @{}
Get-Content '.env' | Where-Object { $_ -match '^\s*[A-Z_]+=' } | ForEach-Object { $k, $v = $_ -split '=', 2; $envVars[$k.Trim()] = $v.Trim() }
$generated = [ordered]@{
    DB_PASSWORD            = { 'Aa1!' + (New-Secret 24) }   # compose only; SQL Server's complexity rule
    UMBRACO_ADMIN_NAME     = { 'Smoke Admin (lokal)' }
    UMBRACO_ADMIN_EMAIL    = { 'admin@example.com' }
    UMBRACO_ADMIN_PASSWORD = { New-Secret 18 }
    DELIVERY_API_KEY       = { New-Secret 32 }
    IMAGING_HMAC_KEY       = { New-Secret 32 }
}
foreach ($k in $generated.Keys) {
    if (-not $envVars[$k]) {
        # Add-Content appends to the last line when the file does not end with a newline.
        $raw = [IO.File]::ReadAllText((Resolve-Path '.env'))
        if ($raw.Length -gt 0 -and -not $raw.EndsWith("`n")) { [IO.File]::AppendAllText((Resolve-Path '.env'), "`r`n") }
        $envVars[$k] = & $generated[$k]
        Add-Content -Path '.env' -Value "$k=$($envVars[$k])" -Encoding ascii
        Write-Host "added $k to .env"
    }
}
if (-not $envVars['VENDON_API_KEY']) { Write-Warning 'VENDON_API_KEY is empty in .env: the site runs, stock answers 503' }

# 2. LocalDB and the database.
& sqllocaldb start MSSQLLocalDB | Out-Null
if ($Reset) {
    Stop-Port $apiPort 'Umbraco'
    Invoke-Sql "IF DB_ID('$database') IS NOT NULL BEGIN ALTER DATABASE [$database] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [$database]; END"
    Write-Host "dropped database $database"
}
Invoke-Sql "IF DB_ID('$database') IS NULL CREATE DATABASE [$database]"
Write-Host "LocalDB running, database $database ready"

# 3. Umbraco (unattended install, uSync import and the seeder run on startup). The LocalDB
#    connection string lives in backend/appsettings.Development.json; secrets come from here.
$apiVars = 'UMBRACO_ADMIN_NAME', 'UMBRACO_ADMIN_EMAIL', 'UMBRACO_ADMIN_PASSWORD', 'DELIVERY_API_KEY', 'VENDON_API_KEY', 'VENDON_BASE_URL', 'VENDON_POLL_SECONDS', 'SMTP_HOST', 'SMTP_PORT', 'SMTP_USER', 'SMTP_PASSWORD', 'MAIL_FROM', 'IMAGING_HMAC_KEY', 'SITE_URL'
if (Test-Port $apiPort) {
    Write-Host "port $apiPort is busy; assuming Umbraco already runs"
} else {
    foreach ($k in $apiVars) { if ($envVars[$k]) { Set-Item "Env:$k" $envVars[$k] } }
    Start-Process powershell -ArgumentList '-NoExit', '-Command', "`$Host.UI.RawUI.WindowTitle='SMOKE Umbraco :$apiPort'; dotnet run --project backend --launch-profile http"
    foreach ($k in $apiVars) { Remove-Item "Env:$k" -ErrorAction SilentlyContinue }
}

# 4. Nuxt (server-side Delivery API reads need the key; the browser never gets it).
if (Test-Port $webPort) {
    Write-Host "port $webPort is busy; assuming Nuxt already runs"
} else {
    if (-not (Test-Path 'frontend\node_modules')) { Write-Host 'installing frontend packages'; npm ci --prefix frontend | Out-Null }
    $env:NUXT_DELIVERY_API_KEY = $envVars['DELIVERY_API_KEY']
    $env:NUXT_UMBRACO_URL = "http://localhost:$apiPort"
    Start-Process powershell -ArgumentList '-NoExit', '-Command', "`$Host.UI.RawUI.WindowTitle='SMOKE Nuxt :$webPort'; npm run dev --prefix frontend -- --port $webPort"
    Remove-Item Env:NUXT_DELIVERY_API_KEY, Env:NUXT_UMBRACO_URL -ErrorAction SilentlyContinue
}

# 5. Wait until both answer, then open the site. The first Umbraco start installs the schema (slow).
$deadline = (Get-Date).AddSeconds(240)
foreach ($url in "http://localhost:$apiPort/health", "http://localhost:$webPort/") {
    while ($true) {
        try { Invoke-WebRequest $url -UseBasicParsing -TimeoutSec 5 | Out-Null; break }
        catch { if ((Get-Date) -gt $deadline) { throw "$url did not answer within 240 s; check its window" }; Start-Sleep -Milliseconds 500 }
    }
}
Write-Host "`nSMOKE is running:"
Write-Host "  site        http://localhost:$webPort"
Write-Host "  backoffice  http://localhost:$apiPort/umbraco   (local admin: UMBRACO_ADMIN_EMAIL / _PASSWORD in .env)"
Write-Host "  stop        .\scripts\dev.ps1 -Stop"
Start-Process "http://localhost:$webPort"
