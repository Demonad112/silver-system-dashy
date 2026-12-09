# Inbox (work discovered for other batches)

Append-only. Owner batch builds it; do not build it in the discovering batch.

## B04 (from B06a, 2026-12-09)
- Composition root: replace `Board.Shell.ShellHost.Build` host construction with yours; keep `services.AddBoardWeb()`, `app.UseBoardWebSecurity()` (before routing) and `app.MapBoardWeb()`. Register `IAuditLog` (real), `IExposureBudgetSource` (from `ExposureBudget`) and an `IBoardDataSource`.
- Session token: add in front of `BoardSecurityMiddleware`; the UI's forms are plain same-origin POSTs and assets are `/assets/app.css|js`.
- Lock: B06 has a privacy lock (`LockState`); hook the panic key to `LockState.Lock()` and clear in-memory caches (`BoardDataCache.InvalidateAsync`).
- Call `IAuditLog.VerifyAsync` at start so the header badge shows the result.

## B05 (from B06a, 2026-12-09)
- Wire-up acceptance (plan B06 note): implement `IBoardDataSource` over `BoardStore` events + `RuleEngine` + `Correlator` (see `DemoBoardDataSource` for the shape) and call `BoardDataCache.InvalidateAsync` after each ingest. Without `--demo-data` the app currently exits 2 with "No live data source yet".

## Later batch (persistence)
- Snoozes and notes are in memory only (`SnoozeStore`, `NoteStore`). Persist them (notes encrypted like subjects) with a new migration.
