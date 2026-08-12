# Multiplayer D-3 Matrix Result R2 — Owner Prediction After the Row-6b Fix

> Measured under this preregistration; envelope bounded by B2-2's one-scene, same-process evidence; the separate-process envelope is UNCLAIMED pending B2-3.

**FROZEN ON WRITING** (preregistration §12). Numbers, not narrative. Written 2026-08-12 from
`Artifacts/d-3-prediction-matrix-r2/` — the second run of this preregistration, pre-declared by
FINGERPRINT_LEDGER row 6b; the first is `MULTIPLAYER_D3_B1_RESULT.md` (R1, frozen, stands as
written for its data).

## 1. Provenance

| | |
|---|---|
| Preregistration | `docs/MULTIPLAYER_D3_PREREGISTRATION.md`, `prereg_sha256` `9e5f0d04c1a88a367f2949827657f5722ea91a9717ae58e05f77c8078869b401` — **byte-identical to R1's**, hashed before run 1 |
| Commit | `19461f695b23`, branch `claude/hud-playtest-fixes`, **dirty: true (825)** — user-owned asset/presentation WIP, recorded not laundered. Contains the row 6b fix (`a8b4e1e`) |
| Executable | `87f48e22…3c69051` (built 2026-08-12, release, in-editor `BuildPipeline.BuildPlayer` with PlayerBuilder's exact pinned options — single sandbox scene, Player subtarget, `BuildOptions.None`; `boot.config` carries no development markers), identical across all 27 runs |
| Protocol version | **10**, read from `SimulationProtocol.Version` in source; pinned in all 81 traces, agreement-first order |
| Surface fingerprint | **`c84c03cf571ad49e` (414 lines)** — measured byte-identical **before run 1 and again after analysis** (`Artifacts/d3b-surface-r2/`, `cmp` clean); D-3b's zero-atom pledge held through row 6b |
| Window | 2026-08-12T13:17:39Z → 13:44:45Z |
| Harness verdict | `passed`; analyzer verdict **`measured`** (exit 0); calibration gate `measured`; **27/27 runs `collected`** — zero `failed`, zero `shutout`, partial: false, missing conditions: none |
| Census | 3 calibration + 8 conditions × 3 repetitions × 2 clients = **48 counted client-condition samples**, all present |

**Attempt disclosure — this is the grid's second attempt, and the first is preserved.**
Attempt 1 (`Artifacts/d-3-prediction-matrix-r2-attempt1/`, same binary, same prereg hash) collected
18/24 counted runs plus 3/3 calibration, then failed at `clean-150` repetition 1: the **server's
authoritative simulation froze at tick 1 from boot** (every `command_budget` event `tick:1`,
`granted_ticks:1`, `stalled_arrivals` → 3,192 over 56 s) while NGO connected both clients and armed
the scenario. Downstream: 412 `command_future`, 6,357 `command_byte_limit`, zero corrections sent,
`session_end reason=client_incomplete`, server exit 6 — the frozen-authority storm documented at
`PlayerCommandIngress.cs:71-100`. The server runs unimpaired in every condition; the freeze is a
**condition-independent boot race** (1 of 22 server boots in attempt 1, 0 of 9 in attempt 2), a
counted failure per §11, reported as a defect finding, not fixed here. A harness defect surfaced
with it: a failed repetition gets no `run.json`, so DEVIATION 1's promised partial analysis exits
`could_not_run` (`missing: …/clean-150-01/run.json`) instead of analyzing the 18 collected runs.
Both attempts are disclosed here; nothing from attempt 1 is counted, and no harness file was edited
between attempts. §8 declares no pass threshold, so there was no "green" a re-run could select for.

## 2. THE HEADLINE FINDING — the absorbing exhausted-snap loop is DISSOLVED

**R1's §2 defect does not recur anywhere in the grid.** Row 6b's anchored re-record (harvest
in-flight `(command, sequence)` pairs before the snap arm's `Reset`, re-drive through `Replay`'s
seam, `Append` under harvested sequences) was chartered to break the latch; the matrix measures it
broken, in every condition including the spawn placements that engaged it in R1:

| Signature | R1 (clean-20) | R2 (clean-20) |
|---|---:|---:|
| hard snaps | 18,723 | **43** |
| `rollback_history_exhausted` | 18,723 | **24** |
| `applied_over_received` | 0.964 (server-follower) | **0.068** (rung 0 answers) |
| soft blends | 0 | 1,280 |
| threshold-reason corrections (pos/vel) | 0/0 | 546/752 |

The B1 spawn placement still produces its guaranteed first hard snap per client (hard max
1,383–1,579 m across conditions — R1's same arena placements) — and it no longer latches: the
`rollback_history_exhausted` count is now **24–30 per condition** (≈ 1–2 per client per ~54 s
window, each resolving), not the correction stream's entire tail. R1's inversion signature is gone:
impaired a/r (0.064–0.067) is now indistinguishable from clean (0.065–0.069).

**Prediction health is condition-invariant across RTT 20→150, clean and impaired**: a/r 0.064–0.069,
soft 1,201–1,287, hard 43–50, receive rate 59.91/s everywhere. The correction stream is now driven
by gameplay divergence (position/velocity thresholds), not by transport.

## 3. Per-condition table

Aggregates over 6 client samples per condition. Columns as R1 §3. `a/r` = applied over
received-accepted. `rhx` = `rollback_history_exhausted`. All `correction_sequence_mismatch` = **0**;
all `rollback_depth_exceeded` (depth) = **0** (R1 measured 13/33 at impaired-100/150).

| Condition | recv | a/r | soft | hard | rhx | pos/vel/att thr | depth | hard p50/p95/max (m) | latency p95 ms (bound) |
|---|---:|---:|---:|---:|---:|---:|---:|---|---:|
| clean-20 | 19379 | 0.068 | 1280 | 43 | 24 | 546/752/1 | 0 | 15.54 / 1384.0 / 1543.2 | 16.9 (70) |
| impaired-20 | 19370 | 0.064 | 1201 | 47 | 28 | 428/792/0 | 0 | 15.54 / 1375.6 / 1383.0 | 16.8 (70) |
| clean-50 | 19391 | 0.065 | 1214 | 47 | 29 | 488/744/0 | 0 | 15.54 / 1375.2 / 1579.3 | 16.9 (100) |
| impaired-50 | 19383 | 0.065 | 1218 | 45 | 27 | 479/757/0 | 0 | 15.54 / 1390.0 / 1551.2 | 16.7 (100) |
| clean-100 | 19421 | 0.069 | 1287 | 47 | 29 | 494/811/0 | 0 | 15.54 / 1486.3 / 1523.8 | 14.7 (150) |
| impaired-100 | 19424 | 0.067 | 1244 | 47 | 28 | 464/798/1 | 0 | 15.54 / 1389.2 / 1549.7 | 16.9 (150) |
| clean-150 | 19389 | 0.066 | 1230 | 50 | 30 | 452/798/0 | 0 | 15.54 / 1366.9 / 1468.4 | 8.6 (200) |
| impaired-150 | 19393 | 0.066 | 1239 | 45 | 25 | 481/776/2 | 0 | 15.54 / 1370.1 / 1400.6 | 20.2 (200) |

Receive rate is 59.91/s in every condition: **OQ-B1's unconditional 60 Hz contract is measured as
delivered again**, now with a live prediction loop consuming it. Hard-magnitude p50 is **15.54 m in
all eight conditions** — a fixed scenario magnitude (consistent with a course/respawn placement),
reported as observed and not attributed here.

## 4. The §6 soft-position decision — branch taken: **D2, RE-PIN INSUFFICIENT**

The preregistered rule on `M_clean` (soft `correction_position_threshold` corrections from counted
clean conditions): **n = 1,908** (R1: 53), p05 = 0.252 m, p50 = 0.281 m, p95 = 0.851 m; clean
soft-rates 3.75–3.97/s — **every clean condition exceeds the 2.0/s budget**.

- D4 no (1,908 ≥ 30) · D1 no (p05 0.252 < 0.50) · **D2 yes** (rate over budget in all four clean
  conditions AND p50 0.281 < 0.50). Counterfactual re-thresholding: at 0.50 m the clean rates are
  2.39–2.61/s; at 1.00 m, 2.35–2.55/s — **neither ladder value reaches ≤ 2.0/s in every clean
  condition**. Outcome, in the prereg's mandated words: **`RE-PIN INSUFFICIENT — the rate is not a
  threshold problem`** — a finding about the reconciliation path, not a number.
- 0.25 m therefore **remains PROVISIONAL**. R1's D3-CONFIRMED stands as written *for R1's data*,
  and R1 §4 itself pre-registered this re-read: "a re-measure after the §2 defect is repaired is
  the trustworthy re-pin." The trustworthy re-measure selects no value: with prediction actually
  live, the soft stream is dominated by corrections the ladder cannot suppress (velocity-threshold
  corrections, 744–811 per condition, outnumber position everywhere and are outside §6's
  counterfactual by construction).

## 5. OQ-1 tripwire 1 — quiet

Clustering ratios 1.01–1.36 (clean-20 1.357, clean-100 1.008); exposure 0.037–0.057;
`correction_attachment_threshold` count 0–2 per condition (five conditions zero). No attach-edge
clustering signal. A counter, not a gate; this is the post-fix read R1 §5 asked for, and it is
quiet on a stream no longer dominated by the loop.

## 6. OQ-4 degraded state — never entered

`prediction_history_overflow`: **zero reports, zero dropped, in all 48 samples**; `unacked_ticks`
max 0; capacity 128 untouched. **A number, not a threshold.**

## 7. Superseded corrections — lower bound

`superseded_lower_bound = 0` in every condition (accepted receives ≈ client ticks). **Zero means
not proven nonzero, never proven zero** (§5.4's mandated words).

## 8. `impaired-150` — observed vs the §9 preregistered expectation

All 3 repetitions `collected`; no command-window shutout (B1's 421-accepted signature absent for
the second consecutive matrix); latency measured 20.2 ms p95 against a 200 ms bound; a/r 0.066 —
neither §9's "rising toward 1" nor R1's inversion, because the mechanism both readings measured is
gone. `rollback_history_exhausted` does **not** dominate (25 of 1,284 applied). Per §9: findings to
report, no adjustment made. The attempt-1 failure at `clean-150` was a server-boot freeze
(§1), not the §9 Q-stall mechanism — its 28 accepted / 6,357 `command_byte_limit` shape is D-1's
frozen-authority storm, distinct from B1's `command_stale` shutout, and it preceded impairment.

## 9. Budgets — reported against, never gating (§8)

All eight conditions breach `hard_snaps_per_ten_player_minutes` (measured ~80 vs ceiling 1.0) and
`hard_correction_metres` (maxima 1,383–1,579 m are the §2 spawn placements; p50 15.54 m); **all
eight now also breach `soft_corrections_per_second`** (3.7–4.0/s vs 2.0) — in R1 the loop starved
the soft stream below budget in six conditions; the live loop's genuine rate is over budget
everywhere, which is §4's D2 finding restated. `input_motion_latency_p95` is within its bound in
all eight conditions (8.6–20.2 ms). `accounting_rung_nonzero` flagged in all eight
(`rollback_history_exhausted` 24–30, non-absorbing; `correction_sequence_mismatch` zero
everywhere).

## 10. What this result does NOT claim

- **No separate-process attachment envelope** — §0's sentence; B2-3 does not exist in the tree.
- **No tombstone-window re-pin.** OQ-B8's 32-tick window stands PROVISIONAL-OVERPROVISIONED; the
  stream is no longer loop-dominated, but the re-measure is OQ-B8's own act, not this doc's.
- **No claim that the residual hard snaps are acceptable** — 43–50 per condition (~0.8/min/client,
  p50 15.54 m) against a 1.0/10-player-min budget is a measured breach; whether the source is the
  spawn placement, the 15.54 m scenario magnitude, or genuine misprediction belongs to the next
  pre-declared row, with this table as its evidence.
- **No claim that the soft-correction rate is healthy** — D2's RE-PIN INSUFFICIENT says the ~4/s
  clean rate is a reconciliation-path property; the velocity-threshold majority (744–811 per
  condition) is outside §6's ladder entirely.
- **No claim about the attempt-1 server-boot freeze rate** beyond 1-in-22 observed boots; its
  diagnosis is flagged as its own task with the preserved artifacts.
