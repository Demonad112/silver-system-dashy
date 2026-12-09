# Handoff: B01-core-store

- **Batch:** B01 Core store + config + event schema
- **PR:** https://github.com/Demonad112/silver-system-dashy/pull/10 (supersedes closed #9)
- **Merged commit:** squash of #10
- **Date:** 2026-12-09

## What shipped
- `Board.Core`: `Events/{Event,Pointer,Source,Kind}` (no body/attachment members; reflection test), `Clients/ClientRecord`, `Security/{IKeyProvider,StaticKeyProvider,DpapiKeyProvider}`.
- `Board.Store`: SQLCipher connection factory (fails closed on wrong key / missing cipher), forward-only checksummed `Migrator`, `SubjectProtector` (AES-GCM field encryption), repositories for events, clients, state, `RankedInputsAsync` aggregate backed by an hourly `event_rollup` table (23 ms on the 75x30x500 benchmark; plain scan was 927 ms).
- `Board.Config`: client YAML schema, validator (unknown fields, secret-looking values), directory loader.
- `migrations/0001_b01_init.sql`, `config/clients/_example.yaml`, tests in `tests/Board.{Core,Store,Config}.Tests`.

## Public surface for later batches
- `BoardStore.OpenAsync(path, IKeyProvider, ct)` -> `.Events`, `.Clients`, `.State`, `.Factory` (use `Factory.OpenAsync` for custom SQL in later migrations' repos).
- `EventRepository.UpsertAsync / GetAsync / ListByClientAsync / RankedInputsAsync / CountAsync`.
- `Pointer.EventId(Source)` for deterministic event ids.
- `ClientConfigLoader.LoadDirectoryAsync(dir)` then `ToRecords` -> `ClientRepository.UpsertAsync`.
- `IKeyProvider` (B04 swaps in Credential Manager/TPM). Migrations B03+ add files `migrations/NNNN_bNN_slug.sql` (embedded by glob `migrations/0*.sql`).
- No `AddBoard*` DI extension yet: no composition root exists until B04.

## Decisions made
D19-D24 in `docs/DECISIONS.md`.

## Deviations from plan
- Migration file is `0001_b01_init.sql` (plan s6 naming), not `0001_init.sql` (card).
- Benchmark not excluded from CI (D22).

## Known gaps / follow-ups
- Audit logging of store access is B02; the store takes no audit dependency yet.
- DPAPI provider is Windows-only and untested on CI beyond compile (no Linux path by design).

## Addy actions added
None.

## How to verify
`dotnet test` (all green); `dotnet test --filter "Category=Benchmark"` prints ranked-input timing (about 25 ms).
