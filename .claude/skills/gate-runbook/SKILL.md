---
name: gate-runbook
description: Which Tarsiege gates a change class must pass before it counts as done, with exact commands and exit-code meanings. Use before claiming any change complete, and to decide which checks a diff requires.
---

# Tarsiege gate runbook

Exit-code convention everywhere: **0 pass · 1 fail · 2 could-not-run — and 2 is a
failure, never a skip.** Every gate with fixtures must fail its planted fixture before
its pass counts (`--self-test` first when in doubt).

## Change class → required gates

| You touched | Run |
|---|---|
| `Assets/Scripts/Simulation*/**` | `Tools/check-simulation-boundary.sh --self-test && Tools/check-simulation-boundary.sh` + `Tools/boundary/boundary check` + EditMode Simulation tests (mcp-validation skill) |
| `Runtime/**` or `Networking/**` | `Tools/boundary/boundary check` (ratchet: total must stay ≤ baseline; a bundle that raises a count has failed) + EditMode/PlayMode via mcp-validation |
| `Assets/Scripts/Editor/Build/**` (forges) | Re-run the affected forge (`Tools/forge.sh <step>` or MCP `tarsiege_forge_run`) + smoke (`Tools/unity-batch.sh RunSmoke` batch, or in-editor when you hold the lease) |
| Content (`Resources/Data`, prefabs, specs) | Affected forges → smoke → `python3 Tools/content/tsv_lint.py` + `python3 Tools/content/sync_doctor.py` |
| Protocol surface (messages, enums, `SimulationConfig` layout, codec sizes) | A2-006 fires: version bump + new goldens required. Goldens are **human-blessed** (deny-listed) — STOP and hand to the user |
| a2 TSV inventories | Append-only via `python3 Tools/content/id_alloc.py`; then `tsv_lint.py`; never renumber existing rows |
| Anything with generated docs/numbers | `Tools/generate-status.sh --check` |
| Test expectations | reddiff must be `SAME`/`IMPROVED`; new red ⇒ `expected-failures.tsv` row with reason + expiry in the same change |

## Gate quick reference

```bash
Tools/boundary/boundary check            # Roslyn ratchet vs baseline.json (SIM001-007)
Tools/check-simulation-boundary.sh       # rg A2 gate; run --self-test first
Tools/release/check-server-strip.sh      # R2 ratchet (13 accepted; --no-baseline = honest red)
python3 Tools/release/gate_ledger.py     # 63-gate release rollup
Tools/generate-status.sh --check         # STATUS.generated.md drift
python3 Tools/content/tsv_lint.py        # governed TSV schemas
python3 Tools/content/sync_doctor.py     # weapon touchpoint consistency
python3 Tools/testledger/reddiff.py --mode EditMode   # red-set verdict
```

After running gates, cache the results for state-of-world:
write `{gate: {verdict, at}}` JSON to `.claude/session-state/gates.json`.

## What the local loop cannot prove

Host-mode editor evidence is **developer convenience, never evidence** for
server-authority claims; two-process/soak/CI lanes own those
(`Tools/smoke-two-process.sh`, `Tools/soak-multiplayer.sh`).
