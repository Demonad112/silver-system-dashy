# Addy actions (all non-blocking)

## A-001: Upload missing build-kit files (B00, 2026-12-09)
Only 4 of the build kit files reached the build. Please add to the project files or commit to `docs/build/`:
- `handoff-template.md` and `pr-template.md` (B00 wrote minimal versions; replace if yours differ)
- `prompts/B01-*.md` through `prompts/B14-*.md` (only `00-coordinator-kickoff.md` is present; batch threads will otherwise work from the batch cards in `BUILD-PLAN.md`)
- `seed/` (only `SPEC-V1.md`, `capability-map.md`, `idea-refinement.md`, `variations.md` were present; they are under `docs/seed/`)

## A-002: Repo visibility (B00, 2026-12-09)
`Demonad112/silver-system-dashy` is public; the plan expects private. Nothing sensitive is committed (synthetic only), but switch it to private in Settings > General > Danger Zone unless public is intended.

## A-003: Repo settings and branch protection (B00, 2026-12-09)
The API proxy refused repo-settings and branch-protection writes (HTTP 403). In GitHub:
1. Settings > General > Pull Requests: allow squash merging only; enable "Automatically delete head branches" and "Allow auto-merge".
2. Settings > Branches (or Rules) > add rule for `main`: require status check `ci`, require linear history, block force pushes and deletions, no required reviews.
3. Confirm default branch is `main` (it is).
Until then the coordinator squash-merges with `gh api` after `ci` is green.

## A-004: Try the morning screen on your PC (B06, 2026-12-09)
On Windows with the .NET 10 SDK, from the repo: `dotnet run --project src/Board.App -- --demo-data`. Confirm the board opens in its own window (Edge app mode) and that Lock (`l`) and Unlock work. Nothing else depends on this; if the window does not open, `--browser` uses your default browser.

## A-005: Connect the collector mailbox (B05, 2026-12-09)
Follow `docs/runbooks/m365-collector-setup.md`: shared mailbox + Bcc transport rule, app registration with a 6-month secret, RBAC for Applications scope (no tenant-wide Mail.Read consent), secret into Credential Manager, `config/mail.yaml`, `m365-graph` enabled in your `network.yaml`, then `board-cli doctor mail --online` and `board-cli collect --source mail --dry-run`. Non-blocking: until then mail is off (or use `mode: eml`).

## A-006: Back up the board's keys (B06d, 2026-12-09)
After the first real run, follow `docs/runbooks/key-backup-restore.md`: copy the four `Board/*` keys into your password manager and the data files into your normal encrypted backup, kept separately. Note whether the PowerShell helpers worked as written; they have not been run on Windows in CI. If you stored the Graph client secret with `cmdkey` before this change, store it again with `Set-BoardSecret` (cmdkey writes UTF-16). Non-blocking, but losing `store-key` loses every stored event.
