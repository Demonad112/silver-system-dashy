# Handoff: C02-dependabot-triage

- **Batch:** C02 chore: Dependabot triage
- **PR:** [#25](https://github.com/Demonad112/silver-system-dashy/pull/25)
- **Merged commit:** squash of #25
- **Date:** 2026-12-09

## What shipped
- Dependabot PR #21 (Microsoft.AspNetCore.TestHost 10.0.15 -> 10.0.16) updated onto `main` but **not merged**: its `ci` is red on `Board.E2E.Tests` `Keyboard_reaches_every_view_client_palette_and_snooze` (30 s navigation timeout to `/timeline`). The bump only touches `Board.Web.Tests`, and `main` is green, so the failure is in the e2e test, not the package; #21 stays open until that is fixed.
- Dependabot PR #22 (System.Management 11.0.1) closed: 11.x is the .NET 11 train, the app targets .NET 10 LTS (D116, D117).
- `.github/dependabot.yml`: `ignore` semver-major for `System.*`, `Microsoft.Extensions.*`, `Microsoft.AspNetCore.*`, `Microsoft.Data.Sqlite*`; groups `test-tooling` (now also FsCheck*, wider coverlet/Verify/Playwright/AxeCore patterns), `minor-and-patch` catch-all, and `actions`.
- D117-D119.

## Public surface for later batches
None. Decision numbering rule D119 (B06d D120+, B07 D130+, B08 D140+).

## Decisions made
D117, D118, D119.

## Deviations from plan
- None for the branch: `batch/C02-dependabot-triage` was accepted by the push proxy.

## Known gaps / follow-ups
- #21 (TestHost 10.0.16): merge once the e2e keyboard test is stable (see above).
- Older Dependabot PRs #7 (Microsoft.NET.Test.Sdk 18.13.0, already on `main`) and #2 (actions/setup-dotnet 6) predate the groups; Dependabot should close/supersede them on its next run with grouped PRs. If #2 is still open next week, review it on its own (actions major).
- `Directory.Packages.props` (central package management) would let one PR bump a package across all projects; not done here (one concern per PR).

## Addy actions added
None.

## How to verify
- Dependabot config: the "Dependabot" config check on the PR (and Insights > Dependency graph > Dependabot) shows no errors; locally `jsonschema` against schemastore `dependabot-2.0.json` passes.
- `actionlint` clean (`workflow-lint` job).
