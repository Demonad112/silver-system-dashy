---
name: IT console capability map
description: Module ids, dependencies and build order for the offline MSP attention board
---
# Capability Map: Offline MSP Attention Board (V1)

| Module id | Responsibility | Depends on |
|---|---|---|
| core-store | Encrypted SQLite store, config-as-code loader (client YAML), key handling, event schema | none |
| audit-log | Append-only hash-chained encrypted log, verify-on-start, anchor export | core-store |
| collector-mail | Microsoft 365 mail pointer ingest (Graph Mail.Read or IMAP OAuth), .eml fallback | core-store, audit-log |
| collector-datto | Datto RMM read-only polling (sites, devices, alerts) | core-store, audit-log |
| collector-cw | ConnectWise Manage read-only polling (tickets, time, agreements), both cloud and on-prem paths | core-store, audit-log |
| collector-calls | Call log import (SMS Backup & Restore XML), manual timer/form, carrier CSV reconciliation | core-store, audit-log |
| classifier | Rules engine, urgency scoring, correlation and dedupe, "why is this red" explanations | core-store |
| board-ui | Ranked list (default), unified timeline, tile grid, client vault, command palette, accessibility | classifier |
| automation-queue | Draft-only runbooks, approval queue, rule replay, approvals bound to rule hash | classifier, audit-log |
| reporting | Monthly client report draft, static HTML/PDF export, onboarding checklist generator | classifier, collector-calls |
| widgets | Opt-in weather/news/clock widgets via isolated allowlisted fetcher | core-store, audit-log |
| extension-seams | Local API contracts for later mobile view, replication, live phone events (all disabled in V1) | core-store |

Build order: core-store -> audit-log -> collector-mail -> classifier -> board-ui (first usable morning screen) -> collector-calls -> collector-datto -> collector-cw -> automation-queue -> reporting -> widgets -> extension-seams.

Rationale: mail plus classifier plus ranked list is the confirmed #1 pain, so it ships first. Datto and CW enrich the same board afterward.
