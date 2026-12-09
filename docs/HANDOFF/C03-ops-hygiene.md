# Handoff: C03-ops-hygiene

- **Batch:** C03 chore: ops hygiene (the remaining two items from the B05/B06b review)
- **PR:** [#28](https://github.com/Demonad112/silver-system-dashy/pull/28)
- **Merged commit:** pending
- **Date:** 2026-12-09

## What shipped
- `Directory.Packages.props`: central package management. All 15 packages are now pinned in one file and no csproj carries a version; no version changed. The CI cache key covers the new file (D124).
- `docs/runbooks/key-backup-restore.md`: what each `Board/*` key protects, what is lost without it (the sender-hash key fails silently), and PowerShell helpers to back up to a password manager and restore before first start, with fingerprints to check (D125).
- `docs/runbooks/m365-collector-setup.md`: the client secret is stored with `Set-BoardSecret`, not `cmdkey`, because of the UTF-16 vs UTF-8 mismatch (D126).

## Public surface for later batches
- New packages go in `Directory.Packages.props` as a `PackageVersion`; the csproj adds a `PackageReference` with no `Version`.
- `Set-BoardSecret` / `Get-BoardSecret` in the runbook are the documented way to put values into the secret store by hand.

## Decisions made
D124, D125, D126.

## Deviations from plan
- B14's backup/restore is pulled forward as documentation only. There is no in-app export (D125).

## Known gaps / follow-ups
- The runbook's PowerShell has not been run on Windows (A-006).
- `CredentialManagerSecretStore` could detect a UTF-16 blob written by cmdkey and fail with a clear message instead of returning a garbled value.

## Addy actions added
A-006: back up the board's keys.

## How to verify
- `ci` green: restore, build and test use the central versions, and the vulnerable-package check still lists every package.
- `grep -rn 'Version=' --include=*.csproj .` finds no `PackageReference` with a version.
