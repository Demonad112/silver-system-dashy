# Handoff: B05-mail

- **Batch:** B05 Mail collector
- **PR:** https://github.com/Demonad112/silver-system-dashy/pull/PRNUM
- **Merged commit:** squash of the PR
- **Date:** 2026-12-09

## What shipped
- `src/Board.Collectors.Mail`:
  - `Graph/`: `GraphTransport` (client-credentials token, 429/5xx retry with Retry-After, 401 refresh, 410 reset, error codes only), `GraphMailReader` (delta on one folder, metadata `$select` only, page cap), `GraphMailCollector` (`mail-graph`).
  - `Eml/`: `EmlHeaderReader` (header block only, folding, RFC 2047, dates), `EmlFolderCollector` (`mail-eml`), `EmlIndex`.
  - `SenderMatcher` (vip address, then longest domain; ties unmatched), `SenderHasher` (HMAC key in `ISecretStore`), `MailEventFactory`, `DeltaCursor` (commit after persist), `MailSettings` (`config/mail.yaml`), `IBodyFetcher` + `AuditedBodyFetcher`/`GraphBodyFetcher`/`EmlBodyFetcher`, `MailConfigCheck`, `MailCommands` (CLI), `AddBoardMail`.
- `Board.App`: one line `services.AddBoardMail(runtime);`. `Board.Cli`: `collect --source mail --dry-run`, `doctor mail [--online]`.
- `testdata/mail/` synthetic fixtures (Graph delta pages, matching `.eml` files, client YAML, eml-mode config).
- `docs/runbooks/m365-collector-setup.md`, `config/mail.example.yaml`, `/config/mail.yaml` git-ignored.
- `tests/Board.Collectors.Mail.Tests`: 119 tests (contract, Graph/.eml parity, strict-tier body-leak scan over disk + decrypted rows + audit, backoff, cursor, CLI, composition).

## Public surface for later batches
- **UI (B06):** resolve `IBodyFetcher` (registered only when mail is on) and call `OpenAsync(event.Pointer, ct)` for a `mail-msgid` pointer; dispose the stream, never cache it to disk (register any decoded cache as `IClearableCache`). The view is audited by the fetcher; don't audit it again.
- **Classifier wiring (B06 or whoever builds `ClientContext`):** `VipSenderHashes = provider.GetRequiredService<SenderHasher>().HashAll(clientConfig.VipSenders)`; mail events carry `SenderHash` from the same hasher, so `sender_vip` rules match.
- **Wire-up:** mail events land in the store via `CollectorHost`, so the ranked list sees them through `EventRepository.RankedInputsAsync` with no extra code. B06 merges second, so B06 inherits the "real events on the board" acceptance (see INBOX).
- **Other collectors (B07-B09):** the `SendRequest` delegate pattern (`factory.CreateClient(dest).SendAsync`) keeps collectors free of client types (architecture test) and lets tests script responses; `DeltaCursor`'s commit-after-persist pattern fits any cursor-based API.
- Config: `config/mail.yaml` keys in D100. Secret names: `mail-graph-client-secret`, `mail-sender-hash-key`. State key: `mail.graph.delta`.

## Decisions made
D100-D111 in `docs/DECISIONS.md`.

## Deviations from plan
- No migration (0200 unused): the B01 schema holds everything (D102). No sender-domain column.
- Collector names are `mail-graph`/`mail-eml` rather than one `mail` (D110).
- `m365-graph` stays disabled in the shipped `network.yaml` (B04 test pins all-disabled defaults); Addy enables it in their copy (D109).

## Known gaps / follow-ups
- Certificate (client assertion) auth instead of a client secret.
- `.eml` body view returns raw MIME; B06 may want a text/plain part extractor.
- Live Graph is never exercised in CI (fixtures only); A-004 covers the live check.
- `board-cli audit` (B02) opens DPAPI key files while the app (B04) keeps audit keys in Credential Manager; noted in INBOX for B14.

## Addy actions added
A-004 (connect the collector mailbox; non-blocking).

## How to verify
- `dotnet test tests/Board.Collectors.Mail.Tests` (119 pass).
- `dotnet run --project src/Board.Cli -- collect --source mail --dry-run --config-dir testdata/mail/config` prints per-client counts and `messages=6 matched=4 unmatched=1 ambiguous=1 skipped=1`.
- `dotnet run --project src/Board.Cli -- doctor mail --config-dir testdata/mail/config` exits 0 with one shared-domain warning.
