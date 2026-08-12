# Multiplayer D-3 Attribution Result — R2's Residual Findings, Attributed

**FROZEN on landing** (ledger row 8, plan §14). Edits after the landing commit create a different
analysis; a re-read is a new document. Measured under this preregistration; envelope bounded by
B2-2's one-scene, same-process evidence; the separate-process envelope is UNCLAIMED pending B2-3.

## 0. Provenance

- Evidence: `Artifacts/d-3-prediction-matrix-r2/` (R2, frozen result
  `docs/MULTIPLAYER_D3_B1_RESULT_R2.md`) — 24 counted runs, 8 conditions × 3 reps, read-only.
  No matrix was re-run; no player was rebuilt; nothing under `Assets/` was touched.
- Tool: `Tools/analyze-d3-attribution.py`, stdlib-only, JSON verdict, exit 0/1/2.
  `--self-test` proven **before** the real read: six planted fixtures, every verdict reachable in
  both directions (attributed / residue via unexplained-hard / residue via off-bias softs /
  could-not-run ×3 incl. the zero-event rule). Output archived at
  `Artifacts/d-3-prediction-matrix-r2/attribution.json`.
- Readings pre-registered in plan §14.2 **before** the analyzer ran; the classification bounds
  are constants at the top of the tool.

## 1. VERDICT: `attributed` (exit 0) — both pre-registered readings hold

### 1.1 The hard-snap budget breach is scenario-harness-driven — `unexplained_hard == 0`

Every one of the 371 hard snaps across all 24 runs classifies as scenario mechanics:

| Condition | hard total | connect-burst | placement | settlement | attachment | **unexplained** |
|---|---:|---:|---:|---:|---:|---:|
| clean-20 | 43 | 24 | 12 | 6 | 1 | **0** |
| impaired-20 | 47 | 28 | 13 | 6 | 0 | **0** |
| clean-50 | 47 | 29 | 12 | 6 | 0 | **0** |
| impaired-50 | 45 | 27 | 12 | 6 | 0 | **0** |
| clean-100 | 47 | 29 | 12 | 6 | 0 | **0** |
| impaired-100 | 47 | 28 | 12 | 6 | 1 | **0** |
| clean-150 | 50 | 30 | 14 | 6 | 0 | **0** |
| impaired-150 | 45 | 25 | 12 | 6 | 2 | **0** |

- **connect-burst** (t < 2 s): the B1 spawn placement (~1,330–1,350 m) plus its zero-magnitude
  `rollback_history_exhausted` follow-ups — M4b's known soft-window analogue, hard here because
  the placement magnitude is a teleport.
- **placement** (> 100 m): the course setup (~450–480 m) and the course→combat reposition
  (~1,380–1,580 m), 2 per client per run — R2 §9's "maxima are the §2 spawn placements",
  confirmed per-event.
- **settlement**: exactly 6 per condition (deterministic count — fixed scenario geometry), the
  15.5–15.7 m snaps within 2 s after the combat reposition. This is R2's constant p50 = 15.54 m:
  the median hard snap IS the settlement class, which is why it could not move with RTT.
- **Zero hard snaps attributable to in-course misprediction, in any condition.**

**Reading:** the `hard_snaps_per_ten_player_minutes` breach (~80 vs ceiling 1.0) measures the B1
harness's teleports, not the prediction loop. The budget row stays as written; it is re-read
against gameplay-shaped evidence (no scenario teleports, or a teleport-aware harness) in a later
bundle. **The budget is not adjusted and the scenario is not edited by this row.**

### 1.2 The soft-velocity stream is dominated by a one-tick jet-thrust bias

Derived target: one 60 Hz tick of Light-armor jet acceleration,
|Δv| = `jetThrust` 26 × √(1 + 0.75²) / 60 = **0.541667 m/s**
(`Assets/Resources/Data/Armors/Light.asset:24,26`). The soft-velocity threshold is 0.5 m/s
(`SandboxSimulationSessionInstaller.cs:151`) — the bias sits 8% above it. The gravity-only
analogue (9.81/60 = 0.163 m/s) is sub-threshold and therefore silent.

Fraction of velocity softs within ±0.02 m/s of the target, per condition:
clean-20 **0.746** · impaired-20 **0.751** · clean-50 **0.754** · impaired-50 **0.749** ·
clean-100 **0.769** · impaired-100 **0.719** · clean-150 **0.770** · impaired-150 **0.764** —
all ≥ the pre-registered 0.6 floor. Structure corroborates: chains of consecutive-tick
corrections ride sustained jetpack burns (longest observed 95 ticks, clean-20-01 client-1,
detached climb, speed 51→82 m/s, magnitude locked 0.536–0.542); singletons pair with short taps.

**Reading:** the compared server and predicted states are systematically ONE TICK apart under
sustained acceleration. The ~4/s clean soft rate and §6's D2 (RE-PIN INSUFFICIENT) are downstream
of this bias: the position-soft population (p50 ≈ 0.28 m vs 0.25 m threshold) is consistent with
its integral at speed, **stated as consistent-with, not attributed** — position attribution rides
on the fix row's before/after, not on this read.

### 1.3 Ambient: the duplicate-rejection ratio is a constant 2.998 in all 24 runs

`command_duplicate` rejections per accepted command = 2.998 in every run of every condition — an
exact 4× send: each command is transmitted four times and the ingress accepts one. The constancy
across impairment classifies it as **deliberate send-side redundancy** (loss-robustness), not a
defect. Reported for the record; no doc line naming the 4× was located — a one-line pin in the
send path's doc is owed by whoever owns it next. Not touched by this row.

## 2. What this result does NOT claim

- **No fix is chosen here.** The one-tick offset's mechanism (send-side sampling tick, addressing
  off-by-one, or replay boundary) is row 8b's to locate at file:line and to pin with a failing
  test before any change. §14.4's refusal stands: a fix proposed from an unfrozen attribution is
  the failure this lane exists to prevent.
- **The off-band velocity residue (23–28%) is uncharacterized.** p95 magnitudes reach ~1.8 m/s;
  whether it is drag interaction on the same bias, energy-fraction partial burns, or a second
  mechanism belongs to row 8b's before/after comparison.
- **No threshold, budget, or tuning value moves.** 0.25 m stays PROVISIONAL (R2 §4's D2 stands);
  0.5 m stays where it is; the hard-snap budget row is unedited.
- **The server-boot freeze** (R2 attempt 1) remains its own filed task — untouched here.
- Same envelope sentence as every D-3 result: measured under this preregistration; envelope
  bounded by B2-2's one-scene, same-process evidence; separate-process envelope UNCLAIMED
  pending B2-3.
