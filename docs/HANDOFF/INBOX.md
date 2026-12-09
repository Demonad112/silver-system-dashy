# Inbox (work discovered for other batches)

Append-only. Owner batch builds it; do not build it in the discovering batch.

## B05 (from B06a, 2026-12-09)
- Wire-up acceptance (plan B06 note): implement `IBoardDataSource` over `BoardStore` events + `RuleEngine` + `Correlator` (see `DemoBoardDataSource` for the shape) and call `BoardDataCache.InvalidateAsync` after each ingest. Register it in `Board.Shell.BoardUi.AddBoardUi` in place of `ConfiguredClientsSource` (which today shows configured clients with no events). Collector `CollectorHost` should invalidate the cache after persisting.

## Later batch (persistence)
- Snoozes and notes are in memory only (`SnoozeStore`, `NoteStore`). Persist them (notes encrypted like subjects) with a new migration.
