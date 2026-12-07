# Smoke MKK — project guide

Entry document for anyone (human or agent) working in this repository: what the project is, where the rules live, how work is split between agents, how to run and verify it. It deliberately does not repeat the plan — `docs/PLAN.md` is the constitution and this file says when to read which part.

If a request conflicts with a rule here or in `docs/PLAN.md`, say so and propose the alternative — do not silently deviate.

## 0. What this is

**Smoke MKK** operates 39 self-service vending machines at 24 sites (vapes, drinks, snacks) around the Main-Kinzig-Kreis, Hessen. This repository is their website: an **OpenStreetMap store finder** — one marker per site, click → each machine's current stock from Vendon — plus pages OMS edits itself. Since 2026-12-07 it is being **rebuilt on Nuxt 4 (SSR) + Umbraco 17 + SQL Server** per the approved `docs/PFLICHTENHEFT.md` (requirements from OMS's Lastenheft v0.3). The previous Vue SPA + minimal API + Postgres alpha is tag `alpha-final`. A shop follows in a later phase with its own Lastenheft.

Milestone R1 (port the alpha onto the new stack, texts editable) is in progress; `docs/PLAN.md` §9.1 says what exists.

Stack: Umbraco 17 (C# / .NET 10) + uSync · SQL Server 2022 (LocalDB in dev) · Nuxt 4 (Vue 3, TypeScript, SSR) · Tailwind 4 + Inspira UI + motion-v · Leaflet 1.9.

## 1. Where the rules live — read the right part first

| Touching | Read first | Skill to invoke |
|---|---|---|
| anything | `docs/PLAN.md` §1–§2 (context, decisions) | `agent-skills:using-agent-skills` when unsure which applies |
| `frontend/**` — Nuxt pages, components, styles, layout, copy placement, review | `docs/PLAN.md` §4.3, §5, §5.1, §6 | **`ui-ux-pro-max` — mandatory, first, every time**; then `agent-skills:frontend-ui-engineering`; browser checks: `agent-skills:browser-testing-with-devtools` |
| `backend/**` — Umbraco, document types, endpoints, DTOs, seeder | `docs/PLAN.md` §4.2, §5, §5.1, §3 | `agent-skills:api-and-interface-design`; the Vendon proxy: `agent-skills:security-and-hardening` |
| `docker-compose.yml`, Dockerfiles | `docs/PLAN.md` §4.4 | — |
| planning tickets, reconciling reports, committing (PM) | `docs/PLAN.md` §7, §9; requirement numbers from `docs/PFLICHTENHEFT.md` | `agent-skills:planning-and-task-breakdown`, `agent-skills:code-review-and-quality`, `agent-skills:git-workflow-and-versioning` |
| something broke | — | `agent-skills:debugging-and-error-recovery` |
| adding a dependency, a table, a document type, a route, a string | `docs/PLAN.md` §10 (skipped list) | — if it is there, it needs a PM decision written into the plan first |

Skills: `ui-ux-pro-max` lives in `.claude/skills/` (project); the `agent-skills:*` set comes from the **addyosmani/agent-skills** plugin enabled in `.claude/settings.json` (loads at session start). The agent definitions pin their skills in frontmatter and repeat them as the first action — a specialist that skipped its skill has skipped a rule.

`docs/PLAN.md` is the source of truth, not the code. A decision that changes it is written back **in the same change**, by the PM.

## 2. Working with agents

Three agents, defined in `.claude/agents/`. One orchestrator, two specialists, never several peers editing the same tree.

| Agent | Role | Owns (writes) | Never touches |
|---|---|---|---|
| `smokemkk-pm` | orchestrator / project manager | root files, `docker-compose.yml`, `docs/**`, `CLAUDE.md`, `.claude/**`, `README.md`; the **contract** (§5), the **German copy** (§6), the **verification run** (§7), git commits | `backend/**`, `frontend/**` |
| `smokemkk-backend` | Umbraco 17, uSync, SQL Server, Vendon poller, `/api` routes, backend Dockerfile | `backend/**` | everything else |
| `smokemkk-frontend` | Nuxt, Vue, Tailwind, Inspira, Leaflet, frontend Dockerfile — **always through `ui-ux-pro-max`** | `frontend/**` | everything else |

The session that opens this repository **is the PM** unless it was spawned as a specialist. Adopt the role: read `docs/PLAN.md` §9, take a ticket, dispatch. `Explore` (built-in, read-only) is available to everyone for fan-out searching; there are no other workers.

Rules:

1. **One writer per path.** The table above is the fence. Two agents in one file is a merge conflict with no merge tool in the loop.
2. **The contract comes before the parallelism.** `frontend/app/utils/api.ts` mirrors the `record`s in `backend/Program.cs`, and both mirror `docs/PLAN.md` §5; document-type aliases are fixed in §5.1. Neither specialist invents a shape; a needed change is reported to the PM, who edits §5 first and then hands the same bytes to both.
3. **German copy is decided once**, in §6, by the PM. A specialist that needs a new string reports it; it does not coin it.
4. **Document types are single-writer.** Only `smokemkk-backend` changes them (uSync files in `backend/uSync/`), only as §5.1 says.
5. **Specialists report in a fixed shape** — *changed · contract · rules · verified · left undone* — so the PM can reconcile two reports without re-reading both halves of the tree. *Rules* names the plan section and the skills applied, plus any deviation; a deviation is the PM's decision, not the specialist's.
6. **Verification is never delegated.** Only the PM runs `docs/PLAN.md` §7, once, after both specialists have reported. A specialist's `dotnet build` or `npm run build` is useful and is not that.
7. **Dispatch flows downward only.** Specialists hold no `Agent` tool; the PM does. A specialist that finds work outside its fence stops and reports it.
8. **Ticket first.** Do not start a specialist against an unticketed change — the scope fence *is* the ticket.

Do not run two PM sessions against the same working tree; they share no context and both believe they are the only writer. If two lines of work must run at once, split along the backend/frontend boundary — which is the one split this repository is built for — or use a separate git worktree per session.

## 3. Layout

```
backend/     Umbraco 17 site — Program.cs (§5 routes), Vendon.cs (poller), Mail.cs (form mail queue), Seeder.cs, uSync/ (doc types), appsettings*.json, Dockerfile
frontend/    Nuxt 4 — nuxt.config.ts, app/{app.vue,layouts,pages,components,assets,utils}, server/ (Delivery API reads), public/, Dockerfile
scripts/     dev.ps1 (LocalDB + Umbraco :5000 + Nuxt :5174, no Docker); deploy*.ps1 are alpha tools (retired)
docs/        PLAN.md (constitution), PFLICHTENHEFT.md (approved requirements, German) — later ADRs as docs/ADR-00N-topic.md
docker-compose.yml   db (SQL Server 2022 Express) · api (Umbraco, :8080 internal) · web (Nuxt, :80 published)
.env.example         names only — copy to .env, never commit .env
.claude/agents/      smokemkk-pm.md, smokemkk-backend.md, smokemkk-frontend.md
.claude/skills/      ui-ux-pro-max (project skill)
.claude/settings.json  plugins: claude-seo, agent-skills
.claude/launch.json  web-dev (Nuxt :5174), api-dev (Umbraco :5000) for the browser preview
```

## 4. Commands

```powershell
.\scripts\dev.ps1                      # LocalDB + Umbraco (http://localhost:5000, backoffice /umbraco) + Nuxt (http://localhost:5174); -Stop to stop
docker compose up --build -d          # the whole stack → http://localhost (needs WSL, see below)
npm run dev --prefix frontend -- --port 5174   # Nuxt alone, proxies /api, /umbraco, /media → :5000
npm run build --prefix frontend       # Nuxt production build
npm run typecheck --prefix frontend   # nuxi typecheck
dotnet build backend -warnaserror
```

Stock is live from the Vendon Cloud API (`docs/PLAN.md` §4.2 "Vendon poll"); the operator edits stock in Vendon Cloud and page texts, sites and settings in the Umbraco backoffice.

**Docker Desktop is installed but cannot start until WSL is installed (`wsl --install` as admin, then reboot).** Until then: compose is untested; develop and verify with `.\scripts\dev.ps1` (LocalDB).

## 5. Non-negotiables

1. **German to people, English to developers.** UI copy, legal pages, backoffice labels and anything a visitor or editor reads: German, informal *du* for visitors. Code, aliases, comments, commit messages, docs, logs: English. Exception: `docs/PFLICHTENHEFT.md` is a German customer document.
2. **Keys are a trust boundary.** `VENDON_API_KEY`, `DELIVERY_API_KEY` and the Umbraco admin password live in env vars only, are used only server-side, never logged, never in a URL, a response or the browser bundle; the Delivery API stays private. For Vendon: the inventory route returns `503` when it is not configured (never "open") and `502` when Vendon fails. Everything from Vendon is untrusted input: only the fields §4.2 names are read.
3. **The skipped list (§10) is binding.** No Pinia, no vue-leaflet, no shadcn-vue, no Iconify, no Nuxt modules, no test framework, no extra runtime dependency or NuGet package without a PM decision written into the plan.
4. **Frontend work goes through `ui-ux-pro-max`.** Every frontend ticket, not only the first — the skill is the design method, not a one-off palette picker.
5. **Legal floor.** `Impressum` and `Datenschutz` reachable from every page, the age gate included (it stays closed on the legal pages); visible OpenStreetMap attribution on the map; the 18+ dialog on first visit. These are not polish.
6. **Accessibility floor.** Native `<dialog>`, keyboard-reachable markers/list/links, visible focus, ≥ 4.5:1 text contrast on the dark palette, animations off under `prefers-reduced-motion`. The machine list in the inventory panel is the text fallback for the map.
7. **Secrets stay out of git.** `.env` is ignored; `.env.example` carries names only. Only `web` publishes a host port.
8. **Seed never overwrites.** The startup seeder creates content only when no `location` exists; editor changes survive every restart. uSync carries document types only, never content.
9. **Minimal by design.** Records next to endpoints, one `Program.cs`, Umbraco's own services instead of layers, raw Leaflet in one component, plain fetch. A deliberate corner with a known ceiling carries a `// ponytail:` comment naming the ceiling and the upgrade path.
