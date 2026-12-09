# Handoff: B06-board-ui

- **Batch:** B06 Board UI v1 (this PR is **B06a**; B06b follows in the same thread)
- **PR:** B06a https://github.com/Demonad112/silver-system-dashy/pull/14
- **Merged commit:** squash of the B06a PR
- **Date:** 2026-12-09

## How to run (first usable morning screen, demo data)
Windows 11 with the .NET 10 SDK, from the repo root:

1. `git pull` on `main`.
2. `dotnet run --project src/Board.App -- --demo-data --browser`
3. The console prints `Board (demo data) at http://127.0.0.1:<port>/` and opens your default browser there. Stop with Ctrl+C.

Options: `--port 5077` fixes the port, `--no-open` only prints the URL, `--rules <dir>` points at another rules folder. Without `--demo-data` the app exits with "No live data source yet" (real data arrives with B05). Without `--browser` it also opens the browser for now (WebView2 window is B06b).

From a published exe: `board.exe --demo-data --browser` (copy the `rules\default` folder next to `board.exe`, or pass `--rules`).

Demo data is synthetic (75 invented clients, 30 days, about 12,000 pointer events), regenerated at each start so the last 24 h always look current. The audit log in demo mode is a real encrypted, hash-chained log in a temp folder with throwaway keys; it is deleted on exit.

Keys: `j`/`k` move, `Enter` open, `/` go to (client or view), `1` ranked, `2` timeline, `3` tiles, `l` lock. `a` is reserved for approvals (B10).

## What shipped (B06a)
- `src/Board.Web`: views Ranked (default, "Needs me today", Snoozed, Quiet), Timeline (24 h, quiet items toggle), Tiles, Client vault (30-day read-only timeline, notes, snooze form); command palette; snooze with required reason; privacy lock; audit status badge; network exposure panel; `BoardSecurityMiddleware` (strict CSP, loopback Host, same-origin POST); embedded `app.css` / `app.js`. Every view audited (`view`), every action audited before it is applied (`snooze`, `unsnooze`, `note.add`, `lock`, `unlock`).
- `src/Board.Shell`: `ShellOptions`, `ShellHost` (Kestrel on 127.0.0.1 only, random port, opens browser).
- `src/Board.App/Program.cs`: delegates to `ShellHost.RunAsync`; `--version` unchanged.
- `dev/demo-data/Board.DemoData`: deterministic 75x30 generator, `DemoBoardDataSource` (real rules + correlator), `DemoAudit`, `DemoExposureBudget`, `RulesLocator`.
- `tests/Board.Web.Tests` (95 tests): ranking, state validation, endpoint flows (snooze, notes, lock, audit fail-closed), CSP/no inline markup/no external URLs, Host and Origin refusal, colour-not-alone badges, labels/h1/lang, HTML encoding, Verify snapshots of every view, 75x30 perf budget, loopback bind, demo determinism.

## Public surface for later batches
- `services.AddBoardWeb(o => ...)`, `app.UseBoardWebSecurity()`, `app.MapBoardWeb()`.
- Host must register `IAuditLog`, `IBoardDataSource`, `IExposureBudgetSource`. `BoardDataCache.InvalidateAsync` after ingest.
- `Ranker.Rank(...)` / `Ranker.Timeline(...)` are pure and reusable (B10 queue, B11 reports).
- Keyboard key `a` reserved for B10.

## Decisions made
D60-D70 in `docs/DECISIONS.md`.

## Deviations from plan
- Razor + HTMX replaced by a C# HTML writer + one small script (D61).
- WebView2 window and Playwright/axe e2e moved to B06b (D60).
- Snoozes/notes in memory, no migration (D63).

## Known gaps / follow-ups
- B06b: WebView2 shell, Playwright flows, axe zero serious/critical on three views, network log proves only 127.0.0.1 traffic.
- B04/B05 wiring items are in `docs/HANDOFF/INBOX.md`.

## Addy actions added
None.

## How to verify
`dotnet test tests/Board.Web.Tests` (all green); the perf test prints load and render times with `--logger "console;verbosity=detailed"`.
