# CLAUDE.md: Offline MSP Attention Board

Local-only attention board for a solo MSP owner (Addy). Windows 11, single-file .NET 10 exe. Read `docs/build/BUILD-PLAN.md` and `docs/seed/spec/SPEC-V1.md` (non-strict: plan wins on conflict; log it).

## Commands
- Build: `dotnet build -warnaserror`
- Test: `dotnet test --collect:"XPlat Code Coverage"`
- Format: `dotnet format --verify-no-changes`
- Publish: `dotnet publish src/Board.App -c Release -r win-x64 -p:PublishSingleFile=true --self-contained`
- Dev: `dotnet run --project src/Board.App -- --demo-data --browser`
- Replay rules: `dotnet run --project src/Board.Cli -- rules replay --corpus testdata/corpus`

## Hard rules (never)
- Persist message bodies/attachments. Events have no body field; keep it that way.
- Commit secrets, real client data, real hostnames of clients. Tests use `testdata/` synthetic only.
- Create `HttpClient` outside `Board.Platform.Egress`. Add network destinations beyond `config/network.yaml`.
- Bind anything but 127.0.0.1. Send client content to any external service.
- Write to ConnectWise or send mail (V1). Datto/CW clients are GET-only.
- Skip, delete, weaken, or quarantine a test; lower a threshold in `CONSTRAINTS.md`; use `#pragma warning disable`/suppressions to get green; push empty commits.
- Edit an applied migration or rewrite history on `main`.

## Always
- Log every ingest, view, classification, approval, and egress request to the audit log (user id `owner`).
- Tests first for logic. Small packages, explicit errors, no global state.
- Secrets only via `ISecretStore` (Credential Manager/DPAPI).
- Work on branch `batch/BNN-slug`; rebase on `origin/main` before PR; squash merge when `ci` green.
- End every batch by writing `docs/HANDOFF/BNN-slug.md` (template: `docs/build/handoff-template.md`) and a line in `docs/HANDOFF/INDEX.md`, pushed in the batch PR.

## Autonomy
Never stop to ask. For any ambiguity: take the default in BUILD-PLAN section 7 or the most conservative option, append to `docs/DECISIONS.md`, continue. Live-credential steps go to `docs/ADDY-ACTIONS.md` as non-blocking. Red CI: fix root cause, rerun only failed tests/jobs, 3 attempts per failure, then log `docs/BLOCKERS.md`, open draft PR, mark BLOCKED, move to independent work.

## Style
C# with nullable enabled, records for DTOs, `IReadOnlyList` returns, `CancellationToken` everywhere, no static mutable state. Commit messages: `BNN: imperative summary`. PR title: `BNN: <name>`.

## Pointers
Modules: `src/Board.*`. Tests: `tests/`. Rules: `rules/`. Config: `config/`. Runbooks: `docs/runbooks/`. Decisions: `docs/DECISIONS.md`. Handoffs: `docs/HANDOFF/`.
