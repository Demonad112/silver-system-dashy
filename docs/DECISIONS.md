# Decisions

Format: id, date, batch, choice, reason, revisit trigger.

## Seeded defaults (BUILD-PLAN section 7)

| ID | Date | Batch | Choice | Reason | Revisit when |
|---|---|---|---|---|---|
| D1 | 2026-12-09 | B00 | .NET 10 | Plan section 1 | Never unless SQLCipher or WebView2 blocks |
| D2 | 2026-12-09 | B00 | Graph app-only + RBAC; `.eml` folder fallback; IMAP seam | Plan default | Tenant policy blocks app registration |
| D3 | 2026-12-09 | B00 | CW cloud and on-prem via configurable base URL; `doctor cw` decides | Plan default | Week-one access check |
| D4 | 2026-12-09 | B00 | `bundle_e_sqlcipher`; fallback field-level AES-GCM + BitLocker | Plan default | Package fails on runner |
| D5 | 2026-12-09 | B00 | Assume Datto view-only user; GET-only client enforced in code | Plan default | Addy cannot create user |
| D6 | 2026-12-09 | B00 | BitLocker check warns + audits, no hard-fail | Plan default | Addy wants hard-fail |
| D7 | 2026-12-09 | B00 | Privacy tiers `strict|standard|mailonly`; default `standard` | Plan default | Addy classifies clients |
| D8 | 2026-12-09 | B00 | No CW writes or mail send in V1; approvals export draft files | Plan default | V2 review |
| D9 | 2026-12-09 | B00 | Phone numbers: hash + last-4 hint | Plan default | Never |
| D10 | 2026-12-09 | B00 | Synthetic corpus generator; real scrubbed mail in git-ignored `testdata/corpus-real/` | Plan default | Addy supplies 2 weeks |
| D11 | 2026-12-09 | B00 | Samsung export via watched folder | Plan default | One UI test |
| D12 | 2026-12-09 | B00 | WebView2 window + `--browser` fallback | Plan default | WebView2 runtime missing |

## B00 decisions

