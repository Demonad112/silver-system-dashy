# Handoff: B06-board-ui

- **Batch:** B06 Board UI v1 (B06a + B06b)
- **PR:** B06a https://github.com/Demonad112/silver-system-dashy/pull/14, B06b https://github.com/Demonad112/silver-system-dashy/pull/16
- **Merged commit:** squash of the B06a PR
- **Date:** 2026-12-09

## How to run (first usable morning screen, demo data)
Windows 11 with the .NET 10 SDK, from the repo root:

1. `git pull` on `main`.
2. `dotnet run --project src/Board.App -- --demo-data`
3. The console prints `Offline MSP Attention Board listening on http://127.0.0.1:<port>/` and opens the board in its own window (Edge app mode, D92). Add `--browser` to use your default browser instead. It also prints a `Reopen link (works once)`: paste it into a browser to get back in after closing the window; after that, restart the app (D95). Stop with Ctrl+C in the console (closing the window leaves the server running).

Options: `--port 5077` fixes the port, `--no-open` only prints the URL (open it yourself), `--rules <dir>` points at another rules folder, `--data-dir <dir>` uses a scratch data folder instead of `%LOCALAPPDATA%\Board` (B04). Without `--demo-data` the board shows your configured clients (`config/clients/*.yaml`) with no events until collectors land (B05).

Demo data is synthetic (75 invented clients, 30 days, about 12,000 pointer events), regenerated at each start so the last 24 h look current. Views, snoozes, notes, lock and unlock are written to the real audit log in the data folder (one `classify` entry per demo load).

Keys: `j`/`k` move, `Enter` open, `/` go to (client or view), `1` ranked, `2` timeline, `3` tiles, `l` lock. `a` is reserved for approvals (B10). The Lock button (or `l`) hides all client data; Unlock brings it back.

## What shipped (B06a)
- `src/Board.Web`: views Ranked (default, "Needs me today", Snoozed, Quiet), Timeline (24 h, quiet items toggle), Tiles, Client vault (30-day read-only timeline, notes, snooze form); command palette; snooze with required reason; privacy lock; audit status badge; network exposure panel; `BoardSecurityMiddleware` (strict CSP, loopback Host, same-origin POST); embedded `app.css` / `app.js`. Every view audited (`view`), every action audited before it is applied (`snooze`, `unsnooze`, `note.add`, `lock`, `unlock`).
- `src/Board.Shell`: `ShellOptions` (UI flags), `BoardUi` (composition on B04's `LocalHost`: data source, `IBoardLock` over `SessionLock`, cache clearing on lock, exposure panel over `ExposureBudget`, browser open), `ConfiguredClientsSource`.
- `src/Board.App/Program.cs`: UI flag parse, `AddBoardUi`, `BoardUi.StartAsync`, browser open after `--check`.
- `src/Board.Platform/Hosting/LocalHost.cs`: optional `LockedHandler` (D91) + test.
- `dev/demo-data/Board.DemoData`: deterministic 75x30 generator, `DemoBoardDataSource` (real rules + correlator), `RulesLocator`.
- `tests/Board.Web.Tests` (94 tests): ranking, state validation, endpoint flows (snooze, notes, lock, audit fail-closed), CSP/no inline markup/no external URLs/referrer policy, Host and Origin refusal, colour-not-alone badges, labels/h1/lang, HTML encoding, Verify snapshots of every view, 75x30 perf budget, full composition on B04's host (token, lock page, assets while locked, audit actions), demo determinism.

## What shipped (B06b)
- `Board.Shell.AppWindow`: Edge app-mode window with its own profile under the data folder (`<data>\window`), quiet flags, loopback-only URL check; default-browser fallback. `Program.cs` opens it unless `--no-open`.
- `tests/e2e` (8 tests, real Chromium): axe zero serious/critical on ranked, timeline, tiles, client and lock pages; keyboard flows (views, `j`/`k`/`Enter`, palette, snooze, notes); lock/unlock; reduced motion; network log proves only `127.0.0.1:<port>` requests and no CSP errors.
- CI: one step installs Playwright Chromium before tests.

## Public surface for later batches
- `services.AddBoardWeb(o => ...)`, `app.UseBoardWebSecurity()`, `app.MapBoardWeb()`.
- `services.AddBoardUi(options, runtime)` + `BoardUi.StartAsync(provider, options, ct)` in the composition root. Swap `ConfiguredClientsSource` for a store-backed `IBoardDataSource` (B05) and call `BoardDataCache.InvalidateAsync` after ingest.
- `Ranker.Rank(...)` / `Ranker.Timeline(...)` are pure and reusable (B10 queue, B11 reports).
- Keyboard key `a` reserved for B10.

## Decisions made
D80-D94 in `docs/DECISIONS.md`.

## Deviations from plan
- Razor + HTMX replaced by a C# HTML writer + one small script (D81).
- Work split into B06a/B06b (D80).
- Board window is Edge app mode rather than an embedded WebView2 control (D92).
- Snoozes/notes in memory, no migration (D83).
- One additive hook in B04's `LocalHost` (D91).

## Known gaps / follow-ups
- The window is a separate Edge process: closing it does not stop the server (Ctrl+C does). The token is in the launch URL on the Edge command line (visible to the same Windows user only).
- The e2e network log covers page traffic. Edge's own background traffic is reduced by flags, not proven absent; the spec's network-capture test day (B14) covers it.
- B05 wiring items are in `docs/HANDOFF/INBOX.md`.
- The audit badge shows the verify result from startup (entry count at that time), not a live count.

## Addy actions added
A-004 (non-blocking): run the demo once on your PC and confirm the board window opens.

## How to verify
`dotnet test tests/Board.Web.Tests` and `dotnet test tests/e2e` (all green; e2e needs Playwright Chromium: `pwsh tests/e2e/bin/Debug/net10.0/playwright.ps1 install chromium` once, or `BOARD_E2E_CHROMIUM=<chrome path>`). The perf test prints load and render times with `--logger "console;verbosity=detailed"`.
