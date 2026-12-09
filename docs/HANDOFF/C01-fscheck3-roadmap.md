# Handoff: C01-fscheck3-roadmap

- **Batch:** C01 chore: FsCheck 3 migration + remaining-work plan
- **PR:** https://github.com/Demonad112/silver-system-dashy/pull/23
- **Merged commit:** squash of the PR
- **Date:** 2026-12-09

## What shipped
- Fixed the failed Dependabot PR #20: `FsCheck.Xunit` 2.16.6 -> 3.6.0 in `tests/Board.Audit.Tests`. `TamperPropertyTests.Draw()` ported to the FsCheck 3 Fluent API (`ArbMap.Default.GeneratorFor<byte>()`, `Gen.Three`, `Gen.Sample` with named arguments because 3.x reversed the size/count order). Same 5 facts x 25 cases, same assertions; no test removed or weakened.
- `docs/build/REMAINING-WORK.md`: prioritized list of what's left for V1 plus suggested improvements.
- D114-D116 in `docs/DECISIONS.md`.

## Public surface for later batches
None (test-only change).

## Decisions made
D114 (FsCheck 3 API), D115 (session branch instead of `batch/BNN-slug`), D116 (hold Dependabot #22).

## Deviations from plan
- Branch `claude/practical-cannon-8ocion` instead of `batch/C01-...` (D115).

## Known gaps / follow-ups
- #20 should auto-close once `main` has FsCheck.Xunit 3.6.0; close it manually if it doesn't.
- #19 (B06c) is green but still a draft and not merged; its INDEX row will need a trivial rebase (keep both rows).
- #21 green, unmerged. #22 held (D116).

## What to work on next chat
1. Merge #19 (rebase on `main`, keep both INDEX rows, wait for `ci`).
2. Dependabot triage: merge #21; close or hold #22; add `ignore` (semver-major on runtime-aligned packages) and `groups` to `.github/dependabot.yml`.
3. One small batch: persist snoozes/notes (new migration), align `board-cli audit verify` with Credential Manager keys, "Unmatched mail" count.
4. Start B07 (calls) and B08 (Datto) as the two lanes.

Start prompt: "Read `docs/HANDOFF/C01-fscheck3-roadmap.md` and `docs/build/REMAINING-WORK.md`, then do items 2-4 in order, merging each when `ci` is green."

## Addy actions added
None. Existing A-001 to A-005 still open.

## How to verify
- `dotnet build tests/Board.Audit.Tests -warnaserror -c Release` -> 0 warnings, 0 errors.
- `dotnet test tests/Board.Audit.Tests -c Release` -> 28 passed (verified on Linux with SDK 10.0.405; CI is the Windows gate).
