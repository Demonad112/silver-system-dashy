# Inbox: work discovered for other batches (do not build it in the batch that found it)

## B06 (Board UI)
- (from B05) B05 merged before B06: B06 owns the wire-up acceptance. Mail events already reach the store through `CollectorHost` + `AddBoardMail`; the UI only has to read real events instead of demo data when `--demo-data` is absent.
- (from B05) Build `ClientContext.VipSenderHashes` with `SenderHasher.HashAll(config.VipSenders)` so `sender_vip` rules fire on real mail.
- (from B05) Body view: `IBodyFetcher.OpenAsync(pointer)` (already audited); `.eml` mode returns raw MIME.

## B14 (Hardening)
- (from B05) `board-cli audit verify` (B02 `AuditCliEnvironment.Default`) reads DPAPI key files next to `audit.db`, but the app (B04 `BoardRuntime`) keeps audit keys in Credential Manager via `SecretKeyProvider`. Align the CLI with the runtime before release.
