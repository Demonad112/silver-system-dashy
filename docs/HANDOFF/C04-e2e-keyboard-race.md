# Handoff: C04-e2e-keyboard-race

- **Batch:** C04 E2E keyboard navigation race (chore)
- **PR:** [#30](https://github.com/Demonad112/silver-system-dashy/pull/30)
- **Merged commit:** see INDEX after merge
- **Date:** 2026-12-09

## What shipped
- `tests/e2e/BoardE2ETests.cs`, `Keyboard_reaches_every_view_client_palette_and_snooze`: the six key-driven navigations now start `WaitForURLAsync` before the key press. Steps, assertions and timeouts are unchanged.

## Root cause
`app.js` handles `1/2/3`, `Enter` on a row and palette `Enter` by calling `location.assign` inside the keydown handler. That navigation can commit while `PressAsync` is still returning. `WaitForURLAsync` first checks the frame's current URL and then subscribes to navigation events. If the frame URL updates between those two steps, the waiter sees neither and runs out its 30 s.

Evidence: with the test running alone in a fresh process on `main` (12cfbf2), 1 of 15 runs failed. An instrumented copy captured a failure in which the page was already at `/timeline` with `readyState=complete` and a main-frame `navigated` event to `/timeline` had fired, yet the 5 s wait timed out. Warm runs (60 iterations in one process) never failed, which is why CI only hits it sometimes. The TestHost bump (#21) and C03 (#28) do not touch the e2e tests; both were red only from this race.

## Public surface for later batches
- Pattern for e2e navigation waits (D127): `var nav = page.WaitForURLAsync(url); await <action>; await nav;`.

## Decisions made
- D127.

## Deviations from plan
- Ran on the session branch `claude/beautiful-carson-j1uwn5`, not `batch/C04-...`, as in D115.

## Known gaps / follow-ups
- `Only_loopback_requests_and_no_csp_violations_during_a_session` clicks a client link and then waits for the URL. Playwright's `ClickAsync` waits for navigations it starts, so I left it unchanged. If it ever times out the same way, apply the D127 pattern there too.

## Addy actions added
- A-007: delete the stale branches the cloud proxy could not delete, and enable auto-delete of head branches.

## How to verify
```
BOARD_E2E_CHROMIUM=/opt/pw-browsers/chromium-1243/chrome-linux64/chrome \
  dotnet test tests/e2e --filter "FullyQualifiedName~Keyboard_reaches"
```
Locally: 40/40 cold runs alone and 5/5 full-suite runs. `ci` green on #30.
