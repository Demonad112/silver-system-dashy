---
name: IT console idea refinement
description: Refined idea one-pager + confirmed intent for the offline MSP attention board
---
# Offline MSP Attention Board (working name)

Status: idea refined, intent confirmed by Addy 2026-12-09. Spec NOT yet written; deeper exploration pending in a new thread.

## Problem Statement
How might we give a solo MSP owner one local-only, visual pane over ConnectWise and Datto noise (emails, calls, tasks, reports) that triages, logs and automates, without client data leaving the machine?

## Confirmed Intent
- **Outcome:** Local-only visual "attention board" over ConnectWise (PSA, system of record) and Datto RMM. Ingests alert/ticket/client emails read-only, classifies and highlights by client and urgency, logs calls, runs approved automations, generates monthly reports and new-client onboarding checklists.
- **User:** Addy, solo for v1 (managed IT for trades/small business, Calgary). Multi-tech later.
- **Why now:** Day is emails, calls, Datto/CW noise, manual monthly reporting. Datto's own emails/reports insufficient; automation is the value.
- **Success:** One screen each morning shows what needs attention per client. Call logged in ~10s. Monthly report mostly generated. No client content leaves the machine.
- **Out of scope v1:** replacing ConnectWise/Datto; cloud sync; mobile app; live phone-system integration; multi-user roles; plugin marketplace; AI classification sending content to external APIs (rules + optional local model only).

## Hard Constraints / Decisions
1. Platform: local web app (localhost/LAN) shipped as a single local binary.
2. Offline/local-first; no third-party cloud. Own mail host acceptable.
3. Ingestion read-only: local IMAP pull, watched .eml folder, and/or Outlook rules/scripts, all feeding one pipeline.
4. Data model: pointer-only metadata by default (message ID, client, category, urgency, timestamps); bodies/attachments fetched on demand into memory, never persisted. Optional per-client encrypted cache with auto-expiry. Strict tier = no cache. Subject lines stored encrypted (may contain client names).
5. Audit: separate append-only, hash-chained, encrypted log of every ingest, view, classification and automation action.
6. Calls: (2) manual timer / "log call" form, (1) scheduled Samsung call-log export to a local folder, (3) carrier bill CSV monthly reconciliation. Others (Routines/Tasker, ADB) are optional. Verify method specifics.
7. Automation tiers: (a) highlight/sort; (b) draft ticket/time entry/email for one-click approval; (c) autonomous, opt-in per rule, off by default. Nothing writes to ConnectWise or sends mail without a logged approval.

## Recommended Direction
Collectors feed a local store; the board only reads that store. Config-as-code (YAML in git) per client, runbook-style rules ("if X then draft Y"). Differentiator vs RMM/PSA tools: offline-first, per-client isolation, evidence-grade audit trail, and monthly report generation.

## Variations Considered
Client vault workspaces; collectors-not-integrations; dashboard-as-config; evidence/chain-of-custody mode; runbook-first automation; client-facing static monthly report export; portable appliance (USB/Pi/Mac mini).

## Key Assumptions to Validate
- [ ] Read-only IMAP/.eml gives enough fidelity to classify Datto/CW emails (test on 2 weeks of real mail).
- [ ] Metadata-only meets client privacy expectations (review any client contracts/NDAs).
- [ ] Samsung call-log export to a local target works without cloud (test chosen app and target).
- [ ] ConnectWise has an offline-friendly path for approved writes (API from LAN is still network; confirm what "offline" permits for CW/Datto API calls).
- [ ] Rule-based classification covers ~80% of email noise without an LLM.

## MVP Scope
In: email ingest (IMAP read-only + .eml), rule classifier, per-client board with highlight/urgency, call timer/form, hash-chained audit log, draft-only automations, monthly report draft from logged data.
Out: see Out of scope; no CW writes in MVP beyond exported drafts.

## Not Doing (and Why)
- Replacing CW/Datto: they stay system of record.
- Cloud sync / mobile: breaks the privacy promise.
- Plugin marketplace: focus on 3-4 collectors.
- External-API AI: client content must not leave.

## Open Questions / Deeper-Dive Topics for Next Thread
- Config model and integration surface (CW API, Datto API/emails/reports, Outlook rules, PowerShell/Python scripts, DNS/DoH, network scans, macOS/iOS diagnostics collectors).
- Threat model for the board itself (disk encryption, key management, backups, audit-log tamper evidence, secrets storage for IMAP/CW creds).
- UI/UX: morning triage view, per-client vault, urgency emphasis, keyboard-first flows, accessibility.
- Local classifier options (rules vs small local model) and report generation.
- Outside-the-box: evidence mode/chain of custody as billable service, client-facing static reports, portable appliance, forensic-grade DNS/network collectors.
- Scale: number of clients, mailboxes, devices; when to add multi-tech roles.
