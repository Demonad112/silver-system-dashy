# Synthetic call fixtures (B07)

Synthetic only. Numbers are in the fictional 555-01xx range; names are placeholders.

| File | What it tests |
|---|---|
| `sms-backup-calls.xml` | SMS Backup & Restore call-log export: 11 calls (in/out/missed/voicemail/rejected, a private `-2` number, one call 45 days old) |
| `sms-backup-calls-newer-app.xml` | Same calls from a "newer app": unknown attributes and elements, one `call` without a date (skipped), one extra call |
| `truncated.xml` | Export cut off mid-write (not well-formed) |
| `sms-backup-messages.xml` | An SMS (not call) export: must be refused |
| `carrier-statement.csv` | Carrier call-detail CSV for the connected calls, Mountain time, one unparseable row (line 4) |

Fixed "now" in tests: 2026-12-05T00:00:00Z.
