# Smoke MKK

Website and store finder for Smoke MKK's vending machines (vapes, drinks, snacks) in and around the Main-Kinzig-Kreis.
Nuxt 4 (server-rendered Vue) with an OpenStreetMap map, Umbraco 17 as CMS and API, SQL Server. Rebuild in progress since 2026-12-07; the previous Vue SPA + Postgres alpha is git tag `alpha-final`.

Plan and rules: [`docs/PLAN.md`](docs/PLAN.md). Requirements (German, approved by OMS): [`docs/PFLICHTENHEFT.md`](docs/PFLICHTENHEFT.md). Agent setup: [`CLAUDE.md`](CLAUDE.md).

## Run without Docker (Windows)

Needs .NET 10 SDK, Node 24 and SQL Server LocalDB (comes with Visual Studio or the SQL Server Express installer).

```powershell
.\scripts\dev.ps1
```

It starts LocalDB, creates the database `SmokeMkk`, adds missing generated values to `.env` (local test admin, Delivery API key), then starts Umbraco (http://localhost:5000, backoffice at `/umbraco`) and the site (http://localhost:5174) in their own windows. The first start installs Umbraco, imports the document types (uSync) and seeds the sites, machines and texts. Put your `VENDON_API_KEY` into `.env` for live stock.

```powershell
.\scripts\dev.ps1 -Reset   # drop the local database first: fresh install and seed
.\scripts\dev.ps1 -Stop
```

If PowerShell refuses to run scripts, use `powershell -ExecutionPolicy Bypass -File .\scripts\dev.ps1`.

## Run with Docker

Needs Docker Desktop with WSL. Untested so far (WSL is not installed on the dev machine).

```powershell
Copy-Item .env.example .env   # then fill in every value
docker compose up --build -d
```

Open http://localhost; the backoffice is http://localhost/umbraco.

## Editing

Sign in at `/umbraco`. Texts of the home page, Impressum and Datenschutz, the sites and machines, the traffic-light threshold, the Instagram link and the Google Analytics ID are edited there (`docs/PLAN.md` §5.1). Stock, product names and prices are edited in Vendon Cloud; the site follows within a minute.

## Stock

Umbraco polls `machine/{vendonId}/products` on the Vendon Cloud API for every published machine with the server-side `VENDON_API_KEY` every `VENDON_POLL_SECONDS` (default 60) and serves the last list. Visitors see a traffic light (verfügbar / nur noch wenige / ausverkauft), never counts. Categories come from a keyword rule (`docs/PLAN.md` §4.2).

## Alpha tools (retired)

`scripts/deploy.ps1` (old VM) and `scripts/deploy-pages.ps1` (GitHub Pages snapshot) deploy the alpha and do not work with the rebuild. Hosting on Strato comes with a later ticket.