| ID | Date | Batch | Choice | Reason | Revisit when |
|---|---|---|---|---|---|
| D13 | 2026-12-09 | B00 | Build kit upload was incomplete (missing handoff-template.md, pr-template.md, prompts/BNN-*.md; seed/ had only SPEC-V1.md and sibling docs). B00 wrote minimal `docs/build/handoff-template.md` and `.github/pull_request_template.md` (copied to `docs/build/pr-template.md`). SPEC-V1.md placed at `docs/seed/spec/SPEC-V1.md`; other seed docs in `docs/seed/`. | Do not block; see ADDY-ACTIONS A-001 | Addy supplies the originals |
| D14 | 2026-12-09 | B00 | Classic `Board.sln` (hand-written) rather than `.slnx`; CI uses `windows-latest` with `global.json` SDK 10.0.100 rollForward latestFeature | Plan names `Board.sln` | SDK dislikes it |
| D15 | 2026-12-09 | B00 | Exe assembly name `board` so artifact is `board.exe` | Plan acceptance mentions `board.exe` | Never |
| D16 | 2026-12-09 | B00 | `.gitattributes` forces LF so `dotnet format` is stable on Windows runners | Avoid CRLF format failures | Never |
| D17 | 2026-12-09 | B00 | No .NET SDK in the build container (network blocked), so B00 code was authored without a local build; CI is the first compile | Environment limit | Container gets dotnet |
| D18 | 2026-12-09 | B00 | Repo is currently public (GitHub reports private=false) although plan expects private; flagged in ADDY-ACTIONS A-002 | Not changed without owner approval | Addy decides |
| D19 | 2026-12-09 | B01 | Migration file naming `NNNN_b01_<slug>.sql` (`0001_b01_init.sql`), per plan section 6 `NNNN_<batch>_<slug>`; embedded into Board.Store from `migrations/0*.sql`, checksum = SHA-256 of LF-normalised text | Card says `0001_init.sql`; section 6 wins for the batch tag | Never |
| D20 | 2026-12-09 | B01 | SQLCipher via `SQLitePCLRaw.bundle_e_sqlcipher` with raw hex key (`PRAGMA key = "x'..'"`, no KDF); open fails closed if `cipher_version` is empty. Subject additionally AES-256-GCM encrypted (HKDF sub-key, event id as AAD) so the D4 fallback layer is already present | Acceptance: subject stored as ciphertext column | Package fails on runner |
| D21 | 2026-12-09 | B01 | Key = 32 random bytes wrapped with DPAPI (CurrentUser, fixed entropy) in `%LOCALAPPDATA%\Board\store.key`; `IKeyProvider` is the seam for B04 | Plan key-handling default | B04 |
| D22 | 2026-12-09 | B01 | 75x30x500 benchmark is tagged `Category=Benchmark` but NOT excluded in CI: excluding a test category from CI reads as quarantine under CLAUDE.md hard rules | Safer reading of "never skip/quarantine" | If it flakes on runners: optimise query/index, do not loosen the 200 ms bar |
| D23 | 2026-12-09 | B01 | Client YAML schema: id, name, tier, mode, vip, domains, vip_senders, device_aliases, datto_site, cw_company, keywords. Unknown fields rejected; secret-looking values (JWT, private key, known token prefixes, URL creds, 32+ char opaque strings) rejected; real `config/clients/*.yaml` git-ignored, only `_example.yaml` committed | Plan acceptance | Never |
| D24 | 2026-12-09 | B01 | Event model follows SPEC s4 (`Source, Client, Kind, UrgencyHint, Ref Pointer, At`) plus Id, DeviceKey, Subject, SenderHash; `Pointer.EventId(source)` gives deterministic ids so re-ingest is idempotent | Spec struct + correlation needs (B03) | B03 |
| D25 | 2026-12-09 | B01 | Ranked inputs read an hourly `event_rollup` table kept in sync by `EventRepository.UpsertAsync` (old and new bucket recomputed) with raw-event edges for unaligned windows; `RebuildRollupAsync` for bulk loads. Plain scan took 927 ms vs the 200 ms bar | Bar is fixed, query was optimised not loosened | If events gain delete paths: recompute buckets there too |
| D26 | 2026-12-09 | B03 | Rule model: ordered YAML rules, each `when` (all set conditions must hold) + integer `score` + static human `reason`; score is the clamped 0..100 sum; levels Red>=70, Amber>=40, Info>=10, else Noise (thresholds in `rules/default/00-thresholds.yaml`). No per-rule floors; negative scores suppress noise. Regexes are case-insensitive `NonBacktracking` (linear time, no lookarounds). Unknown YAML fields, duplicate ids, bad regexes and empty `when` fail loading | Simple, explainable, ReDoS-safe | Rules need floors/ceilings |
| D27 | 2026-12-09 | B03 | `rule_hash` = SHA-256 of canonical JSON of parsed thresholds + rules in evaluation order (files by ordinal name). Comments, whitespace and key order never change it; any score, reason, pattern or order change does | Plan: stable hash; B10 binds approvals to it | Never |
| D28 | 2026-12-09 | B03 | Corpus generator labels events from the scenario that produced them, never from running rules. Includes deliberately ambiguous scenarios (unknowable red, renewal wording, vague VIP mail) so misses are real. Own SplitMix64 PRNG so output is byte-identical across platforms; a test regenerates and diffs the committed corpus | Honest >= 80% bar | Never |
| D29 | 2026-12-09 | B03 | Replay bar read from `CONSTRAINTS.md` by `ConstraintsReader`, with a hard floor of 0.80 even if the file were edited down; CLI exits 1 below the bar or if any red lacks a rule id/reason. No `--min-accuracy` flag | CLAUDE.md: never lower a threshold | Never |
| D30 | 2026-12-09 | B03 | Aging uses `asOf - event.At`; replay supplies per-event `ageHours` from the corpus. Device correlation key is `Event.DeviceKey` else a client device alias named in the subject; events with no client or device are never merged. Default window 2 h, chained by gap to the previous event | Plan: correlate by client+device+time window | Real data shows other keys needed |
| D31 | 2026-12-09 | B03 | Classification audit hook is `IClassificationObserver` (optional ctor arg of `RuleEngine`); B02's audit log merged in parallel; wiring it is left to B04's composition root so nothing is wired here. No B03 migration was needed (range 0100-0149 unused); classifications are not persisted yet | B02 parallel; avoid cross-batch coupling | When B04/B06 wire DI and persistence |
| D32 | 2026-12-09 | B03 | CLI project is `src/Board.Cli` (assembly `board-cli`); `Board.App` stays the host. `tools/CorpusGen` is an exe referenced by the test project so the corpus drift test can call the generator | Plan file list | B04 composition root |

