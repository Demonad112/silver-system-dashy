# Handoff: B04-platform

- **Batch:** B04 Platform: secrets, egress guard, collector runner, host
- **PR:** https://github.com/Demonad112/silver-system-dashy/pull/13
- **Merged commit:** squash of the PR
- **Date:** 2026-12-09

## What shipped
- `Board.Platform` (net10.0, ASP.NET Core framework reference):
  - `Secrets`: `ISecretStore`, `CredentialManagerSecretStore` (Windows), `InMemorySecretStore`, `LoggingSecretStore` (names only), `SecretKeyProvider` (IKeyProvider over a secret store).
  - `Egress`: `NetworkPolicy` (`config/network.yaml`), `EgressGuard`, `EgressClientFactory` (the only HttpClient construction site), `EgressDeniedException`.
  - `Exposure`: `ExposureBudget` + `ExposureReport` for the UI panel.
  - `Collectors`: `ICollector`, `CollectorContext`, `CollectorRegistration`, `CollectorHost` (interval, jitter, backoff, 429, circuit breaker, mail-only filtering), `IEventSink`/`StoreEventSink`, `RateLimitedException`.
  - `Startup`: `StartupChecks`, `BitLockerCheck`, `WmiBitLockerProbe`.
  - `Hosting`: `LocalHost` (127.0.0.1 random port, Host/Origin/token guard, lock/unlock), `SessionLock`/`IClearableCache`, `BoardRuntime`, `BoardPaths`, `ListenerRegistry`, `AuditClassificationObserver`, `AddBoardPlatform`.
- `Board.App` composition root (`--check`, `--data-dir`, `--config-dir`).
- `config/network.yaml` (all destinations disabled). 89 tests in `tests/Board.Platform.Tests`.

## Public surface for later batches
- **Collectors (B05, B07, B08, B09):** implement `ICollector`; register with `services.AddSingleton(new CollectorRegistration(collector, interval))`; get network via `EgressClientFactory.CreateClient("<destination from network.yaml>")` (never `new HttpClient`); flip the destination to `enabled: true` in `config/network.yaml`; throw `RateLimitedException(retryAfter)` on 429. Return events only; the host audits `ingest` and persists them. Secrets: inject `ISecretStore`.
- **UI (B06):** `LocalHost.StartAsync(options, sessionLock, audit, mapRoutes, ct)` (`mapRoutes` adds endpoints; the guard already wraps them), `LocalHost.LaunchUri` for the shell/browser, `ExposureBudget.Snapshot()`, `StartupChecks.Results`, `CollectorHost.Status()`, `SessionLock`. Register decrypted in-memory caches as `IClearableCache`. B06 should take the one `Program.cs` hook: pass `mapRoutes` where `LocalHost.StartAsync` is called and add `--demo-data`/`--browser`.
- **Audit:** `IClassificationObserver` is already wired (`AuditClassificationObserver`); pass `provider.GetRequiredService<IClassificationObserver>()` to `new RuleEngine(ruleSet, observer)`.
- **Config:** `NetworkPolicy.LoadOrDefaultAsync(path)`; `BoardPaths` (`board.db`, `audit.db`, `config/clients`, `config/network.yaml`).

## Decisions made
D60-D72 in `docs/DECISIONS.md`.

## Deviations from plan
- Card says `Board.Platform.Egress` types only; `CollectorHost`, `LocalHost` etc. live in sibling namespaces of the same project.
- No passphrase on unlock yet (D69).
- Wired B03's audit hook here at the coordinator's request (D71).

## Known gaps / follow-ups
- Real Credential Manager and WMI code paths are only exercised on the Windows CI runner (D67, D72).
- Single-file publish with `Microsoft.AspNetCore.App` framework reference is untested until the `publish` CI job runs; `ci` is the first check.
- Collector registrations are empty until B05+; `board` idles on the collector loop.
- Rejected HTTP requests (bad Host/Origin/token) are not audited, to avoid flooding the chain; revisit in B14 with rate limiting.

## Addy actions added
None.

## How to verify
`dotnet test tests/Board.Platform.Tests` (89 pass). `dotnet run --project src/Board.App -- --check --data-dir /tmp/board-x` prints `listening on http://127.0.0.1:<port>/?t=...` and exits 0.
