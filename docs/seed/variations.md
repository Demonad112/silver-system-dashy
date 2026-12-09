---
name: IT console architecture variations
description: Plan-only: 4 build variations + recommended fully self-built option for the MSP attention board
---
# MSP Attention Board: Build Variations (plan only, 2026-12-09)

Inputs: idea-refinement.md, exploration.md, spec/SPEC-V1.md, spec/capability-map.md. The spec is treated as **non-strict**: its assumptions (Go, SQLCipher, Graph vs IMAP, etc.) and its 7 open questions stay open. Every variation below satisfies the confirmed constraints unless it says otherwise: Windows PC only, L1 network posture (outbound to M365, Datto, ConnectWise only), read-only ingest, pointer-only storage, logged approval before any write or send.

## TL;DR

| Rank | Variation | One line | Time to first useful morning screen | Fits "offline/evidence-grade" |
|---|---|---|---|---|
| **Recommended** | **S. Fully self-built (.NET 10 or Go, single exe)** | Everything in SPEC-V1, one hardened binary you own | 4-6 weeks part-time, full V1 ~12-16 | Full |
| 1 | **B. PowerShell-native + static board** | Your existing skill set; scheduled PS7 collectors write SQLite, a generated local HTML board | 1-2 weeks | High (small surface) but weak interactivity |
| 2 | **C. Hybrid: Node-RED collectors + thin custom UI** | Low-code plumbing, hand-built board | 3-4 weeks | Medium-high |
| 3 | **A. Assembled stack: n8n + SQLite/Postgres + Grafana** | Glue existing tools, minimal code | 1-2 weekends | Low-medium (sprawl, many listeners) |
| 4 | **D. PowerShell Universal app** | Commercial PS platform gives UI, scheduler, API in one | 2-3 weeks | Medium (closed product, paid) |

**Why S is recommended:** pointer-only storage, a hash-chained audit, approvals bound to rule hashes and "zero unexpected egress" are the product's differentiators, and none of the assembled stacks can prove them. They're good for validating the classifier fast, which is why the suggested path is **spike on B (or A) for 2 weeks, then build S**, reusing the rules and fixtures.

---

## 0. How I reasoned about this

1. **What actually has to be true?** The hard parts aren't the dashboard. They are (a) getting signal out of M365/Datto/CW without storing bodies, (b) classifying 150-500 mails/day so ~80% is right, (c) making the audit and approvals trustworthy. A variation is only good if it does (b) cheaply and doesn't make (a) and (c) impossible.
2. **The riskiest assumption is classification quality**, not the tech stack. So the cheapest variation that tests it on real mail is valuable even if thrown away.
3. **Assembled tools buy speed but cost provability.** Every extra runtime (Node, Grafana, Postgres) is another listener, another updater phoning home, another place data lands on disk. That fights the "no body on disk, zero unexpected egress" success criteria.
4. **Windows-only changes the stack math.** SPEC-V1 assumed Go. On a Windows-only target, .NET gets first-party Graph SDK, MSAL, DPAPI, Windows Service hosting and WebView2, so I've reopened Go vs .NET vs Rust (section S.2) rather than lock it.
5. **Seams over features.** Mobile, sync and live phone stay off, but each variation is scored on how cleanly it could add them later.

## 1. Verified facts that shape the options (checked 2026-12-09)

