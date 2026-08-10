# Multiplayer D-3 Matrix Result — Owner Prediction Under Latency

> Measured under this preregistration; envelope bounded by B2-2's one-scene, same-process evidence; the separate-process envelope is UNCLAIMED pending B2-3.

**FROZEN ON WRITING** (preregistration §12). Numbers, not narrative. Written 2026-08-10 from
`Artifacts/d-3-prediction-matrix/` — the only run of this preregistration.

## 1. Provenance

| | |
|---|---|
| Preregistration | `docs/MULTIPLAYER_D3_PREREGISTRATION.md`, `prereg_sha256` `9e5f0d04c1a88a367f2949827657f5722ea91a9717ae58e05f77c8078869b401`, hashed before run 1 |
| Commit | `ae88b81119d2`, branch `claude/hud-playtest-fixes`, **dirty: true (783)** — user-owned asset/presentation WIP, recorded not laundered |
| Executable | `04b6133a…e176b2a3` (built 2026-08-09 13:05, post-M5), identical across all 27 runs |
| Protocol version | **10**, read from `SimulationProtocol.Version` in source; pinned in all 81 traces, agreement-first order |
| Surface fingerprint | **`c84c03cf571ad49e` (414 lines)** — measured byte-identical to the M0 seed **before run 1 and again after analysis** (`Artifacts/d3b-surface/`); D-3b's zero-atom pledge held through M6 |
| Window | 2026-08-10T02:08:22Z → 02:34:55Z |
| Harness verdict | `passed`; analyzer verdict **`measured`** (exit 0); calibration gate passed; **27/27 runs `collected`** — zero `failed`, zero `shutout`, partial: false |
| Census | 3 calibration + 8 conditions × 3 repetitions × 2 clients = **48 counted client-condition samples**, all present |

## 2. THE HEADLINE FINDING — the exhausted-snap loop is an absorbing state

**Owner prediction is dead for essentially the entire matrix, in every condition including
clean-20, by a mechanism the matrix diagnosed exactly.** This is a defect in the landed 4b
reconciliation, surfaced by measurement, reported per §9's prohibition — nothing was tuned,
widened, or retried.

**The mechanism, with cites:**

1. A hard snap calls `_history.Reset()` (`OwnerPredictionController.cs:695` — §C5 pairs the
   resets deliberately: "after a snap there is nothing replayable to converge from").
2. After a reset, history regrows one entry per tick; its **oldest** retained sequence is the
   **newest** authored.
3. `OwnerCorrection.LastAcceptedSequence` (Q) trails the newest authored sequence by the
   wire+apply delay — **measured on clean-20 loopback: lag 4–8, mode 7, never ≤ 0**
   (distribution over 3,289 corrections: 7×2886, 8×197, 6×110, 5×95, 4×1).
4. `≤`-addressing therefore finds no entry ≤ Q until history has regrown ≥ lag ticks — but
   OQ-B1's **unconditional 60 Hz** stream delivers the next correction after ONE tick, it
   resolves exhausted (`historyHolds` false), rung 1 snaps, and the snap resets history again.
5. Rung 1 is therefore **absorbing**: one hard snap ⇒ exhausted-snap at 60 Hz forever, each at
   ~0.000 m magnitude (the motor is server-adopted every tick — a server-follower, §C15.1's
   prediction gone).

**What engages the latch.** The B1 scenario's authoritative spawn placement produces one
guaranteed hard snap per client (first `correction_applied`: tick 99, `rollback_history_exhausted`,
magnitude **1326.70 m**; per-condition maxima 1508–1679 m are the same arena placements). M4b's
sandbox evidence never engaged it — its connect burst produced four **soft** blends (no reset),
then rung-0 quiescence; the loop was latent, not absent.

**Corroboration by inversion.** Impairment *improves* prediction health: `applied_over_received`
is 0.96–0.99 clean but **0.12 at impaired-20** — packet loss opens correction-free gaps ≥ lag
ticks, history regrows, addressing resolves, rung 0 returns. A signature only this mechanism
predicts.

**Disposition.** The fix is Runtime code (snap-arm history seeding, or post-reset addressing
amnesty) and is **NOT M6's** — M6 pre-declares `Tools/**` and `docs/**` only. Owed to a new
pre-declared D-3b row or successor bundle, with this result as its evidence. Structural note for
that owner: the M5-scoped eviction call sits on the replay arm; the snap arm's reset is the §C5
pairing at `:689-697`.

## 3. Per-condition table

Aggregates over 6 client samples per condition. `a/r` = applied over received-accepted.
`rhx` = `rollback_history_exhausted`. All `correction_sequence_mismatch` = **0** (the OTHER
accounting rung stayed zero everywhere).

| Condition | recv | a/r | soft | hard | rhx | pos/vel/att thr | depth | hard p50/p95/max (m) | latency p95 ms (bound) |
|---|---:|---:|---:|---:|---:|---:|---:|---|---:|
| clean-20 | 19419 | 0.964 | 0 | 18723 | 18723 | 0/0/0 | 0 | 0.0 / 0.007 / 1550.7 | 17.5 (70) |
| impaired-20 | 19419 | 0.121 | 1401 | 939 | 918 | 688/734/0 | 0 | 0.0 / 0.0 / 1621.9 | 15.3 (70) |
| clean-50 | 19419 | 0.947 | 0 | 18391 | 18391 | 0/0/0 | 0 | 0.0 / 0.023 / 1616.7 | 27.1 (100) |
| impaired-50 | 19414 | 0.182 | 1130 | 2409 | 2389 | 681/469/0 | 0 | 0.0 / 0.865 / 1679.3 | 23.2 (100) |
| clean-100 | 19439 | 0.988 | 0 | 19203 | 19203 | 0/0/0 | 0 | 0.0 / 0.004 / 1620.4 | 8.4 (150) |
| impaired-100 | 19431 | 0.526 | 256 | 9957 | 9932 | 249/15/4 | 13 | 0.0 / 0.768 / 1513.0 | 14.9 (150) |
| clean-150 | 19460 | 0.824 | 193 | 15842 | 15839 | 56/140/0 | 0 | 0.0 / 0.009 / 1616.6 | 16.9 (200) |
| impaired-150 | 19493 | 0.317 | 386 | 5792 | 5724 | 338/83/0 | 33 | 0.0 / 1.324 / 1508.5 | 14.7 (200) |

