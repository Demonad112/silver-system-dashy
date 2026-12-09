# Handoff: B06c-review-hardening

- **Batch:** B06c review hardening (follow-ups from the B05/B06b review)
- **PR:** [#19](https://github.com/Demonad112/silver-system-dashy/pull/19)
- **Merged commit:** pending
- **Date:** 2026-12-09

## What shipped
- Single-use launch codes: the session token no longer appears in any URL, the Edge command line or Edge history (D95).
- Live board: audit de-dup set bounded to the current window and rule hash (D96).
- Live board: one store query per refresh instead of one per client (D97).
- Graph body view: interactive retry policy, fails fast on throttling (D98).

## Public surface for later batches
- `LocalHost.IssueLaunchUri()` replaces the `LocalHost.LaunchUri` property. Each call mints a new single-use code.
- `EventRepository.ListAssignedSinceAsync(since, ct)`.
- `GraphRetryOptions.Interactive` and `GraphTransport.GetJsonAsync(uri, prefer, retry, ct)`.
- `StoreBoardDataSource.AuditedKeyCount` (diagnostics/tests).

## Decisions made
D95, D96, D97, D98.

## Deviations from plan
- None. D95 amends D68 (bootstrap via `?t=`): same flow, different secret.

## Known gaps / follow-ups
- The sender-hash key (`mail-sender-hash-key`) still needs a backup/restore section in a runbook: losing it orphans every stored sender hash.
- Package versions are still per-csproj; a `Directory.Packages.props` would make Dependabot groups simpler.
- Once the single reopen link is used, getting back into a closed window needs an app restart (a tray "Open board" action would fix it).

## Addy actions added
None.

## How to verify
- `dotnet test tests/Board.Platform.Tests --filter LocalHostTests`: the new launch-code tests pass (replay, POST and session-token-in-query all 401).
- `dotnet test tests/Board.Web.Tests --filter StoreBoardDataSourceTests`, `dotnet test tests/Board.Store.Tests --filter ListAssignedSince`, `dotnet test tests/Board.Collectors.Mail.Tests --filter BodyFetchTests`.
- `dotnet run --project src/Board.App -- --check --data-dir <tmp>` prints `listening on http://127.0.0.1:<port>/` with no `?t=`.