## B02 decisions

IDs D40+ are reserved for B02 so parallel B03 additions (D26-D39) never collide.

| ID | Date | Batch | Choice | Reason | Revisit when |
|---|---|---|---|---|---|
| D40 | 2026-12-09 | B02 | Chain entry hash = HMAC-SHA256 over a length-prefixed canonical encoding of (index, at, user_id, action, subject, detail, prev_hash). Genesis `prev_hash` = 64 zeros. HMAC key and audit DB key are two separate `IKeyProvider`s; opening with identical keys throws | Plan: HMAC key separate from DB key | Never |
| D41 | 2026-12-09 | B02 | Tail truncation is caught by a single-row `audit_head` (count, last_hash, HMAC `head_mac`) updated in the same `BEGIN IMMEDIATE` transaction as each append. Wholesale rollback to an older consistent file is only caught by an exported anchor (`audit verify --anchor`) | A chain alone cannot prove its own length | Never |
| D42 | 2026-12-09 | B02 | `audit.db` is a separate SQLCipher file, own migrations under `migrations/audit/` (0050-0099 range), embedded by `Board.Audit` (not `Board.Store`). Reuses `StoreConnectionFactory` and `Migrator` from `Board.Store` | Plan s6: audit has its own folder | Never |
| D43 | 2026-12-09 | B02 | DB triggers reject UPDATE/DELETE on `audit_entry` as defence in depth; they are not the security boundary (an attacker with the DB key can drop them), the HMAC chain is | Cheap guard against accidental edits | Never |
| D44 | 2026-12-09 | B02 | Fail closed: `AppendAsync` wraps every failure in `AuditWriteException`. `AppendViewAsync` (UI reads only) queues in memory (limit 1000, FIFO order preserved) and throws when the queue is full; queued records are lost if the process dies, accepted for reads only | Plan acceptance | Addy wants durable queue |
| D45 | 2026-12-09 | B02 | `detail` capped at 512 chars and `AuditRecord` has no body/content member (reflection test); callers log ids and counts only | Hard rule: no message bodies | Never |
| D46 | 2026-12-09 | B02 | CLI: `audit verify [--db] [--anchor file]`, `audit anchor --out file [--db]`; exit 0 ok, 1 failed chain, 2 usage/error. Logic lives in `Board.Audit.AuditCommands`; `src/Board.Cli` (assembly `board-cli`, same name B03 uses) only dispatches. Default keys: DPAPI files `audit.key` and `audit-hmac.key` next to `audit.db` in `%LOCALAPPDATA%\Board` | B03 builds the same project in parallel; kept B02's part to a dispatch line | B03 merge |
| D47 | 2026-12-09 | B02 | FsCheck.Xunit 2.16.6 (BSD-2) added for tests. Its `[Property]` cannot await, so cases are drawn with `Gen.Sample` and asserted in async facts (25 cases per tamper class) | xunit 2 + async SQLite | FsCheck 3 stable |
| D48 | 2026-12-09 | B02 | Local .NET 10 SDK is now available in the build container via `apt install dotnet-sdk-10.0` (10.0.115, satisfies `rollForward latestFeature`), superseding D17 for later batches | dot.net and builds.dotnet.microsoft.com are blocked; Ubuntu archive is not | Container image changes |

## B06 decisions

IDs D60-D79 are reserved for B06 so parallel B04 additions never collide.

