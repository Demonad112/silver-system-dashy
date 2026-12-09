# Addy actions (all non-blocking)

## A-001: Upload missing build-kit files (B00, 2026-12-09)
Only 4 of the build kit files reached the build. Please add to the project files or commit to `docs/build/`:
- `handoff-template.md` and `pr-template.md` (B00 wrote minimal versions; replace if yours differ)
- `prompts/B01-*.md` through `prompts/B14-*.md` (only `00-coordinator-kickoff.md` is present; batch threads will otherwise work from the batch cards in `BUILD-PLAN.md`)
- `seed/` (only `SPEC-V1.md`, `capability-map.md`, `idea-refinement.md`, `variations.md` were present; they are under `docs/seed/`)

## A-002: Repo visibility (B00, 2026-12-09)
`Demonad112/silver-system-dashy` is public; the plan expects private. Nothing sensitive is committed (synthetic only), but switch it to private in Settings > General > Danger Zone unless public is intended.
