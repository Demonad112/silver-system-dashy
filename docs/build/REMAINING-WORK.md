# Remaining work and suggested improvements (as of 2026-12-09)

State: B00-B06d, B05 and chores C01-C04 merged on `main`; B06c ([#19](https://github.com/Demonad112/silver-system-dashy/pull/19)) merged via #24, B06d via #27. The board runs on demo data and on live mail (`StoreBoardDataSource`). Calls, Datto and ConnectWise collectors, the automation queue, reporting, widgets, seams and release hardening are not started.

## Priority order

| # | Item | Why it matters | Size | Status |
|---|---|---|---|---|
| 1 | Fix the failed Dependabot PR #20 (FsCheck 3 compile break) | Mainline dependency gate (BUILD-PLAN 8.6) | XS | **Done in C01** (D114) |
| 2 | Merge #19 (B06c review hardening) | Single-use launch code: the session token no longer sits on the Edge command line or in history. Bounds the audit de-dup set | XS (INDEX row rebase) | **Done** (via #24) |
| 3 | Dependabot triage | Merge #21 (TestHost 10.0.16). Hold #22 (System.Management 11.x is the .NET 11 train; D116). Add `ignore` for semver-major on runtime-aligned `System.*`/`Microsoft.*` and `groups` so test tooling lands as one PR | S | **Done in C02** (D117, D118). #21 closed as superseded by the grouped #29; its red e2e keyboard test was a test race, fixed in C04 (D127) |
| 4 | Persist snoozes and notes (INBOX) | New migration in the B01 range; notes encrypted like subjects. Today a restart loses all snoozes and notes | M | **Done in B06d** (D120, D121) |
| 5 | Align `board-cli audit verify` with the runtime's Credential Manager keys (INBOX, B14) | The CLI reads DPAPI key files while the app keeps audit keys in Credential Manager, so the real log can't be verified from the CLI | S | **Done in B06d** (D122) |
| 6 | "Unmatched mail" count on the board (INBOX) | Mail from a domain missing in client YAML is stored but never shown | S | **Done in B06d** (D123) |
| 6a | C03 ops hygiene ([#28](https://github.com/Demonad112/silver-system-dashy/pull/28)) | Central package versions (`Directory.Packages.props`), key backup/restore runbook, cmdkey UTF-16 fix in the M365 runbook | S | **Done in C03** (D124-D126) |
| 6b | C04 e2e keyboard race ([#30](https://github.com/Demonad112/silver-system-dashy/pull/30)) | `Keyboard_reaches_every_view...` timed out when the navigation committed before the waiter was armed; red CI on #21 and #28 | XS | **Done in C04** (D127) |
| 7 | B07 Calls collector + quick-log | Spec criterion: call logged in <= 10 s; B11 needs it. Decisions from D130, migrations in the 0300 range | M | Next |
| 8 | B08 Datto + B09 ConnectWise collectors (GET-only, fixtures) | Without them the board ranks on mail only | M + M | Open |
| 9 | B10 Automation queue (draft-only, approvals bound to `rule_hash`) | Deps merged; startable now | L | Open |
| 10 | B11 Reporting + onboarding | Needs B07; richer with B08/B09 | L | Open |
| 11 | B12 Widgets (off by default), B13 Extension seams (contracts only) | Startable now | S + S | Open |
| 12 | B14 Hardening + release | netcheck, body scan, backup/restore, `release.yml` + SBOM, `docs/ACCEPTANCE-MATRIX.md`; V1 gate | M | Open |

Lanes (max 2): items 4-6 as one small batch, then B07 + B08, then B09 + B10, then B11 + B12/B13, then B14 solo.

## Addy-side (non-blocking, `docs/ADDY-ACTIONS.md`)
- A-002 make the repo private (it holds the security design of your tooling).
- A-003 branch protection with `ci` required, squash only, auto-delete branches.
- A-004 run the demo on your PC; A-005 connect the M365 collector mailbox.
- A-001 upload the missing build-kit prompts.

## Suggested improvements (beyond BUILD-PLAN)
| Improvement | Problem today | Proposal |
|---|---|---|
| Window lifecycle | Closing the Edge app window leaves Kestrel running | Watch the Edge process, or a tray icon with Quit |
| Live audit badge | Shows the verify count from startup | Re-verify on a timer or update on each append |
| Graph auth | 6-month client secret means a rotation outage | Certificate (client assertion) auth |
| `.eml` body view | Returns raw MIME | Extract text/plain |
| Coverage gate | Floor is 0% and CI only uploads Cobertura | Measure, ratchet `CONSTRAINTS.md` up, enforce in CI |
| Property tests | Tamper tests draw fixed samples (no shrinking) | FsCheck 3 supports async properties: convert to `[Property]` |
| Ops | Manual start, no backups | Run at logon / as service; scheduled encrypted backup (pull forward from B14 once live mail is on) |
