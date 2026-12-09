# Handoff: B02-audit-log

- **Batch:** B02 Audit log
- **PR:** https://github.com/Demonad112/silver-system-dashy/pull/12
- **Merged commit:** squash of the PR
- **Date:** 2026-12-09

## What shipped
- `Board.Audit`: `IAuditLog`/`AuditLog` (SQLCipher `audit.db`, HMAC-SHA256 chain, single-row MAC'd head for truncation), `AuditRecord` (action, subject, detail<=512, `UserId` defaults to `owner`), `AuditEntry`, `AuditStatus`, `AuditAnchor`, `AuditCommands` (CLI logic), `AuditCliEnvironment`.
- `migrations/audit/0050_b02_audit.sql` (entry + head tables, append-only triggers).
- `src/Board.Cli` (assembly `board-cli`): dispatches `audit verify|anchor` only. B03 builds the same project; see Deviations.
- `tests/Board.Audit.Tests`: 28 tests incl. FsCheck-generated edit/delete/reorder/truncate (each must fail at the exact first bad index), parallel-append linearity (one instance and two instances on one file), anchor export and rollback detection, fail-closed and queued view reads, CLI exit codes.

## Public surface for later batches
- `AuditLog.OpenAsync(path, IKeyProvider dbKey, IKeyProvider hmacKey, TimeProvider?, ct)`; keys must differ. B04 supplies Credential Manager-backed providers and registers `AddBoardAudit` (none yet: no composition root until B04).
- `IAuditLog.AppendAsync` for ingest, classification, approval, egress (throws `AuditWriteException`: caller must abort). `AppendViewAsync` + `FlushQueuedAsync` for UI reads only. `VerifyAsync` / `LastStatus` for the verify-on-start banner. `ExportAnchorAsync`, `VerifyAgainstAnchorAsync`.
- Log ids and counts only; `Detail` is capped and there is no body member.
- CLI: `board-cli audit verify [--db p] [--anchor f]`, `board-cli audit anchor --out f [--db p]`; exit 0/1/2.

## Decisions made
D40-D48 in `docs/DECISIONS.md` (D40+ reserved for B02 to avoid colliding with B03's D26-D39).

## Deviations from plan
- `src/Board.Cli` created here too (B03 owns the `rules` verb). Whichever PR merges second keeps B03's `CliRunner` and adds the `audit` delegation shown in `src/Board.Cli/Program.cs`.
- Store access auditing (B01 gap) is not wired: B04's composition root owns that.
- Dated 2026-12-09 per container clock.

## Known gaps / follow-ups
- Rollback to an older, internally consistent `audit.db` is only detected by comparing with an exported anchor: B14 runbook should schedule `audit anchor` to a path outside the machine.
- Queued view records are in memory only (D44).
- DPAPI key files are Windows-only; CLI on Linux needs injected providers.

## Addy actions added
None.

## How to verify
`dotnet test --filter "FullyQualifiedName~Board.Audit"` (28 pass). `dotnet run --project src/Board.Cli -- audit verify --db <path>` prints `OK: N entries verified.`
