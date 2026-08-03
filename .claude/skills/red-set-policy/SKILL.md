---
name: red-set-policy
description: Tarsiege test red-set governance — when a failing test is acceptable, how to read reddiff verdicts, how to bless or retire expected failures. Use whenever tests fail or before changing expected-failures.tsv.
---

# Red-set policy

The known-red set is DATA (`Tools/testledger/expected-failures.tsv`), not prose.
Verdicts come from `python3 Tools/testledger/reddiff.py --mode <EditMode|PlayMode>`
after recording a run with `ledger.py`.

## Verdicts

- `SAME` / `IMPROVED` → proceed. `IMPROVED` with `unexpected_green` rows → remove
  those rows in the same change (a row whose test now passes is debt).
- `REGRESSED` (exit 1) → a `new_red` or `expired_red` exists. Options, in order:
  1. Fix the test/code (default).
  2. Bless WITH JUSTIFICATION: `reddiff.py --bless --reason "<root cause>"
     --owner <lane> --expiry <YYYY-MM-DD>` — never bless without understanding
     the failure; the reason must name a cause, not a symptom.
- Expired rows still failing = REGRESSED by design: debt may not rot silently.
  Either fix, or consciously extend the expiry with a fresh reason.

## Rules

- A new red without a row in the SAME change is never acceptable.
- Never report green from: a filter that matched zero tests (`counts.py` guards
  this), a `clear_stuck` job, or a gate that exited 2.
- PlayMode calibration debt (2026-08-02): the 18 bare-rig reds are NOT yet
  seeded — first PlayMode ledger run, bless the exact ids with reason
  "bare-rig fixtures not migrated to explicit ISimWorldQuery binding".
- Trends: `burndown.py` (ageing), `flaky.py` (same-SHA flips → quarantine
  candidates, never silent retries).
