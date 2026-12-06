<#
.SYNOPSIS
  Publish the static copy to GitHub Pages (docs/PLAN.md §8 "Static copy on GitHub Pages").

.DESCRIPTION
  Builds the frontend under the Pages subpath, then snapshots a running API's data into the
  output as plain files (api/locations, api/machines/<id>/inventory), so the static copy never
  calls the VM. Stock is frozen at publish time (the panel's "Stand" shows when); product search
  has no file and fails quietly. Adds 404.html (SPA deep-link fallback) and .nojekyll, and
  force-pushes the output as a single commit to the build-only repo.

.EXAMPLE
  .\scripts\dev.ps1               # local API with live Vendon stock (VENDON_API_KEY in .env)
  .\scripts\deploy-pages.ps1      # re-run to refresh the snapshot
#>
param(
    [string]$Repo = 'https://github.com/gabrieldickert/smoke-mkk-static-host.git',
    [string]$Base = '/smoke-mkk-static-host/',          # project site: served under /<repo>/
    [string]$Source = 'http://localhost:5000'   # a running Smoke MKK API (.\scripts\dev.ps1); read with GET only
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'   # Invoke-WebRequest is slow with the progress bar in 5.1
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
$out = Join-Path $root '.deploy\pages'   # git-ignored
$commit = (git rev-parse --short HEAD)

if (Test-Path $out) { Remove-Item $out -Recurse -Force }
& npm run type-check --prefix frontend
if ($LASTEXITCODE -ne 0) { throw 'type-check failed' }
$env:VITE_API_BASE = $Base.TrimEnd('/')   # api.ts then fetches <base>/api/... = the snapshot files
try {
    # build-only, not build: run-p drops flags on the way to vite. outDir is relative to frontend/.
    & npm run build-only --prefix frontend -- --base $Base --outDir ../.deploy/pages --emptyOutDir
    if ($LASTEXITCODE -ne 0) { throw 'vite build failed' }
} finally {
    Remove-Item Env:VITE_API_BASE
}

# Snapshot. Any failed request aborts the publish rather than shipping a partial copy.
# ponytail: frozen at publish time; live data on Pages needs CORS on the VM's API instead.
$api = Join-Path $out 'api'
New-Item -ItemType Directory $api | Out-Null
Invoke-WebRequest "$Source/api/locations" -UseBasicParsing -OutFile (Join-Path $api 'locations')
$ids = @((Get-Content (Join-Path $api 'locations') -Raw -Encoding UTF8 | ConvertFrom-Json).machines.id)
if ($ids.Count -eq 0) { throw 'snapshot: no machines in /api/locations' }
foreach ($id in $ids) {
    $dir = New-Item -ItemType Directory (Join-Path $api "machines\$id") -Force
    Invoke-WebRequest "$Source/api/machines/$id/inventory" -UseBasicParsing -OutFile (Join-Path $dir 'inventory')
}
Write-Host "== snapshot: $($ids.Count) machines from $Source"

Copy-Item (Join-Path $out 'index.html') (Join-Path $out '404.html')
New-Item -ItemType File (Join-Path $out '.nojekyll') | Out-Null

# ponytail: force-push of one commit; the repo is build output only. Clone + commit if history is ever wanted.
Push-Location $out
$ErrorActionPreference = 'Continue'   # git writes progress to stderr; PowerShell 5.1 would stop on it
try {
    git init -q -b main
    git -c core.autocrlf=false add -A
    git commit -q -m "Publish smoke-mkk $commit"
    if ($LASTEXITCODE -ne 0) { throw 'commit failed' }
    git push --force $Repo main
    if ($LASTEXITCODE -ne 0) { throw 'push failed' }
} finally {
    Pop-Location
}
Write-Host "== published $commit to $Repo"
