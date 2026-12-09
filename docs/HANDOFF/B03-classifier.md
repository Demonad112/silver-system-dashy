# Handoff: B03-classifier

- **Batch:** B03 Classifier + replay harness + synthetic corpus
- **PR:** https://github.com/Demonad112/silver-system-dashy/pull/11
- **Merged commit:** squash of the B03 PR
- **Date:** 2026-12-09

## What shipped
- `Board.Rules`: YAML rule loader (`RuleSetLoader`), `RuleEngine` (score + `Level` + `Explanation`), `Correlator` (client + device + time window -> `IncidentThread`), replay (`CorpusIo`, `ReplayRunner`, `ReplayReport`), `ConstraintsReader`.
- `rules/default/*.yaml`: thresholds, Datto, ConnectWise, mail (urgent/outage/security wording, client keywords, VIP senders, device names, bulk/automated suppression), aging and VIP-client modifiers.
- `tools/CorpusGen` + `testdata/corpus/`: 14 days, 4,200 synthetic pointer events (300/day incl. 3 correlated incidents/day), 20 synthetic clients, deterministic seed 20261123. Subjects are synthetic text only; no bodies, addresses or URLs.
- `src/Board.Cli`: `rules replay --corpus <dir> [--rules <dir>]` prints accuracy, confusion matrix, per-rule hits, unused rules, sample misses; exit 1 under the bar.
- Tests (`tests/Board.Rules.Tests`, 65 total): loader validation, hash stability, table-driven engine cases, explanation snapshot, correlation fixtures, corpus determinism/drift, replay gate, red-has-reason, CLI exit codes.

## Result
Replay on the committed corpus: **96.05%** (4,034/4,200) against the 80% bar in `CONSTRAINTS.md`. 100% of reds carry a rule id and reason. Corpus labels come from the generating scenario, not from the rules.

## Public surface for later batches
- `RuleSetLoader.LoadDirectory("rules/default")` -> `RuleSet` (`RuleHash` for B10 approval binding).
- `new RuleEngine(ruleSet, observer?)`; `Classify(Event, ClientContext?, asOf)` -> `Classification(Level, Score, Explanation, RuleHash)`.
- `ClientContext` is built from `ClientConfig` (vip, keywords, `vip_senders` as sender hashes, `device_aliases`); no adapter exists yet (B04/B06 composition).
- `new Correlator().Correlate(classifiedEvents, ctxLookup)` -> `IncidentThread` (Level, Score, Reason, Sources).
- `IClassificationObserver` is the audit seam: B02/B04 should implement it to write one audit entry per classification.

## Decisions made
D26-D32 in `docs/DECISIONS.md`.

## Deviations from plan
- No migration used (range 0100-0149 free): classifications are computed, not persisted, in B03.
- Audit logging of classification is a seam only (`IClassificationObserver`); B04 composition root wires it to `IAuditLog`.

## Known gaps / follow-ups
- Corpus and rules were written by the same author, so 96% is optimistic against real mail. The first two weeks of real data should be replayed (ADDY-ACTIONS) and rules tuned; the 80% bar still applies to the committed synthetic corpus.
- Sender VIP matching expects salted sender hashes from collectors (D9); the salt/hash function belongs to B05.
- Persisting classifications and wiring `AddBoardRules` DI is for B04/B06.

## Addy actions added
None.

## How to verify
`dotnet run --project src/Board.Cli -- rules replay --corpus testdata/corpus` (exit 0, PASS); `dotnet test`. Regenerate: `dotnet run --project tools/CorpusGen -- --out testdata/corpus` (output must be byte-identical; a test enforces it).