| ID | Date | Batch | Choice | Reason | Revisit when |
|---|---|---|---|---|---|
| D60 | 2026-12-09 | B06 | B06 split: **B06a** = `Board.Web` (views, palette, snooze, notes, lock, audit badge, exposure panel, CSP), `Board.Shell` (Kestrel loopback host, `--browser`), `dev/demo-data` seeder, unit/snapshot/perf tests. **B06b** = WebView2 window + Playwright/axe e2e with network log | Plan s5: split L batches; WebView2 needs a Windows-only TFM and Playwright needs browsers on the runner, both better isolated | Never |
| D61 | 2026-12-09 | B06 | Server-rendered HTML from a small C# writer (`Rendering/Html`, encodes `& < > " '` on every dynamic value) plus one embedded `app.js`, instead of Razor + HTMX | Zero new runtime dependencies, no inline script/style so CSP stays `script-src 'self'` with no nonces, snapshots stay stable; HTMX can be vendored later if partial swaps are needed | Views need partial page updates |
| D62 | 2026-12-09 | B06 | Ranking: threads (B03 correlator) whose last event is inside a 24 h window; client level/score = top thread; order Level, Score, red count, amber count, VIP, latest, name. "Needs me" = Red/Amber; everything else is "Quiet" with its own reason ("Nothing needs you in the last 24 h" when empty). Reason = top thread's rule explanation + counts | Spec: every ranked client shows a reason; reasons come from rules only | Addy wants aging items older than 24 h to stay |
| D63 | 2026-12-09 | B06 | Snooze is per client, 1/4/24/72 h, reason required (3-200 chars). Snoozes and notes are in memory in B06 (no migration); audit records hold ids and lengths only, never the reason or note text | No B06 migration range in plan s6; audit detail must not carry free text | A later batch persists them (new migration) |
| D64 | 2026-12-09 | B06 | Lock = privacy lock: every view renders a lock page with no client data until Unlock. Locking never fails (audit failure tolerated, it only hides data); unlock is refused when the audit write fails. Panic key / cache clearing stays with B04 | Fail safe in the direction that hides data | B04 lock/unlock lands |
| D65 | 2026-12-09 | B06 | `BoardSecurityMiddleware`: strict CSP (`default-src 'none'`, self-only script/style/img/connect/form), nosniff, DENY framing, no-referrer, `no-store`; Host must be loopback (DNS-rebinding guard); every non-GET needs `Origin` equal to the server origin and no `Sec-Fetch-Site: cross-site`. B04's session token adds on top | Local web UI threat model | B04 merges |
| D66 | 2026-12-09 | B06 | `Board.Shell.ShellHost` builds the WebApplication (Kestrel on `IPAddress.Loopback`, random port) so the UI runs before B04. `Board.App/Program.cs` now delegates non-`--version` args to `ShellHost.RunAsync`. B04's composition root replaces the host build and adds the real data source; keep `AddBoardWeb`/`UseBoardWebSecurity`/`MapBoardWeb` | B04 runs in parallel; plan s6 says later PR adapts | B04 merges |
| D67 | 2026-12-09 | B06 | Demo mode: own deterministic generator (75 synthetic clients, 30 days, ~400 events/day + 3 correlated incidents/day, SplitMix64, seed 20261209) classified with the real `rules/default` and correlator; a real encrypted `AuditLog` in a temp folder with random in-memory keys, deleted on exit; exposure panel shows every path OFF. One `classify` audit entry per demo load (not one per synthetic event) | B03 corpus has 20 clients/14 days; acceptance needs 75x30. Real ingest audits per event via `IClassificationObserver` (B04/B05) | B05 wires real events |
| D68 | 2026-12-09 | B06 | Perf budget test runs the real pipeline on TestServer with 75x30 demo data and asserts first and warm render of `/` under 2 s; not excluded from CI (D22 reasoning) | Spec s8 | Flakes on runner: optimise, never loosen |
| D69 | 2026-12-09 | B06 | Test packages: `Verify.Xunit` 31.12.5 (MIT) for HTML snapshots, `Microsoft.AspNetCore.TestHost` 10.0.15 (MIT). No runtime packages added | Plan names Verify | Never |
| D70 | 2026-12-09 | B06 | Keyboard map: `j`/`k` move (focus the row link), `Enter` opens (native), `/` palette (`<dialog>`, filters a server-rendered list), `1`/`2`/`3` views, `l` lock; `a` stays reserved for B10. Keys are ignored while typing in a field | Plan keyboard map | B10 |
