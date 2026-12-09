# Blockers

Format: id, date, batch, severity (BLOCKING | non-blocking), description, attempts, next step.

## BL-001 (non-blocking) 2026-12-09, B00
Repo settings and branch protection writes refused by API proxy (HTTP 403) on 2026-12-09; attempted once for each, refusal is permission-based so no retries. Manual steps in ADDY-ACTIONS A-003. Merges done via `gh api` meanwhile.
