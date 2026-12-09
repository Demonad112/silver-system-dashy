# Handoff: B00-bootstrap

- **Batch:** B00 Repo bootstrap
- **PR:** https://github.com/Demonad112/silver-system-dashy/pull/1
- **Date:** 2026-12-09

## What shipped
- `Board.sln` with `src/Board.App` (exe `board`, `--version`), `src/Board.Core` (empty besides `BoardInfo`), `tests/Board.Core.Tests` (xUnit smoke tests, coverlet).
- `Directory.Build.props` (nullable, warnaserror, deterministic), `global.json` (SDK 10.0.100, rollForward latestFeature), `.editorconfig`, `.gitattributes` (LF), `.gitignore`.
- `.github/workflows/ci.yml`: jobs `build-test` (restore, build -warnaserror, test + Cobertura upload, format check, vulnerable-package gate), `publish` (win-x64 single-file, runs `board.exe --version`, uploads `board-win-x64`), `secret-scan` (gitleaks), `workflow-lint` (actionlint), and aggregate job `ci`.
- Dependabot (NuGet + actions, weekly), PR template, handoff template, `CLAUDE.md`, `CONSTRAINTS.md`, `docs/{DECISIONS,BLOCKERS,ADDY-ACTIONS}.md`, `testdata/README.md`, build kit in `docs/build/`, seed in `docs/seed/`.

## Public surface for later batches
- Required check name: `ci`. Test projects follow `tests/Board.X.Tests`; add new projects to `Board.sln`.
- Exe assembly name is `board`.

## Decisions made
D13-D18 in `docs/DECISIONS.md`.

## Deviations from plan
- Missing kit files (handoff-template, pr-template, prompts/BNN-*, most of seed/); minimal versions written (D13).
- Repo settings and branch protection could not be set: API proxy returned 403 for both. Branch protection state: NOT enabled. Manual steps in ADDY-ACTIONS A-003; merges via `gh api`.
- No .NET SDK in the build container, so local gate was not run; CI was the first compile and passed.
- Repo is public (A-002).

## Known gaps / follow-ups
- Coverage floor is 0 (ratchet later). Format check runs against `Board.sln`.

## Addy actions added
A-001 (missing kit files), A-002 (repo visibility), A-003 (settings/protection).

## How to verify
CI run on PR #1 green incl. `publish` smoke step printing `board 0.0.1`.
