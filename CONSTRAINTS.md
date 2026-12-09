# Constraints (quality bar)

Thresholds may only ratchet up. Never lower, suppress or skip to get green.

| Dimension | Bar |
|---|---|
| Build | `dotnet build -warnaserror` clean; no `#pragma warning disable` or suppressions |
| Tests | No skipped, deleted, weakened or quarantined tests |
| Coverage floor (line) | 0% (ratchets up as modules land) |
| Format | `dotnet format --verify-no-changes` clean |
| Vulnerabilities | No High/Critical NuGet packages |
| Secrets | gitleaks clean; no real client data |
| Rules replay accuracy (from B03) | >= 80% |