The receive rate is ~60/s in every condition (recv ≈ 19.4k over ~324 s of summed client
windows): **OQ-B1's unconditional 60 Hz contract is measured as delivered**, clean and impaired
alike. The `message_type 5` ledger cell moves from allocated-by-contract to measured.

## 4. The §6 soft-position decision — branch taken: **D3, CONFIRMED**

The preregistered rule, evaluated on `M_clean` (soft `correction_position_threshold` corrections
from counted clean conditions): **n = 53** (≥ 30, D4 does not fire), **p05 = 0.258 m**,
p50 = 0.296 m, p95 = 1.551 m; clean soft-position rates: clean-20/50/100 = 0.0/s,
clean-150 = 0.593/s — no clean condition exceeds 2.0/s.

- D4 no (53 ≥ 30) · D1 no (p05 0.258 < 0.50) · D2 no (no clean condition over budget) →
  **D3: the data CONFIRMS 0.25 m as measured-supported; the site's PROVISIONAL label is
  discharged for the soft-position value only.**

**Context the branch's number does not carry, stated per §5.6's censoring discipline:** 53 of the
56 qualifying corrections come from clean-150 (clean-20/50/100 produced zero soft corrections —
their streams were wholly the §2 loop). The rule was fixed before data and its branch stands as
written; a re-measure after the §2 defect is repaired is the trustworthy re-pin, and the
composition-root literal is in any case **not moved by M6** (§6: "M6 measures and records; a later
bundle moves the number").

## 5. OQ-1 tripwire 1 — quiet

Clustering ratios per condition: 0.90–1.29 (clean-20 0.982, impaired-150 1.287); exposure
0.14–0.19; `correction_attachment_threshold` count: **0 in seven conditions, 4 at impaired-100**.
No attach-edge clustering signal. A counter, not a gate; reported as found. (Read in §2's light:
a stream dominated by the loop clusters on nothing — the tripwire's next read should follow the
fix.)

## 6. OQ-4 degraded state — never entered

`prediction_history_overflow`: **zero reports, zero dropped, in all 48 samples**;
`unacked_ticks` max 0. The degraded state was never entered — expected, since the loop resets
history far below capacity, and (impaired) acks kept flowing. **A number, not a threshold.**

## 7. Superseded corrections — lower bound

`superseded_lower_bound = 0` in every condition (accepted receives ≈ client ticks; e.g. clean-20:
19,419 vs 19,477). **Zero means not proven nonzero, never proven zero** (§5.4's mandated words).

## 8. `impaired-150` — observed vs the §9 preregistered expectation

| §9 expected | Observed |
|---|---|
| Command-window shutout (B1: 421 accepted, all phase 0; 23,755 `command_stale`) | **DID NOT RECUR** — all 3 repetitions `collected`, phase-1/2 commands accepted, latency measured 14.7 ms p95 |
| `rollback_history_exhausted` dominating | Yes — 5,724 of 6,178 — but by §2's loop, **not** by the §9 Q-stall mechanism, and it dominates clean conditions too |
| Hard snaps over soft blends | Yes (5,792 vs 386) |
| `applied_over_received` rising toward 1 | **Opposite** — 0.317, the second-lowest of the grid (§2's inversion) |
| OQ-4 degraded state entered at 128 | **Not entered**, unacked max 0 |

Three of five elements diverge. Per §9, **a finding to report, not a reason to adjust the run**.
The shutout's non-recurrence is consistent with D-3 M2's measured `FutureTicks` 8→12 retune
(landed after B1's replacement matrix) — *candidate* explanation, not claimed; the B1 harness
itself was not re-run.

## 9. Budgets — reported against, never gating (§8)

All eight conditions breach `hard_snaps_per_ten_player_minutes` (1.0) and
`hard_correction_metres` (2.0 — maxima are the §2 spawn placements); impaired-20/50 additionally
breach `soft_corrections_per_second` (2.0). `input_motion_latency_p95` is **within its B1 bound
in all eight conditions**. Every breach is a measurement of §2's defect signature, none is a
verdict; `accounting_rung_nonzero` flagged in all eight conditions, wholly `rollback_history_exhausted`
(`correction_sequence_mismatch` zero everywhere).

## 10. What this result does NOT claim

- **No separate-process attachment envelope** — §0's sentence; B2-3 does not exist in the tree.
- **No tombstone-window re-pin.** OQ-B8's 32-tick window stands PROVISIONAL-OVERPROVISIONED;
  the clean-link sequence lag (4–8) is an observation, but a stream dominated by §2's loop is
  not the envelope measurement OQ-B8 named. Re-measure after the fix.
- **No latency-conditioned prediction quality claim.** The §2 loop precedes latency: the grid
  measured the defect, which is what a matrix with no pass threshold is for.
- **No claim that `impaired-150`'s B1 shutout is fixed** — §3.7/OQ-4's reading stands; the B1
  harness was not re-run and the non-recurrence here has a candidate, not a cause.
