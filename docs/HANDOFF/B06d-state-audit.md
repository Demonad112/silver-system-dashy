# B06d: State and audit batch

Branch `batch/B06d-state-audit`, PR [#27](https://github.com/Demonad112/silver-system-dashy/pull/27). Decisions D120-D123. Closes REMAINING-WORK items 4-6 and the three INBOX items they came from.

## Done

### a. Snoozes and notes persist (D120, D121)
- `migrations/0002_b01_snoozes_notes.sql`: `snoozes`, `notes`, `ix_notes_client_time`. Forward-only, B01 range.
- `Board.Store`: `FieldProtector` base (AES-256-GCM, HKDF info per field); `SubjectProtector` unchanged in behaviour, new `NoteProtector` (`board.note.v1`). `SnoozeRepository` (upsert/clear/active), `NoteRepository` (add/list newest first). Both on `BoardStore`.
- `Board.Web`: `ISnoozeStore` / `INoteStore` interfaces; in-memory `SnoozeStore` / `NoteStore` remain for demo and tests. Handlers still audit before applying (503, nothing written, on audit failure).
- `Board.Shell.PersistedBoardState`: store-backed implementations, registered in live mode only.
- Tests: `tests/Board.Store.Tests/SnoozeNoteTests.cs` (round-trip, restart survival, wrong key fails closed, no plaintext note or reason on disk in Latin-1 or UTF-16, row binding, domain separation); `tests/Board.Web.Tests/PersistedStateTests.cs` (HTTP round-trip across restart, nothing persisted when audit fails, live vs demo registrations).

### b. `board-cli audit` uses the runtime keys (D122)
- `Board.Platform.Hosting.RuntimeAuditCli` builds the CLI environment from the same `ISecretStore` and data directory as `BoardRuntime`; `ExistingSecretKeyProvider` reads only (throws `KeyUnavailableException`).
- `AuditCommands` refuses a missing database or key with exit 2 and the fix. DPAPI key-file path removed from the CLI.
- Tests: `tests/Board.Platform.Tests/AuditCliAlignmentTests.cs` (CLI verifies and anchors a log written by the runtime composition, detects tamper, never creates keys or the db).

### c. Unmatched mail (D123)
- `EventRepository.CountUnassignedAsync / ListUnassignedAsync / GetUnassignedAsync` (no decrypt on list).
- Board ranked view: "Unmatched mail (last 30 days): N" linked to `/unmatched`. List shows receive time + pointer only, audited. `/unmatched/{id}` shows the subject after a fail-closed audit entry.
- Demo: `DemoUnmatchedMailSource` (3 synthetic items).
- Tests: `UnassignedTests`, `UnmatchedMailTests` (+ 4 Verify snapshots), `StoreUnmatchedMailTests`, `LiveWiringTests` (2 unmatched in `testdata/mail`), e2e Views theory + loopback/CSP path list include `/unmatched` and `/unmatched/demo-unmatched-1` (axe).

## Verification (local, Linux)
- `dotnet build -warnaserror -c Release`: 0 warnings, 0 errors.
- Unit/integration: Core 7, Config 40, Rules 65, Audit 28, Mail 121, Web 119, Platform 98, Store 41: all pass.
- E2E (local chromium): 8 pass, 2 fail with 30 s timeouts (`Only_loopback_requests_and_no_csp_violations_during_a_session`, `Keyboard_reaches_every_view_client_palette_and_snooze`). Not yet diagnosed; see Open. CI (Windows) is the gate.
- `dotnet format --verify-no-changes`: not yet run.

## Open
1. Diagnose the e2e timeouts. Evidence so far: `Keyboard_reaches_every_view_client_palette_and_snooze` also failed in Windows CI on Dependabot #21 (head 3f39a0a, a TestHost-only bump) waiting for navigation to `/timeline`, and passed on #25, so it is likely a pre-existing flake on main, not B06d. Locally, an isolated rerun passed the loopback test and failed the keyboard test waiting for `main a.name`. Still check: do they fail on `main` locally too (env) or only here (the new `/unmatched` paths in the loopback test, or the count link changing tab order in the keyboard test)? Fix at the root cause; never relax the test.
2. Run `dotnet format Board.sln --verify-no-changes`.
3. Rebase on origin/main after C02 (#25) merges; conflicts in DECISIONS/INDEX/REMAINING-WORK: keep both.
4. Mark PR ready, squash-merge when `ci` is green; update the INDEX row to MERGED with the PR link.
