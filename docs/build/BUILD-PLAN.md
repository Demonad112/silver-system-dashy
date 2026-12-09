---
name: IT console build plan
description: Batched, autonomous build plan for the offline MSP attention board (.NET 10, single exe)
---
# Build Plan: Offline MSP Attention Board V1

Drop the whole `build/` folder into the new empty repo as `docs/build/` (plus `seed/` as `docs/seed/`). Then paste `prompts/00-coordinator-kickoff.md` into the new project's coordinator. Everything below is designed so no batch waits on Addy.

## 1. Stack decision

**Self-built, single-file .NET 10 (C#) Windows exe, SQLCipher via `SQLitePCLRaw.bundle_e_sqlcipher`, ASP.NET Core on 127.0.0.1 with server-rendered HTMX UI, hosted in a WebView2 window (browser fallback).** Windows-only is confirmed, and that removes Go's main advantage (cross-compile). .NET gives first-party Microsoft Graph SDK + MSAL, DPAPI, Credential Manager, Windows Service hosting and WebView2, and the GitHub `windows-latest` runner builds and tests it natively with no CGO or toolchain fiddling. It's also the stack where the spec's hard promises are cheapest to prove: pointer-only storage via typed events that have no body field, an egress-guarded `HttpClient` factory (one choke point for the network budget), and testable audit hash chain. Go+Wails v3 is viable but costs a CGO/SQLCipher build on Windows CI and a hand-rolled Graph/DPAPI layer; Rust is slower to ship for the same result. Reversal cost is low: the corpus, rules YAML and specs carry over.

Fixed choices (decisions D1-D12 in section 7 hold the defaults):

| Layer | Choice |
|---|---|
| Runtime | .NET 10 LTS, C#, nullable on, warnings as errors |
| Store | Microsoft.Data.Sqlite + SQLCipher, forward-only SQL migrations |
| Mail | Graph app-only, RBAC-scoped Application Mail.Read; .eml folder fallback; IMAP is a deferred seam |
| UI | ASP.NET Core minimal API + Razor + HTMX, embedded assets, no CDN, no external fonts |
| Shell | WebView2 window, `--browser` fallback; Kestrel binds 127.0.0.1 only with per-session token + Host/Origin check |
| Tests | xUnit, FsCheck (property), Verify (snapshots), Playwright + axe-core for UI/a11y |
| CI | GitHub Actions `windows-latest`, one required check named `ci` |

## 2. Batch overview

| Batch | Name | Modules (capability map) | Depends on | Parallel with | Est. PR size |
|---|---|---|---|---|---|
| B00 | Repo bootstrap | none | none | none | S |
| B01 | Core store + config + event schema | core-store | B00 | none | M |
| B02 | Audit log | audit-log | B01 | B03 | M |
| B03 | Classifier + replay harness + synthetic corpus | classifier | B01 | B02 | L |
| B04 | Platform: secrets, egress guard, collector runner, host | (cross-cutting) | B01, B02 | B03 (if still open), B06 | M |
| B05 | Mail collector | collector-mail | B04 | B06, B07, B08 | M |
| B06 | Board UI v1 (ranked, timeline, tiles, palette, a11y) | board-ui | B03, B01 | B04, B05 | L |
| B07 | Calls collector + quick-log | collector-calls | B04 | B05, B08, B09 | M |
| B08 | Datto collector | collector-datto | B04 | B05, B07, B09 | M |
| B09 | ConnectWise collector | collector-cw | B04 | B05, B07, B08 | M |
| B10 | Automation queue (draft-only) | automation-queue | B02, B03, B06 | B11, B12 | L |
| B11 | Reporting + onboarding | reporting | B03, B07 (B08/B09 enrich) | B10, B12 | L |
| B12 | Widgets (allowlisted fetcher) | widgets | B04 | B10, B11, B13 | S |
| B13 | Extension seams (contracts only, disabled) | extension-seams | B01 | B10-B12 | S |
| B14 | Hardening + release | none | all | none | M |

Critical path (first usable morning screen): B00 -> B01 -> B03 -> B04 -> B05 + B06 -> wire-up inside B06/B05 whichever merges second.

**Parallelism rules.** Max 2 concurrent batch threads (merge-conflict cost beats speed past 2). Only batches whose "Depends on" are all merged may start. Each batch owns its directories (listed per card); shared files (`Program.cs` DI registration, `docs/HANDOFF/INDEX.md`, migrations) use the conflict rules in section 6. Default run order if the coordinator runs 2 lanes:

| Lane A | Lane B |
|---|---|
| B00, B01 (serial, solo) | |
| B02 | B03 |
| B04 | B06 (demo data only) |
| B05 | B07 |
| B08 | B09 |
| B10 | B11 |
| B12 | B13 |
| B14 (solo) | |

## 3. Batch definition of done (all batches)

1. Scope implemented on branch `batch/BNN-slug` from latest `main`.
2. Tests written first for logic (red then green), acceptance criteria below each pass.
3. Local gate green: `dotnet build -warnaserror`, `dotnet test`, `dotnet format --verify-no-changes`.
4. `docs/HANDOFF/BNN-slug.md` written from `docs/build/handoff-template.md`, and `docs/HANDOFF/INDEX.md` line added; pushed in the same PR.
5. PR opened (non-draft once local gate is green) using the PR template, CI `ci` green, squash-merged, branch deleted.
6. Coordinator told "BNN merged" with the PR link; next batch starts. No batch ends with a question to Addy.

## 4. Batch cards

Conventions: paths are relative to repo root; `src/Board.X` projects; tests in `tests/Board.X.Tests`.

### B00 Repo bootstrap
- **Scope:** solution skeleton, CI, repo rules, docs scaffolding.
- **Files:** `Board.sln`, `Directory.Build.props` (nullable, warnaserror, analyzers, deterministic), `global.json` (.NET 10 SDK, rollForward latestFeature), `.editorconfig`, `.gitignore` (excludes `*.db`, `secrets*`, `dev/data`), `src/Board.App` (host, `--version`), `src/Board.Core` (empty), `tests/Board.Core.Tests` (one smoke test), `.github/workflows/ci.yml`, `.github/pull_request_template.md`, `.github/dependabot.yml` (NuGet + actions, weekly), `CLAUDE.md` (from `docs/build/CLAUDE.template.md`), `docs/HANDOFF/INDEX.md`, `docs/DECISIONS.md` (seed with D1-D12 from section 7), `docs/BLOCKERS.md`, `docs/ADDY-ACTIONS.md`, `docs/seed/` and `docs/build/` committed, `CONSTRAINTS.md` (quality bar: warnaserror, no skipped tests, coverage floor starts 0 and ratchets), `testdata/README.md` ("synthetic only").
- **CI jobs (single workflow, final aggregate job named `ci`):** restore, build `-warnaserror`, test with coverage (Cobertura, upload), `dotnet format --verify-no-changes`, `dotnet list package --vulnerable --include-transitive` fails on High/Critical, secret-pattern scan (gitleaks), `dotnet publish -r win-x64 -c Release /p:PublishSingleFile=true --self-contained` and upload artifact `board-win-x64`. Cache NuGet.
- **Repo settings (via `gh api`, best effort):** default branch `main`; squash merge only; delete branch on merge; allow auto-merge; branch protection on `main`: required status check `ci`, strict up-to-date off, no required reviews (solo owner cannot self-approve), no force push, linear history. If the API refuses (permissions), append the exact 3 clicks to `docs/ADDY-ACTIONS.md`, log in `docs/BLOCKERS.md` as non-blocking, and continue; the coordinator then merges with `gh api` after `ci` is green.
- **Acceptance:** CI green on the bootstrap PR; `board.exe --version` works from the published artifact in CI; branch protection state recorded in HANDOFF.
- **Tests:** smoke test; workflow lint (actionlint) in CI.

### B01 Core store + config + event schema
- **Scope:** encrypted SQLite store, migrations, event model, client-config loader, key handling interface.
- **Files:** `src/Board.Core/Events` (`Event`, `Pointer`, `Source`, `Kind`; **no body/attachment members, enforced by a reflection test**), `src/Board.Store` (connection factory, migrator, repositories for events, clients, state), `src/Board.Config` (client YAML schema + validator, YamlDotNet), `config/clients/_example.yaml`, `migrations/0001_init.sql` (see section 6 for naming), `tests/Board.Store.Tests`, `tests/Board.Config.Tests`.
- **Acceptance:** DB file is not readable as plain SQLite (header test); wrong key fails closed; migrations are forward-only, idempotent and checksummed; client YAML with unknown fields or secrets-looking values fails validation; subject text is stored as ciphertext column; 75 clients x 30 days x 500 events/day query for "ranked inputs" under 200 ms in a benchmark test (tagged, not required in CI).
- **Key handling default:** key is a 256-bit random value wrapped with DPAPI (user scope) in `%LOCALAPPDATA%`; interface `IKeyProvider` so B04 swaps in Credential Manager/TPM. If SQLCipher won't load on the runner, fall back per D4 and log it.
- **Tests:** table-driven config validation, store round-trip, tamper/wrong-key, migration idempotency, no-body reflection test.

### B02 Audit log
- **Scope:** append-only, hash-chained, encrypted log; verify; anchor export; `audit verify` CLI.
- **Files:** `src/Board.Audit` (`IAuditLog`, entry with `user_id` always set (default `owner`), `prev_hash`, `hash`, HMAC key separate from DB key), `migrations/0002_audit.sql` (separate DB file `audit.db`, not the main store), CLI verb `audit verify|anchor`, `tests/Board.Audit.Tests`.
- **Acceptance:** verify passes on a clean chain; fails with entry index on any single-entry edit, deletion, reorder or truncation (FsCheck property test over random chains); anchor export writes hash + count + timestamp to a user-chosen path; verify-on-start returns a status the UI can show; audit write failure fails the calling operation (fail closed) except for UI reads, which are queued.
- **Tests:** property tests for tamper classes; concurrency test (parallel appends keep chain linear).

### B03 Classifier + replay harness + synthetic corpus
- **Scope:** rules engine, urgency scoring, dedupe/correlation, "why is this red", replay against labeled corpus.
- **Files:** `src/Board.Rules` (rule model in YAML, evaluator, scorer, correlator by client+device+time window, `Explanation` type), `rules/default/*.yaml` (Datto alert categories, CW notification patterns, client-urgency keywords, VIP senders, aging), `tools/CorpusGen` (generates 14 days, ~300 mails/day equivalent of **synthetic pointer events with labels**, deterministic seed), `testdata/corpus/` (generated output, committed), `src/Board.Cli` verb `rules replay --corpus <dir> [--rules <dir>]` printing accuracy + confusion matrix + per-rule hit counts, `tests/Board.Rules.Tests`.
- **Acceptance:** replay on the committed corpus >= 80% correct (corpus designed so default rules reach it honestly; thresholds live in `CONSTRAINTS.md`, never edited down); every red result carries a rule id and human-readable reason (test asserts 100%); correlation collapses alert+ticket+mail on same device into one thread in fixtures; rule changes produce a stable `rule_hash`.
- **Tests:** table-driven rule tests, snapshot tests of explanations, replay regression gate.

### B04 Platform: secrets, egress guard, collector runner, host
- **Scope:** everything collectors need in common.
- **Files:** `src/Board.Platform`: `ISecretStore` (Windows Credential Manager via P/Invoke wrapper, in-memory fake for tests), `EgressGuard` (named `HttpClient` factory; allowlist from config `network.yaml`; every request audit-logged with host + purpose; any host not allowlisted throws), `ExposureBudget` (reads enabled paths, exposes to UI), `CollectorHost` (scheduler: per-collector interval, jittered backoff, 429 handling, circuit breaker, per-client `mode: api|mail-only`), `ICollector` (`Task<IReadOnlyList<Event>> CollectAsync(...)`), startup checks (BitLocker status via WMI = warn in UI + audit, not hard fail; D6), `Board.App` composition root, Kestrel on 127.0.0.1 with random port + session token, lock/unlock (panic key clears in-memory caches). `config/network.yaml` default = M365, Datto, CW placeholders, everything else off.
- **Acceptance:** a test collector runs on schedule and persists events; disallowed host request throws and is audited; two `HttpClient` constructions outside the factory fail an architecture test (NetArchTest rule: only `Board.Platform.Egress` may reference `System.Net.Http` clients); server refuses requests with bad Host/Origin/token and never binds non-loopback (test with socket probe); secret store never logs values (log-scrub test).
- **Tests:** fake clock for scheduler, architecture tests, loopback bind test.

### B05 Mail collector
- **Scope:** Graph app-only read of collector mailbox -> pointer events; `.eml` watch-folder fallback; on-demand body fetch (memory only).
- **Files:** `src/Board.Collectors.Mail` (`GraphMailCollector` using delta queries on one folder, `EmlFolderCollector`, sender->client matcher using client YAML domains, `IBodyFetcher` returning stream to UI, never persisted), recorded **synthetic** fixtures in `testdata/mail/`, `docs/runbooks/m365-collector-setup.md` (RBAC for Applications steps, remove tenant-wide consent, server-side rule), CLI `collect --source mail --dry-run` and `doctor mail`.
- **Acceptance:** stored rows contain only message ids, sender domain, client, category inputs, timestamps, encrypted subject; scan test proves no body text from fixtures appears in any DB or log after a run (strict-tier body scan); delta token persisted; Graph 429/5xx backoff tested with a fake handler; `.eml` mode produces identical events for the same fixture.
- **Tests:** contract tests against fixtures, body-leak scan, backoff tests. No live Graph in CI.

### B06 Board UI v1
- **Scope:** ranked client list (default), unified timeline, tile grid, client vault view (read-only timeline + notes), command palette, snooze-with-reason, audit status badge, exposure budget panel, lock.
- **Files:** `src/Board.Web` (minimal API + Razor + HTMX, embedded assets, strict CSP no inline/no external), `src/Board.Shell` (WebView2 host + `--browser`), `dev/demo-data` seeder (`--demo-data` uses synthetic corpus), keyboard map (`j/k`, `Enter`, `l`, `/`, `a` reserved for B10), `tests/Board.Web.Tests`, `tests/e2e` (Playwright + axe).
- **Acceptance:** morning screen renders < 2 s with 75 clients and 30 days of demo data (perf test); every ranked client shows a reason string; red/amber never color-only; axe-core has zero serious/critical violations on all three views; all actions reachable by keyboard; reduced-motion respected; CSP test: no network requests other than 127.0.0.1 during e2e run (Playwright request log).
- **Tests:** snapshot (Verify) of rendered partials, Playwright flows, axe, perf budget test.
- **Note:** if B05 is already merged, wire real events; otherwise demo data only and B05's PR wires it (B05 card inherits "wire-up" acceptance if it merges second).

### B07 Calls collector + quick-log
- **Scope:** manual call form + timer with hotkey, SMS Backup & Restore XML importer from a watched folder, carrier CSV reconciliation.
- **Files:** `src/Board.Collectors.Calls`, number->client matcher, global hotkey in shell (Win32 `RegisterHotKey`), draft time-entry model (draft only), `testdata/calls/*.xml|csv` synthetic, runbook `docs/runbooks/samsung-call-export.md` (setup + Syncthing LAN-only notes, flagged "verify on One UI").
- **Acceptance:** hotkey to saved call in <= 10 s measured by an e2e timing test with scripted input (budget 10 s, assertion 6 s); XML importer is idempotent (re-import = no dupes); XML with unknown fields tolerated; carrier CSV flags calls with no logged time (fixtures); phone numbers stored hashed + last-4 hint (D9).
- **Tests:** importer property test for idempotency, timing e2e.

### B08 Datto collector
- **Files:** `src/Board.Collectors.Datto` (OAuth2 token with 100 h JWT refresh, sites/devices/open+resolved alerts, patch status, quota-aware throttle at 80% of 600/60s), fixtures `testdata/datto/`, `doctor datto` verifying view-only (attempt of a write endpoint is **never** made; permission is inferred from API user role endpoint if available, else documented manual check).
- **Acceptance:** alert->event mapping covers category/priority; site->client mapping via YAML; throttle test never exceeds budget with fake clock; 429/403 handling backs off and audits; no write verbs compile in the client (architecture test: only GET).

### B09 ConnectWise collector
- **Files:** `src/Board.Collectors.ConnectWise` (Basic auth `company+public:private`, mandatory `clientId` header, base URL configurable for cloud or on-prem, paging, tickets by board/status, time entries, agreements), fixtures, `doctor cw` (week-one access check: auth, clientId, role scope, version/codebase), per-client `mode: mail-only` honored.
- **Acceptance:** GET only (architecture test); adaptive backoff on 429 (no Retry-After assumed); ticket events carry company id mapping; `doctor cw` outputs a pass/fail table with actionable messages.

### B10 Automation queue (draft-only)
- **Files:** `src/Board.Automation` (runbook YAML: `when` -> `draft`, draft types: CW ticket, CW time entry, client email, note; queue; approve/reject/snooze; approvals bound to `rule_hash`; editing a rule invalidates pending approvals; replay mode "what would this have drafted last 14 days"), UI Queue view, exporter writing approved drafts to `exports/` as JSON/.eml for manual use. **No CW write and no mail send in V1** (D8): "approve" logs approval and exports the draft.
- **Acceptance:** approval always audit-logged before export; rule edit invalidates pending approvals (test); autonomous tier compiles but is off by default and unreachable without config flag + audit entry; replay never emits externally.

### B11 Reporting + onboarding
- **Files:** `src/Board.Reporting` (monthly per-client draft from logged data: tickets, alerts by type, patch compliance, calls/hours, incidents; static self-contained HTML + print-to-PDF stylesheet, no external assets; hash + timestamp footer), `templates/onboarding/*.yaml` checklist generator with progress on the board.
- **Acceptance:** report generated for every demo client with zero manual input; HTML has no external URLs (test); report content snapshot tests; report generation is audit-logged.

### B12 Widgets
- **Files:** `src/Board.Widgets` clock (local), weather/news via isolated fetcher with fixed allowlist, no client data in requests (test inspects outgoing request), **off by default**.
- **Acceptance:** disabled = zero requests (test); enabled shows in exposure budget panel; fetcher cannot access store (architecture test).

### B13 Extension seams
- **Files:** `src/Board.Contracts` (interfaces + DTOs: static summary export, private-network PWA read API, push-only alerts, replication target, phone-event ingest), all behind feature flags **off** and absent from DI unless enabled; `docs/seams.md`.
- **Acceptance:** with defaults, no new listener or egress path exists (test: socket and EgressGuard inventory unchanged); enabling any seam requires config + writes an audit entry.

### B14 Hardening + release
- **Scope/Files:** network-capture test harness (`tools/netcheck`, ETW or `pktmon` run against a scripted day. CI uses egress-guard inventory + Playwright request log; real capture steps documented in ADDY-ACTIONS), disk scan for message bodies, threat-model doc, backup/restore runbook and restore test, performance pass against success criteria, signed-release workflow (`release.yml` on tag: publish single-file exe, SHA-256, SBOM via `dotnet CycloneDX`), `docs/OPERATIONS.md`, final `docs/ADDY-ACTIONS.md` checklist (live access checks, M365 RBAC, Datto API user, CW API member, Samsung export test, 2 weeks real mail scrub).
- **Acceptance:** every SPEC-V1 section 8 success criterion has a test or a documented manual check mapped in `docs/ACCEPTANCE-MATRIX.md`; release workflow dry-run green; `v0.1.0` tag proposed (not pushed) in HANDOFF.

## 5. Autonomy rules

| Situation | Action |
|---|---|
| Spec/plan ambiguity | Choose the default in section 7 or the most conservative reading, append to `docs/DECISIONS.md` (id, date, batch, choice, reason, revisit trigger), keep going |
| Needs live credentials or real client data | Never. Use fixtures; add the live check to `docs/ADDY-ACTIONS.md` as non-blocking |
| New dependency | Allowed if MIT/Apache/BSD, maintained, no telemetry, version pinned, listed in `docs/DECISIONS.md`. Otherwise write it ourselves |
| New network destination | Forbidden beyond `network.yaml` defaults |
| Schema change after merge | New migration only, never edit applied migrations |
| Red CI | See section 8 |
| Scope too large for one PR | Split into `BNNa`, `BNNb` PRs inside the same batch thread, same handoff doc |
| Batch discovered work for another batch | Add to that batch's "Inbox" in `docs/HANDOFF/INBOX.md`, do not build it |

## 6. Shared-file and conflict rules (for parallel lanes)

- **Migrations:** `migrations/NNNN_<batch>_<slug>.sql`, ranges reserved: B01 0001-0049, B02 0050-0099 (audit.db has its own folder `migrations/audit/`), B03 0100-0149, B05 0200, B07 0300, B08 0400, B09 0500, B10 0600, B11 0700, B12 0800, B13 0900. Never renumber.
- **DI registration:** each project exposes `AddBoard<Name>(this IServiceCollection)`; `Program.cs` gets one line per module, appended alphabetically. Resolve conflicts by keeping both lines.
- **Handoff index:** append-only table; conflicts keep both rows.
- **Before opening PR:** `git fetch && git rebase origin/main`, rerun local gate. If rebase conflicts are in shared files only, resolve and continue; otherwise log a blocker.

## 7. Spec open questions as decision points (defaults, none block)

| ID | Question (SPEC-V1 s10) | Default used | Revisit when |
|---|---|---|---|
| D1 | Go or Rust? | **.NET 10** (section 1) | Never unless SQLCipher or WebView2 blocks |
| D2 | Graph vs IMAP OAuth | **Graph app-only + RBAC**; `.eml` folder fallback; IMAP is a seam | Tenant policy blocks app registration |
| D3 | CW cloud vs on-prem | Both supported via configurable base URL; `doctor cw` decides | Week-one access check |
| D4 | SQLCipher availability | `bundle_e_sqlcipher`; fallback = field-level AES-GCM for subject/notes + BitLocker required | Package fails on runner |
| D5 | Datto view-only user | Assume yes; GET-only client enforced in code regardless | Addy cannot create user |
| D6 | BitLocker check | Warn + audit, do not hard-fail | Addy wants hard-fail |
| D7 | Client privacy tiers | Tiers `strict|standard|mailonly` supported in config; every client defaults to `standard` | Addy classifies clients |
| D8 | CW writes / send mail | **None in V1**; approval exports draft files | V2 review |
| D9 | Phone numbers storage | Hash + last-4 hint | Never |
| D10 | Sample data | Synthetic corpus generator; real scrubbed mail swaps in via `testdata/corpus-real/` (git-ignored) | Addy supplies 2 weeks |
| D11 | Samsung export path | Watched folder; method documented, Syncthing optional | One UI test |
| D12 | UI shell | WebView2 window + `--browser` fallback | WebView2 runtime missing |

## 8. Red CI and blocker handling

1. **Red CI:** read the failing job log, fix root cause, push, re-run **only failed jobs/tests** (`gh api -X POST .../actions/runs/{id}/rerun-failed-jobs` for infra flakes only). Never skip, delete, weaken a test, lower a threshold in `CONSTRAINTS.md`, or push empty commits.
2. **Attempt budget:** 3 fix cycles per distinct failure. On the 4th, stop that approach, write `docs/BLOCKERS.md` entry (batch, failure, what was tried, hypothesis), open the PR as draft, mark batch `BLOCKED` in `docs/HANDOFF/INDEX.md`, and **continue with any batch that does not depend on it**. Dependents wait; the coordinator reports once in the project chat and keeps running other lanes.
3. **Flaky test:** quarantine is forbidden. Fix determinism (fake clock, fixed seed); if infra flake, re-run failed job once.
4. **Merge conflict:** rebase per section 6; if semantic conflict, the later PR owner adapts.
5. **Blocking decision:** pick default from section 7 (or the conservative one), log in `docs/DECISIONS.md`, continue. Only these stop work: loss of repo access, GitHub outage, or a security finding where a secret or real client data was committed (rotate, purge, log in BLOCKERS, notify).
6. **Dependabot / vuln gate failing mainline:** a dedicated `chore` thread fixes before the next batch starts.

## 9. Coordinator loop (summary; full prompt in `prompts/00-coordinator-kickoff.md`)

1. Read this plan, `docs/HANDOFF/INDEX.md`, `docs/BLOCKERS.md`.
2. Pick next startable batches (deps merged, <= 2 lanes).
3. Start one thread per batch with the matching `prompts/BNN-*.md`.
4. When a thread reports merged: verify `main` CI green, confirm HANDOFF doc exists, update the run ledger, start next.
5. When all done or only blocked batches remain: post one summary with `ADDY-ACTIONS.md` contents.

## 10. Addy-side one-time setup (outside the build, non-blocking)

| Step | When |
|---|---|
| Create empty GitHub repo (private), attach it to the new project | Before kickoff |
| Install the Claude GitHub App on that repo | Before kickoff |
| Allow auto-merge + branch protection if B00 reports API refusal | After B00 |
| M365 collector mailbox, Graph app registration, RBAC scope | Before live B05 test |
| Datto View-only API user, CW API member + clientId | Before live B08/B09 test |
| 2 weeks scrubbed real mail into `testdata/corpus-real/` | Anytime, improves B03 |
