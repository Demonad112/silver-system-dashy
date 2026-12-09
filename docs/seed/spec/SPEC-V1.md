---
name: IT console V1 spec
description: Umbrella V1 spec (six core areas) for the offline MSP attention board
---
# Spec: Offline MSP Attention Board — V1

Status: draft for review. Intent confirmed by Addy 2026-12-09. Module specs follow the capability map after approval.

## Assumptions (correct me)
1. Stack: Go (single static Windows exe), embedded SQLite with SQLCipher, UI served on 127.0.0.1 and shown in a WebView2 window or the browser. Alternative is Rust; choice is open.
2. Windows 11, BitLocker on, one user, one machine.
3. Mail is Microsoft 365. Ingest uses a collector mailbox fed by a server-side rule, read through Microsoft Graph (Mail.Read, app registration) or IMAP OAuth. To verify during module spec.
4. Datto RMM via API v2 with a View-only API user. ConnectWise via REST with a read-only API member and registered clientId. CW hosting (cloud or on-prem) unknown, so a week-one access check exists.
5. Calls: manual form/timer first, SMS Backup & Restore XML export second (delivered by Syncthing), carrier CSV third.
6. No local LLM in V1.

## 1. Objective
A local-only attention board that opens to a ranked client list ("needs me today", with a reason on each), and can switch to a unified timeline or a tile grid. It ingests client email, call logs, Datto alerts and ConnectWise tickets read-only, stores pointers only, drafts actions for approval, and drafts monthly reports. User: Addy, solo, 25-75 clients, 150-500 mails/day.

## 2. Commands (proposed, Go)
Build: `go build -trimpath -o dist/board.exe ./cmd/board`
Test: `go test ./... -race -cover`
Lint: `golangci-lint run`
Dev: `go run ./cmd/board --config ./dev/config --demo-data`
Audit verify: `board.exe audit verify`
Collector dry-run: `board.exe collect --source datto --dry-run`

## 3. Project Structure
```
cmd/board/        entrypoint, service mode flag
internal/store/   SQLCipher access, migrations
internal/audit/   hash chain, anchor, verify
internal/collect/ mail, datto, cw, calls (one pkg each)
internal/rules/   classifier, scoring, dedupe
internal/queue/   drafts, approvals
internal/report/  monthly report, onboarding
internal/widgets/ isolated fetcher
internal/api/     local HTTP API (127.0.0.1 only)
web/              UI (embedded)
config/           per-client YAML (git), no secrets
testdata/         synthetic mail/alerts only
```

## 4. Code Style
Small packages, explicit errors, no global state. Collectors implement one interface and never return message bodies:
```go
type Event struct {
    Source, Client, Kind string
    UrgencyHint int
    Ref        Pointer // message id / alert uid / ticket id
    At         time.Time
}
type Collector interface { Collect(ctx context.Context) ([]Event, error) }
```

## 5. Testing Strategy
- Unit: rules, scoring, hash chain, config parsing. Table-driven.
- Contract: each collector against recorded fixtures (synthetic, scrubbed).
- Property: audit chain detects any single-entry tamper, reorder or truncation.
- Rule replay: new rules run against a labeled 14-day synthetic corpus before enabling.
- UI: keyboard flow and WCAG 2.2 AA checks (axe) on the three views.
- No test uses real client data.

## 6. Boundaries
- Always: read-only ingest; pointer-only storage; log every ingest/view/classification/approval; require logged approval before any send or CW write; keep secrets in Credential Manager/DPAPI.
- Ask first: new network destinations, new dependencies, schema changes, enabling any extension seam, any CW write.
- Never: persist message bodies or attachments (except opt-in expiring per-client encrypted cache), commit secrets or real client data, send client content to any external API, enable inbound listening beyond 127.0.0.1, skip or delete failing tests.

## 7. Network exposure budget (V1)
| Path | State |
|---|---|
| Microsoft 365 (mail) | On |
| Datto RMM API | On |
| ConnectWise API | On after week-one access check; per-client toggle to mail-only |
| Weather/news widgets | Off by default, allowlisted fetcher, no client data |
| Mobile view, sync/replication, live phone events | Off, extension seams only |
Every enabled path is listed in the UI and audit-logged.

## 8. Success Criteria
- Morning screen loads in under 2s with 75 clients and 30 days of pointers.
- Every ranked client shows a human-readable reason; 100% of red items trace to a rule.
- Call logged in 10s or less from hotkey to saved.
- Rules classify at least 80% of a labeled 14-day corpus correctly, measured by replay.
- Monthly report draft generates per client with no manual data entry beyond edits.
- `audit verify` passes on a clean log and fails on any single-entry tamper in tests.
- Zero outbound connections beyond the enabled exposure budget (verified with a network capture during a test day).
- No message body found on disk in strict-tier mode (verified by scan).

## 9. Out of Scope (Deferred)
| Item | Status |
|---|---|
| Replacing CW/Datto | Never planned |
| Cloud sync / replication | Extension seam, V2 option (encrypted backup to own target first) |
| Mobile | Extension seam: static summary file, private-network PWA, push-only alerts |
| Live phone integration | Extension seam: companion app, SIP events |
| ConnectWise approved writes | V2, own review |
| Multi-user roles | V2, but audit entries carry a user id from day one |
| Plugin marketplace | Not planned |
| External-API AI; local summarizer | Not in V1; optional local summarizer later |
| macOS/iOS collectors | Out (Windows only) |

## 10. Open Questions
1. Go or Rust?
2. Graph (app registration) vs IMAP OAuth for the collector mailbox?
3. ConnectWise: cloud or on-prem, read-only API member available, clientId registered?
4. Datto: can you create a View-only API user?
5. Client contracts with data-handling terms: which clients need strict tier or mail-only?
6. Sample data: 2 weeks of scrubbed Datto/CW/client mail for classifier fixtures.
7. Does the Samsung export-and-Syncthing path work on your One UI version?
