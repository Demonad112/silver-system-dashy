# Decisions

Format: id, date, batch, choice, reason, revisit trigger.

## Seeded defaults (BUILD-PLAN section 7)

| ID | Date | Batch | Choice | Reason | Revisit when |
|---|---|---|---|---|---|
| D1 | 2026-12-09 | B00 | .NET 10 | Plan section 1 | Never unless SQLCipher or WebView2 blocks |
| D2 | 2026-12-09 | B00 | Graph app-only + RBAC; `.eml` folder fallback; IMAP seam | Plan default | Tenant policy blocks app registration |
| D3 | 2026-12-09 | B00 | CW cloud and on-prem via configurable base URL; `doctor cw` decides | Plan default | Week-one access check |
| D4 | 2026-12-09 | B00 | `bundle_e_sqlcipher`; fallback field-level AES-GCM + BitLocker | Plan default | Package fails on runner |
| D5 | 2026-12-09 | B00 | Assume Datto view-only user; GET-only client enforced in code | Plan default | Addy cannot create user |
| D6 | 2026-12-09 | B00 | BitLocker check warns + audits, no hard-fail | Plan default | Addy wants hard-fail |
| D7 | 2026-12-09 | B00 | Privacy tiers `strict|standard|mailonly`; default `standard` | Plan default | Addy classifies clients |
| D8 | 2026-12-09 | B00 | No CW writes or mail send in V1; approvals export draft files | Plan default | V2 review |
| D9 | 2026-12-09 | B00 | Phone numbers: hash + last-4 hint | Plan default | Never |
| D10 | 2026-12-09 | B00 | Synthetic corpus generator; real scrubbed mail in git-ignored `testdata/corpus-real/` | Plan default | Addy supplies 2 weeks |
| D11 | 2026-12-09 | B00 | Samsung export via watched folder | Plan default | One UI test |
| D12 | 2026-12-09 | B00 | WebView2 window + `--browser` fallback | Plan default | WebView2 runtime missing |

## B00 decisions

| ID | Date | Batch | Choice | Reason | Revisit when |
|---|---|---|---|---|---|
| D13 | 2026-12-09 | B00 | Build kit upload was incomplete (missing handoff-template.md, pr-template.md, prompts/BNN-*.md; seed/ had only SPEC-V1.md and sibling docs). B00 wrote minimal `docs/build/handoff-template.md` and `.github/pull_request_template.md` (copied to `docs/build/pr-template.md`). SPEC-V1.md placed at `docs/seed/spec/SPEC-V1.md`; other seed docs in `docs/seed/`. | Do not block; see ADDY-ACTIONS A-001 | Addy supplies the originals |
| D14 | 2026-12-09 | B00 | Classic `Board.sln` (hand-written) rather than `.slnx`; CI uses `windows-latest` with `global.json` SDK 10.0.100 rollForward latestFeature | Plan names `Board.sln` | SDK dislikes it |
| D15 | 2026-12-09 | B00 | Exe assembly name `board` so artifact is `board.exe` | Plan acceptance mentions `board.exe` | Never |
| D16 | 2026-12-09 | B00 | `.gitattributes` forces LF so `dotnet format` is stable on Windows runners | Avoid CRLF format failures | Never |
| D17 | 2026-12-09 | B00 | No .NET SDK in the build container (network blocked), so B00 code was authored without a local build; CI is the first compile | Environment limit | Container gets dotnet |
| D18 | 2026-12-09 | B00 | Repo is currently public (GitHub reports private=false) although plan expects private; flagged in ADDY-ACTIONS A-002 | Not changed without owner approval | Addy decides |
