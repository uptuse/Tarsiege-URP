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
| `Assets/Scripts/Simulation*/**` | `RG=Tools/session/rg-shim.sh Tools/check-simulation-boundary.sh --self-test && RG=Tools/session/rg-shim.sh Tools/check-simulation-boundary.sh` + `Tools/boundary/boundary check` + EditMode Simulation tests (mcp-validation skill) |
| `Runtime/**` or `Networking/**` | `Tools/boundary/boundary check` (ratchet: total must stay ≤ baseline; a bundle that raises a count has failed) + EditMode/PlayMode via mcp-validation |
| `Assets/Scripts/Editor/Build/**` (forges) | Re-run the affected forge (`Tools/forge.sh <step>` or MCP `tarsiege_forge_run`) — **verify the emitted asset, not the log** — + smoke (`Tools/unity-batch.sh RunSmoke` batch, or in-editor when you hold the lease). Touched `forge-graph.tsv` or `PipelineSteps.Table`? also `python3 Tools/content/tsv_lint.py`, and hand-check the Table→graph direction: **no gate covers it** |
| Content (`Resources/Data`, prefabs, specs) | Affected forges → smoke → `python3 Tools/content/tsv_lint.py` + `python3 Tools/content/sync_doctor.py` |
| Protocol surface (messages, enums, `SimulationConfig` layout, codec sizes) | A2-006 fires: version bump + new goldens required. Goldens are **human-blessed** (deny-listed) — produce a staged apply script, see *Blessing ritual* below |
| Trace events / reason codes (`Runtime/Net`) | `python3 Tools/evidence/registry.py` (fail-closed over `trace-events.tsv`, `reason-codes.tsv`, `bandwidth-budget.tsv`) + `NdjsonTraceTests` |
| a2 TSV inventories | Append-only via `python3 Tools/content/id_alloc.py`; then `tsv_lint.py`; never renumber existing rows |
| Movement tunables (`Runtime/Movement/**` public fields, armor rows) | `python3 Tools/movement/unused_tunables.py` — exit 1 names any knob the GAME no longer reads. A `severity: regression` row means a field only a TEST still reads: the behaviour was deleted and the test was blessed red for it. Ran against `HEAD 9bfd0342` it names `jetVerticalSoftCap`, which is exactly how the glide-jet clamps went missing for two weeks (F0060) |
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
python3 Tools/movement/unused_tunables.py  # movement knobs the game stopped reading
python3 Tools/testledger/reddiff.py --mode EditMode   # red-set verdict
```

After running gates, cache the results for state-of-world:
write `{gate: {verdict, at}}` JSON to `.claude/session-state/gates.json`.

## Blessing ritual — how a deny-listed file legitimately changes

Goldens, protocol history, and `*-baseline.tsv` are mechanically blocked from agent edits. The
deliverable is **not** "stop and nag": it is a reviewed, git-scoped, **self-refusing staged apply
script** the user runs. Running it *is* the human blessing. Worked examples:
`Tools/session/apply-c4-freeze.sh` (protocol v2 freeze) and `Tools/session/apply-v3-history.sh`.

Structure, in order:

1. **Header states the approval** — who reviewed it, when, and where the review record lives.
2. **Freshness pin, first and hard.** Recompute the surface (`check-simulation-boundary.sh
   --print-fingerprint`) and compare against `EXPECT_PRE_FP` / `EXPECT_PRE_SHA` constants baked in
   at review time. If anything moved: print `{"verdict":"void", …}` and **exit 2 without writing**.
   Cross-check an independent invariant too (e.g. `SimulationProtocol.Version` is still what the
   review assumed).
3. **Perform only the one deny-listed act**, scoped to the named files, nothing else.
4. **Post-verify** against `EXPECT_POST_FP` / `EXPECT_POST_SHA`; on mismatch say `void` and tell the
   user to restore from git and re-review.
5. **JSON verdict on stdout**, exit 0/1/2. Support `--check` (dry-run) where practical.

**A script without the freshness pin launders an unreviewed tree through a reviewed-looking
wrapper — that is worse than no script.** The pin is the whole mechanism, not a nicety.

## What the local loop cannot prove

Host-mode editor evidence is **developer convenience, never evidence** for
server-authority claims; two-process/soak/CI lanes own those
(`Tools/smoke-two-process.sh`, `Tools/soak-multiplayer.sh`).
