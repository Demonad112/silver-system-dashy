# Inbox (work discovered for other batches)

Append-only. Owner batch builds it; do not build it in the discovering batch.

## B05 (from B06a, 2026-12-09)
- DONE in B05 (D112): Wire-up acceptance (plan B06 note): implement `IBoardDataSource` over `BoardStore` events + `RuleEngine` + `Correlator` (see `DemoBoardDataSource` for the shape) and call `BoardDataCache.InvalidateAsync` after each ingest. Register it in `Board.Shell.BoardUi.AddBoardUi` in place of `ConfiguredClientsSource` (which today shows configured clients with no events). Collector `CollectorHost` should invalidate the cache after persisting.

## Later batch (persistence)
- DONE in B06d (D120, D121): Snoozes and notes are in memory only (`SnoozeStore`, `NoteStore`). Persist them (notes encrypted like subjects) with a new migration.

## B14 (from B05, 2026-12-09)
- DONE in B06d (D122): `board-cli audit verify` (B02 `AuditCliEnvironment.Default`) reads DPAPI key files next to `audit.db`, but the app (B04 `BoardRuntime`) keeps audit keys in Credential Manager via `SecretKeyProvider`. Align the CLI with the runtime before release.
- DONE in B06d (D123): Mail with no matched client is stored but never shown (all views are per client). Consider an "Unmatched mail" count on the board so a missing domain in client YAML is noticed.