| Fact | Impact | Source |
|---|---|---|
| Exchange Online **RBAC for Applications** replaces Application Access Policies. Role `Application Mail.Read` can be scoped to a management scope/AU. RBAC grants are **additive**: you must remove the tenant-wide Entra `Mail.Read` consent or scoping does nothing. | Graph app-only read of *only* the collector mailbox is clean and auditable. Strong case for Graph over IMAP. | [MS Learn](https://learn.microsoft.com/Exchange/permissions-exo/application-rbac) |
| Datto RMM API v2: OAuth2, 600 reads/60s account-wide, 429 then temporary IP block on abuse. | Polling every 2-5 min is trivially within budget for any variation. | [Datto docs](https://rmm.datto.com/help/en/Content/2SETUP/APIv2.htm) (from exploration) |
| Maintained Datto PowerShell modules exist (`Celerium.DattoRMM` 2.0, `DattoRMM.Core`). | Makes variation B cheap. Community code: pin versions and review before use with your keys. | [PSGallery Celerium.DattoRMM](https://www.powershellgallery.com/packages/Celerium.DattoRMM/2.0.0), [DattoRMM.Core](https://www.powershellgallery.com/packages/DattoRMM.Core/) |
| ConnectWise PSA PowerShell modules exist (`ConnectWiseManageAPI`, `cwmApi`); a `Connectwise-SDK-2026.4` NuGet package exists. CW API still needs a registered `clientId`. | B and S both have ready clients. NuGet SDK is third-party, review before trusting. | [PSGallery ConnectWiseManageAPI](https://www.powershellgallery.com/packages/ConnectWiseManageAPI/0.5.0), [NuGet](https://www.nuget.org/packages/Connectwise-SDK-2026.4) |
| n8n self-hosted under the Sustainable Use License is free for internal business use. Telemetry off via `N8N_DIAGNOSTICS_ENABLED=false`, `N8N_VERSION_NOTIFICATIONS_ENABLED=false`; full isolation needs extra config. | A is legal and can be quietened, but you must prove isolation with a capture. | [n8n telemetry](https://docs.n8n.io/deploy/host-n8n/configure-n8n/security/control-telemetry), [SUL explainer](https://www.ssdnodes.com/learn/lang/de/n8n-sustainable-use-license-explained) |
| PowerShell Universal is now Devolutions'. Free Developer Edition is **non-production only**. Business Server licence is US$489.99/yr. | D costs ~$490/yr and is a closed dependency. | [Devolutions blog](https://devolutions.net/blog/2026/02/powershell-universal-developer-edition-unlock-full-features-at-no-cost), [ComponentSource](https://www.componentsource.com/product/powershell-universal/prices) |
| Grafana SQLite datasource (`frser-sqlite-datasource`) is maintained (v4.0.10, updated Dec 2026), community plugin. | A can read SQLite directly; no Postgres needed. | [Grafana plugins](https://grafana.com/grafana/plugins/frser-sqlite-datasource/) |
| Wails v3.0.0 (Go desktop, native webview, tray, multi-window) is released with a stability promise for desktop. | Makes "Go + native window, no listening port" a real option for S. | [Wails v3 release](https://newreleases.io/project/github/wailsapp/wails/release/v3.0.0) |
| New Outlook has no COM add-in model. | Rules out Outlook-scripting ingest in every variation. Use server-side rule to collector mailbox. | exploration.md |

**Unverified, test in week one (all variations):** SQLCipher packaging on Windows for your chosen language; whether your CW instance is cloud or on-prem; Samsung/One UI behaviour of SMS Backup & Restore scheduling; real Datto/CW email formats.

## 2. Shared building blocks (same in every variation)

- **Mail path:** M365 server-side transport/inbox rule copies client, Datto and CW mail into a dedicated collector mailbox. Read via Graph app-only with RBAC-scoped `Application Mail.Read` (preferred) or IMAP OAuth (fallback). Store `internetMessageId`, Graph id, sender domain, client match, category, urgency, timestamps. Subject encrypted. Body fetched on demand only.
- **Datto:** View-only API user, poll sites/devices/open alerts every 2-5 min.
- **ConnectWise:** read-only API member, poll tickets/time/agreements by board+status, adaptive backoff (no published limits). Per-client "mail-only" toggle.
- **Calls:** hotkey/manual timer first; SMS Backup & Restore XML on a schedule, synced to the PC by Syncthing (LAN, relays disabled); monthly carrier CSV reconciliation.
- **Client config:** one YAML per client (domains, phone numbers, Datto site id, CW company id, privacy tier, rules). Secrets never in YAML.
- **Secrets:** Windows Credential Manager / DPAPI.
- **Weather/news:** off by default, single allowlisted fetcher, no client data in requests.
- **Corpus:** 2 weeks of scrubbed mail labelled once, reused to replay rules in every variation. This is the asset that carries over when you switch variation.

## 3. Variations

### A. Assembled stack: n8n + SQLite + Grafana
**How it works:** n8n (self-hosted, Windows service via Node or Docker Desktop) runs scheduled workflows: Graph mail poll, Datto poll, CW poll, call XML file watcher. Each writes rows to SQLite. Classification is a Code node (JS rules) or a Switch tree. Grafana reads SQLite and shows a per-client table, timeline and stat tiles. Drafts land in an n8n "approval" table; you approve via a Grafana link that hits an n8n webhook on 127.0.0.1, which then creates the CW ticket or mail draft.

| Aspect | Detail |
|---|---|
| Integrations | Native n8n nodes for Microsoft Outlook/Graph and HTTP Request for Datto/CW; no first-party Datto node (verify), so HTTP + OAuth credential. |
| Offline/privacy | Two web servers (n8n 5678, Grafana 3000) must be bound to 127.0.0.1. n8n stores execution data **including payloads** by default, so you must disable/prune execution saving or bodies end up on disk. Telemetry off via env vars; still capture-test. Grafana: disable analytics/update checks. |
| Audit | No real hash chain. Possible via a Code node appending hashes, but it isn't tamper-evident against the platform itself. |
| Effort | 1-2 weekends to a working board. |
| Risks | Payload persistence in execution logs; JS code nodes become an unversioned codebase; Grafana is a reporting UI, not a triage UI (no j/k, weak "why is this red"). Licence fine for internal use; not resellable. |
| Seams | Mobile: Grafana on LAN (breaks L1 unless careful). Sync: export Postgres. Phone: n8n webhook. |
| Best for | Proving the classifier and the morning list on real mail in days, then throwing away. |

### B. PowerShell-native collectors + generated static board (rank 1 of the alternatives)
**How it works:** PowerShell 7 scripts, one per collector, run from Task Scheduler (or one scheduled "tick" script) under your user. They use `Microsoft.Graph` (or raw REST), `Celerium.DattoRMM`/`DattoRMM.Core`, `ConnectWiseManageAPI`, and `PSSQLite` (or `System.Data.SQLite`) to write pointer rows. A rules script scores clients from YAML rules. A render script writes a **static HTML board** (ranked list, timeline, tile grid via plain JS over an embedded JSON blob) to a local folder; you open it in Edge (file://, or auto-refresh every 2-5 min). Actions are PowerShell functions you run from a small launcher (`board approve 42`, `board call start`) or a pinned Windows Terminal profile.

| Aspect | Detail |
|---|---|
| Integrations | All four via existing modules; carrier CSV with `Import-Csv`. |
| Offline/privacy | Smallest surface of any variation: no listening port at all. Bodies never touched except on-demand `Get-MgUserMessage` to screen. |
| Audit | Hash chain is ~40 lines of PS (SHA-256 of previous entry + record, appended JSONL, anchored to USB weekly). Encrypt with DPAPI (`ProtectedData`). Good enough, though tamper-evidence relies on the script, not a hardened binary. |
| Effort | 1-2 weeks to morning screen, 4-6 for calls/reports. Your existing skill set. |
| Risks | Interactivity is the weak point: one-click approve from HTML needs a local listener (that's where it creeps toward C or S). Scripts sprawl without discipline. Module supply chain: pin and vendor them. Static HTML can't hold encrypted subjects unless decrypted at render, so render file must sit in a DPAPI-protected/BitLocker location and be wiped on lock. |
| Seams | Mobile: the static summary file *is* the mobile seam (copy a redacted version). Sync: copy SQLite + audit. Phone: drop-folder. |
| Best for | Fastest useful thing that is still honest about privacy, and a production-quality spike for S. |

### C. Hybrid: Node-RED collectors + thin custom board UI
**How it works:** Node-RED (Windows service, `127.0.0.1` binding, admin auth on) owns polling, file watching and the draft queue as visual flows. Collectors write to SQLite. A small custom web UI (Svelte/HTMX, served by Node-RED's static folder or a tiny separate server) reads SQLite and gives the real triage experience: ranked list, j/k, command palette, approve. Approve calls a Node-RED HTTP-in endpoint that executes the drafted CW/Graph call and appends to the audit log.

| Aspect | Detail |
|---|---|
| Integrations | Graph/Datto/CW via HTTP request nodes and function nodes; node-red-contrib packages exist for SQLite and file watching. |
| Offline/privacy | One Node runtime. Node-RED doesn't persist message payloads by default (better than n8n here), but debug sidebar and context stores can, so disable those in production. Palette manager reaches npm, so disable it after setup. |
| Audit | Function node writes the hash chain; same caveat as A on platform-level tamper. |
| Effort | 3-4 weeks to morning screen with a good UI. |
| Risks | Flows are JSON and diff poorly in git; logic splits across flows and UI code; npm supply chain (`node-red-contrib-*` quality varies). Two mental models to maintain. |
| Seams | Good: HTTP-in endpoints are natural seams for phone events and a mobile view. |
| Best for | If you want to keep tweaking automations visually without recompiling, and are fine owning a Node runtime. |

### D. PowerShell Universal (PSU) app
**How it works:** PSU on your PC hosts scheduled scripts (collectors), a REST API (approve/log call) and an "App" (dashboard built in PowerShell components) in one service. Same PS modules as B. Gives you interactivity B lacks, without writing a front end.

| Aspect | Detail |
|---|---|
| Integrations | Same as B. |
| Offline/privacy | One service on localhost; check what it phones home for licensing. Job output history stores pipeline output, so never `Write-Output` bodies. |
| Audit | Your PS hash chain plus PSU's own job logs. |
| Effort | 2-3 weeks. |
| Cost/risks | ~US$490/yr Business Server; Developer Edition can't be used for production. Closed product, vendor change already happened (Ironman → Devolutions). UI is serviceable but not a bespoke triage flow. |
| Seams | REST API is a natural seam. |
| Best for | If B's lack of buttons annoys you and you don't want to write any front end. |

### Comparison of alternatives

| | A n8n+Grafana | B PS + static | C Node-RED hybrid | D PSU |
|---|---|---|---|---|
| Time to morning screen | Days | 1-2 wk | 3-4 wk | 2-3 wk |
| Listening ports | 2+ | 0 | 1-2 | 1 |
| Body-on-disk risk | High (exec logs) | Low | Medium | Medium |
| Real hash-chained audit | Weak | OK | Weak-OK | OK |
| One-click approve | Clunky | No (CLI) | Yes | Yes |
| Keyboard-first triage UI | No | Partial | Yes | Partial |
| Cost | Free | Free | Free | ~$490/yr |
| Uses your skills | Medium | High | Medium | High |
| Throwaway or keeper | Throwaway | Keeper as fallback/L2 mode | Keeper-ish | Keeper (vendor-locked) |

---

## S. Recommended: fully self-built single binary

Implements everything in SPEC-V1 (all 12 capability-map modules) as one Windows exe with an embedded UI, running as a per-user background process plus tray icon (or a Windows Service for headless collectors).

### S.1 Shape
```
           ┌──────────────── board.exe ────────────────┐
M365 Graph →│ collector-mail ┐                           │
Datto API  →│ collector-datto├→ event bus → classifier → store (SQLite, enc)
CW API     →│ collector-cw   ┤        ↘ audit-log (hash chain, enc, anchored)
Call XML   →│ collector-calls┘                           │
Syncthing dir                automation-queue ← rules (YAML, git, signed)
            │ reporting → static HTML/PDF export          │
            │ widgets fetcher (allowlist, off)            │
            │ UI: native window (WebView2) – no port      │
            │     or 127.0.0.1 + per-launch token         │
            └────────────────────────────────────────────┘
```
Data flow: collectors emit `Event{source, client, kind, urgencyHint, ref, at}` (never bodies) → classifier applies YAML rules, dedupes/correlates (same device/ticket/thread), produces score + human reason → store → UI reads store. Approvals go UI → automation-queue → re-check rule hash → write to CW/Graph → audit entry with request hash and response id.

### S.2 Stack choice (kept open, with a lean)

| | .NET 10 (C#) | Go | Rust |
|---|---|---|---|
| Graph/auth | First-party Graph SDK + MSAL | Graph SDK exists, MSAL-go less mature | Raw REST + `oauth2` crate |
| DPAPI / Credential Manager | Built in (`ProtectedData`) | via `golang.org/x/sys/windows` or lib | `windows` crate |
| Windows Service | `Microsoft.Extensions.Hosting.WindowsServices` | `x/sys/windows/svc` | `windows-service` crate |
| Native window | WebView2 via WinForms/WPF, or Photino | Wails v3 (released) | Tauri 2 |
| SQLite + encryption | `Microsoft.Data.Sqlite`; SQLCipher bundle packaging needs verification | `modernc` (no cgo, no SQLCipher) or cgo SQLCipher | `rusqlite` + `bundled-sqlcipher` (smoothest) |
| Single file | `PublishSingleFile` + self-contained (~70-100 MB) | ~15-30 MB, trivial | ~10-20 MB |
| Speed of you + Claude Code building it | High | High | Medium (borrow checker cost) |
| Future Linux appliance | Works | Works best | Works |

**Lean: .NET 10** for a Windows-only tool (first-party Graph/MSAL/DPAPI/service hosting cuts the most risk). **Go + Wails v3** is equally valid if you value a tiny binary and an easy later move to a Linux mini-PC appliance. Rust only if SQLCipher-in-process matters most. Decide after a 1-day spike that does Graph read + DPAPI + encrypted SQLite in each of the top two.

**Encryption option to keep open:** instead of whole-DB SQLCipher, use plain SQLite + **column-level AES-GCM** on sensitive fields (subject, phone numbers, notes) with a DPAPI-wrapped key, on top of BitLocker. Removes the SQLCipher packaging risk; leaks only non-sensitive metadata structure. Choose per stack spike.

### S.3 Modules and how each is implemented

| Module | Implementation notes |
|---|---|
| core-store | SQLite WAL; migrations embedded; tables: clients, events, threads, scores, drafts, approvals, calls, reports, settings. Key in DPAPI (user scope), optional TPM-backed via CNG; Argon2id passphrase fallback for recovery. |
| audit-log | Separate DB/file. Entry = {seq, ts, user, action, target ref, payload hash, prev hash, HMAC}. Verify on start. Weekly anchor: latest hash printed to a file on USB and/or emailed to yourself (pointer only). `board audit verify` CLI. |
| collector-mail | Graph app-only, RBAC-scoped to collector mailbox, delta query per folder every 1-2 min. Store ids + metadata; body fetched in memory on open, shown with "not stored" badge. IMAP-OAuth and .eml-folder adapters behind same interface for L2 mode. |
| collector-datto | OAuth token cache (100 h), poll open alerts + device deltas every 2-5 min, budget well under 600/min, honour 429. |
| collector-cw | Read-only API member, conditions-based queries for open tickets on chosen boards, time entries, agreements; ETag/lastUpdated filters; exponential backoff. Cloud/on-prem by config. |
| collector-calls | Global hotkey → mini window: number/client autocomplete, timer, outcome, billable → draft CW time entry. Watch Syncthing folder for SMS B&R XML, match numbers to client YAML. Carrier CSV import monthly → "unlogged calls" list. |
| classifier | YAML rules (match on source, sender domain, Datto alert type/category, CW status/priority, age, keywords in subject) → score + reason string. Correlation keys: device hostname, ticket #, thread id. Rule replay against labelled corpus is a CLI and a UI tab. Optional local summariser later (Ollama/llama.cpp), summaries only, no tools. |
| board-ui | Embedded SPA (Svelte or HTMX). Views: ranked list (default), timeline, tile grid, client vault, queue. Keyboard-first, command palette, WCAG 2.2 AA, red/amber with icons + text. |
| automation-queue | Runbooks in YAML ("if X then draft Y"). Draft = full request preview + diff. Approval binds draft id + rule hash + request hash; edited rule invalidates pending drafts. Tier (c) autonomous is per-rule opt-in, logged identically. |
| reporting | Per-client monthly: tickets, alerts by type, patch status (Datto), calls/hours, incidents. Templates → static HTML (no external assets) → PDF via headless WebView2/Edge print. Onboarding checklist generator from YAML template. |
| widgets | One fetcher, host allowlist, no client data, off by default, each call audited. |
| extension-seams | Versioned internal interfaces only: `SummaryExporter` (redacted static file for phone), `Replicator` (encrypted backup to your own target), `PhoneEventSink` (local endpoint for future companion/SIP). All disabled, listed in the exposure-budget screen. |

### S.4 Security posture
- No inbound: native window mode has no port; browser mode binds 127.0.0.1 with a per-launch random token + Origin check (blocks other local apps and DNS-rebinding).
- Outbound allowlist enforced in-app (HTTP client refuses non-allowlisted hosts) and verified by a Windows Firewall rule + one capture day.
- Startup checks: BitLocker on, audit chain valid, clock sane.
- Lock hotkey: drops keys and in-memory bodies.
- Code signing for the exe (self-signed cert in your user store is enough for solo use; real cert if you ever distribute).
- Backups: encrypted export of store + audit to an offline target; quarterly restore test.
- Threat-model the UI against prompt-injection only if a local model is added (email text is data, model gets no tools).

### S.5 Build phases (each ends in something you use)

| Phase | Weeks (part-time) | Delivers | Exit check |
|---|---|---|---|
| 0 Spikes | 1 | Stack spike (.NET vs Go), Graph RBAC on collector mailbox, CW/Datto read-only access check, SQLCipher-or-column-crypto decision | Each works on your tenant |
| 1 Core | 2 | core-store, audit-log, config loader, CLI | `audit verify` property tests pass |
| 2 Mail + rules + list | 2-3 | collector-mail, classifier, ranked list UI | **First morning screen**; ≥80% on corpus replay |
| 3 Calls | 1-2 | Hotkey logger, XML import, carrier CSV | Call logged in ≤10s |
| 4 Datto + CW | 2-3 | Both collectors, correlation | Same device/ticket collapses to one item |
| 5 Queue | 2 | Draft runbooks, approvals, replay tab | No write without approval entry |
| 6 Reports | 1-2 | Monthly report + onboarding | Report drafts with zero manual data entry |
| 7 Hardening | 1 | Widgets, seams, capture day, body-on-disk scan, signing | All SPEC-V1 success criteria green |

Total ~12-16 weeks part-time. Phase 2 is where it starts paying for itself.

### S.6 Risks and mitigations
| Risk | Mitigation |
|---|---|
| Classification under 80% | Corpus + replay from day one; B spike measures it before S is built |
| CW API access blocked (cloud vs on-prem, clientId) | Per-client mail-only mode keeps board useful |
| Scope creep (it's your product) | Capability map order is fixed; anything new goes to V2 list |
| Single-person bus factor / maintenance | Config-as-code, tests, ADRs; small module count |
| Encryption library packaging | Column-level crypto fallback |

## 4. Suggested path (not locked)
1. Weeks 1-2: build **B** minimally (Graph + rules + static ranked list) on real mail to measure classification and the morning-screen value. Label the corpus while you're at it.
2. If B already gives 80% of the value and you're happy with CLI approvals, stop there and add calls/reports in PowerShell.
3. Otherwise build **S**, porting B's YAML rules and corpus unchanged; B remains as the L2 "mail/file only" fallback and test harness.
A is the alternative spike if you'd rather click than script; avoid it as a keeper.

## 5. Open questions (still open, carried from SPEC-V1 plus new)
1. .NET 10 vs Go vs Rust (decide after phase-0 spike).
2. SQLCipher whole-DB vs column-level AES-GCM.
3. Graph app-only (RBAC-scoped) vs IMAP OAuth. Lean Graph.
4. ConnectWise cloud or on-prem; read-only API member; clientId registered?
5. Datto View-only API user possible?
6. Which clients need strict tier / mail-only (contract review)?
7. Samsung SMS B&R + Syncthing schedule reliability on your One UI version.
8. Native window (no port) vs localhost browser UI.
9. Do you want to spike B first, or go straight to S?
10. Appetite for a later local summariser (Ollama), yes/no.
