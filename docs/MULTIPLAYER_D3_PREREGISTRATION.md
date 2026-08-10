# Multiplayer D-3 Preregistration — Owner Prediction & Reconciliation Under Latency

**FROZEN.** This document is hashed (`prereg_sha256`) into every run manifest that
`Tools/d3-prediction-matrix.sh` writes. **An edit creates a different experiment.** Once run 1
exists, this file is not to be corrected, tidied, clarified, or re-worded — the same rule
`docs/CLAUDE.md` states for `MULTIPLAYER_B1_PREREGISTRATION.md` and
`MULTIPLAYER_E_PREREGISTRATION.md`. If it is wrong, the honest act is a *second* preregistration
with a new name and a recorded reason, not a repair of this one.

**Written:** 2026-08-09, D-3b milestone M6, before any D-3 matrix run existed.
**Authority:** `docs/proposed/phase-d-activation/BUNDLE_PLAN.md` §3.6 and §10 rulings
OQ-B1, OQ-B2, OQ-B8, OQ-B10; `docs/MULTIPLAYER_DESIGN.md` §C2 / §C11 / §C13 / §C16;
FINGERPRINT_LEDGER row 6.
**Tree at authoring:** branch `claude/hud-playtest-fixes`, HEAD `ae88b81`, protocol version **10**,
protocol surface **`c84c03cf571ad49e`** (414 lines).
**Topology:** one dedicated server plus two standalone clients on loopback. **Host mode is
forbidden** and produces no datum in this document (§C11; the root contract's "host-mode editor
evidence is developer convenience, never evidence").

---

## 0. The verdict's mandatory first line

The result document produced from these runs **must open with this sentence, verbatim**, before
any number. It is written by ruling OQ-B10, not by an executor, and it is not to be paraphrased:

> Measured under this preregistration; envelope bounded by B2-2's one-scene, same-process evidence; the separate-process envelope is UNCLAIMED pending B2-3.

---

## 1. Question

Owner prediction and reconciliation are **live** as of D-3b rows 4/4b. This matrix asks what they
**cost and deliver** across the same latency grid B1 measured unpredicted play on:

1. At what rate does the owner's reconciliation move predicted state, and how does that rate split
   between soft blends and hard snaps?
2. Which rung of the correction ladder answers, condition by condition — and in particular, do the
   two accounting rungs (`rollback_history_exhausted`, `correction_sequence_mismatch`) and the
   capacity rung (`prediction_history_overflow`) stay at the zero M4b measured on a clean link?
3. What is the true envelope of the client tombstone window, whose value OQ-B8 landed as
   **PROVISIONAL-OVERPROVISIONED (32 ticks = 2 × `RollbackRetentionTicks`)** pending this
   measurement?
4. Is the provisional **soft-position threshold of 0.25 m** — the one free number in
   `SandboxSimulationSessionInstaller.ProvisionalOwnerCorrectionThresholds` — supported by data?
   §6 fixes the decision rule **before** any magnitude is observed.
5. Does an attachment bifurcation that B2-2's one-scene, same-process grid could not see show up
   as **clustering** of corrections around ski attach/detach edges? (OQ-1 tripwire 1, §7.)

**This matrix does not ask whether prediction "passes."** See §8: it declares **no pass
threshold** on any prediction quantity.

---

## 2. What this experiment deliberately does NOT claim

- **The separate-process attachment envelope.** B2-3 does not exist in the tree. Ruling OQ-B10
  bounds the verdict's scope to B2-2's one-scene, same-process evidence, and §0's sentence carries
  that bound into the result. **B2-2's authority is not widened a second time by this document.**
- **That any measured number is a budget verdict.** `CorrectionBudgets` ceilings are *reported
  against* (§8) and never gate.
- **That `impaired-150` was fixed.** OQ-4 already ruled the degradation product truth: sustained
  ~150 ms degrades toward server-authoritative feel *by design*. §9 preregisters the expected
  signature and forbids tuning toward a pass.
- **Any Linux, translated, host-mode, editor, or fixture run.** Fixture runs are non-evidentiary
  by the scale lane's standing rule and are excluded here by name.

---

## 3. Reference hardware, build identity, and provenance

- Apple Mac mini `Mac16,10`; Apple M4, 10 CPU cores; 24 GB unified memory.
- macOS 26.5.2 (25F84), normal boot and default power mode.
- Unity 6000.5.3f1; server and both clients are **separate macOS executables** on loopback.
- **Identical executable hash across every counted run.** Rebuilding invalidates an unfinished
  matrix; it starts again under a new manifest and a new output directory.
- The player binary **must not predate the tree being measured.** D-3b rows 4b and 5 changed client
  reconciliation behaviour, so a binary older than HEAD measures a different program than the one
  this document names.

The manifest, written **before the first run launches**, records: schema, status `collecting`, UTC
start, git commit (short-12), **dirty-tree flag computed from worktree *and* index**, Unity version,
SHA-256 of the resolved player executable, SHA-256 of **this file**, the **protocol surface
fingerprint** `c84c03cf571ad49e` (D-3b's zero-atom pledge is part of the run's provenance,
FINGERPRINT_LEDGER row 6), the protocol version **read from `SimulationProtocol.Version` in source,
never a literal**, hardware, OS, repetition count, and topology.

A number that leaves this matrix without that manifest has no provenance and is not evidence.

---

## 4. Conditions — B1's grid, unchanged and for that reason

The grid is **the same nine conditions `Tools/b1-latency-matrix.sh:261-274` runs**, at the same
impairments, in the same deterministic order, on the same `course-combat` scenario with the same
fixed command tapes. This is not convenience: the comparison that carries the milestone is
**predicted (here) versus unpredicted (B1) at the same condition**, and a different grid makes that
comparison unavailable.

`simDelayMs` is one-way delay and is set to half the target RTT on both standalone clients. The
dedicated server is not impaired independently.

| Condition | Target RTT | One-way delay | Jitter | Loss |
|---|---:|---:|---:|---:|
| calibration-0 | 0 ms | 0 ms | 0 ms | 0% |
| clean-20 | 20 ms | 10 ms | 0 ms | 0% |
| impaired-20 | 20 ms | 10 ms | 2 ms | random 2%; interval disabled |
| clean-50 | 50 ms | 25 ms | 0 ms | 0% |
| impaired-50 | 50 ms | 25 ms | 5 ms | random 2%; interval disabled |
| clean-100 | 100 ms | 50 ms | 0 ms | 0% |
| impaired-100 | 100 ms | 50 ms | 10 ms | random 2%; interval disabled |
| clean-150 | 150 ms | 75 ms | 0 ms | 0% |
| impaired-150 | 150 ms | 75 ms | 15 ms | random 2%; interval disabled |

Percentage loss and interval loss are **mutually exclusive** in Unity's network simulator; interval
is held at 0 throughout so the declared 2% is the loss actually applied. This reproduces B1's
correction rather than repeating B1's original defect.

**Three fresh-process repetitions per condition**, two clients per repetition — six client samples
per condition, 48 counted client-condition samples. A failed launch or connection is a failed
repetition and is **never silently rerun**.

**Calibration gates the counted grid.** The three `calibration-0` repetitions run first, at zero
impairment, on the same executable. If calibration does not pass the analyzer's calibration check,
the harness stops with `calibration_failed` and **no counted condition is launched**. Calibration is
not a ninth counted condition and cannot make a counted result pass. Runs are labelled `calibration`,
`counted`, or `debug`; **no `calibration` or `debug` run may be promoted into the 48.**

---

## 5. Measured quantities

Raw NDJSON is the source of truth. Every quantity below names the landed emission it is read from,
so a silent instrument regression (the D-1 failure mode) is a missing field rather than a plausible
zero. All rates are computed over each client's **measured connected window** — from that client's
`client_connected` to its `session_end` — so a rate is a rate and not a function of run length.

### 5.1 Correction stream

| Quantity | Read from | Notes |
|---|---|---|
| `corrections_received` | client `correction_received` | total, and the `accepted:true` / `accepted:false` split |
| `receive_rate_per_s` | ditto ÷ connected window | OQ-B1's contract is 60/s per owner, unconditional; a shortfall is retransmission/impairment cost, which is exactly what OQ-B2 (a) asks this matrix to measure and change nothing about |
| `decode_rejections` | `correction_received{accepted:false}` | with `code` and `validation` distribution |
| `corrections_applied` | client `correction_applied` | total |
| `apply_rate_per_s` | ditto ÷ connected window | |
| **`applied_over_received`** | ratio | the headline: what fraction of the 60 Hz stream actually moved state |
| `soft_blends` / `hard_snaps` | `correction_applied.blend` true / false | the two budgets are separate by design (`trace-events.tsv:87`) |
| `magnitude` distribution | `correction_applied.magnitude` | p50 / p95 / p99 / max, reported separately for soft and hard |

### 5.2 Reason-code distribution

The full histogram of `correction_applied.reason`, over the registered `correction` category
(`Tools/boundary/a2/reason-codes.tsv:70-79`). Every code is reported **including the zeros** — a
code absent from a histogram is indistinguishable from a code nobody counted:

`correction_position_threshold` · `correction_velocity_threshold` ·
`correction_attachment_threshold` · `correction_hard_snap` · `correction_sequence_mismatch` ·
`rollback_depth_exceeded` · `rollback_history_exhausted`

Two of these are **accounting facts, not latency facts**, and are called out separately in the
result: `correction_sequence_mismatch` (the client's sequence addressing disagreeing with
`OwnerCorrection.LastAcceptedSequence`) and `rollback_history_exhausted` (the correction naming a
tick the 128-tick history no longer holds). `reason-codes.tsv:76` states the reading: *a nonzero
rate is a command-accounting bug, not a latency condition.* M4b measured both at **zero** on a clean
link; this matrix measures them under impairment.

### 5.3 OQ-4 degraded state

From client `prediction_history_overflow` (`trace-events.tsv:88`):

- `overflow_reports`, and `dropped_total` (the field integrates without differencing, by design);
- `unacked_ticks` max and p95;
- **`DEGRADED` := `unacked_ticks >= Capacity`**, where `Capacity` is
  `SimulationProtocol.CommandHistoryTicks` = **128** (`OwnerPredictionHistory.cs:7-16` — the size is
  not re-declared locally, and this document does not re-declare it either). The degraded state is
  reported as: whether it was ever entered, the count of reports at capacity, and the first
  `newest_tick` at which it was.

**This is a number, not a threshold.** OQ-4 ruled that an owner whose acknowledgements have stopped
goes on predicting — drop-oldest, report, expose a degraded state, never refuse the owner's own
input. Entering the degraded state is *designed behaviour under impairment*, and the matrix records
its extent.

### 5.4 Superseded corrections — measured as a LOWER BOUND, and labelled so

OQ-B6 landed supersession as a **depth-1 latest-wins slot** whose count is instance state
(`OwnerPredictionController.SupersededCorrectionCount`), deliberately carrying **no trace event** —
"no new event, no new code." M6 pre-declares `Tools/**` and `docs/**` only, so this matrix **does
not add one**; adding a trace event is a registry act and belongs to M7 or later.

What the trace *can* prove is a bound, and it is exact rather than hopeful. The slot is drained at
most once per client sim tick (stage 1). Therefore, over any window:

> `superseded_lower_bound = max(0, accepted_receives − client_ticks)`

by pigeonhole. It is reported **as a lower bound, named as one**, alongside `accepted_receives` and
`client_ticks` so a reader can see the arithmetic. A zero lower bound means *not proven nonzero*,
never *proven zero* — and the result document must say so in those words.

### 5.5 Owner input latency

B1's `input_motion_latency`, computed by B1's method so the two matrices are commensurable: the
first phase-1 `command_accepted` whose `hypot(move_x, move_y) > 0.1`, to the first authoritative
sample showing motion (speed > 0.1, or > 0.05 m from `b1_course_setup`), in milliseconds; p95 over
the condition's client samples.

**This depends on `command_accepted`'s restored fields** (`move_x`, `move_y`, `x`, `y`, `z`, …),
which commit `056c0af` put back after D-1 silently dropped them and killed this gate in all 16
conditions of both full B1 matrices. Those fields are **not yet in the event's registry
`required_fields`** — that pin is OQ-B9 and belongs to M7. Until it lands, this analyzer treats a
**missing** `move_x` across an entire condition as `instrument_absent`, reports it as such, and
**does not report a latency of `null` as if it were a measurement.** A regression that returns is
therefore loud here even though the registry is still permissive.

### 5.6 Divergence envelopes

Position and velocity divergence at the moment of each correction, from
`correction_applied.magnitude` — the value `MovementDivergence.Measure` produced and
`CorrectionPolicy` decided on. Reported as the p50 / p95 / p99 / max envelope per condition, split
soft/hard.

**Censoring is stated, not hidden.** `correction_applied` fires only when the ladder decided to
move state, so the observed magnitudes are the distribution **left-censored at the active soft
threshold**. Sub-threshold divergence is not observable from this instrument, and no statement in
the result may imply otherwise. §6's decision rule is built to respect that censoring.

### 5.7 Harness and integrity quantities

Per repetition: process exit status, protocol version agreement across the three traces, trace
completeness (`session_start` / `session_end`), connected-client count, scenario completion,
command accept/reject counts with the `command_rejected.reason` histogram, `tick_overrun` count,
and the application-log exception scan.

---

## 6. The soft-position threshold: 0.25 m, and the rule that settles it

`SandboxSimulationSessionInstaller.ProvisionalOwnerCorrectionThresholds` ships soft position =
**0.25 m**, documented at the site as *"THIS IS THE ONE FREE NUMBER and M6 is what settles it."*
Every other value in that struct derives from something already frozen (hard position =
`CorrectionBudgets.FrozenHardCorrectionMetres` = 2.0 m; blend = 8 ticks = half
`SimulationProtocol.MaxRollbackTicks`; offset cap = the hard threshold; the velocity pair is the
landed M3 fixture's). 0.25 m derives from an argument, not a measurement.

**This section fixes HOW the data selects a value, before any datum exists.** It does not predict
the outcome, and the abstain branch D4 is a first-class result rather than a failure.

**The sample.** `M_clean` := every `correction_applied` from a **counted clean** condition
(`clean-20`, `clean-50`, `clean-100`, `clean-150`) whose `reason` is
**`correction_position_threshold`** — the soft-position rung specifically, not the whole ladder.
`calibration-0` is excluded (it gates the grid and is not a counted condition). Impaired conditions
are excluded because loss and jitter move the correction stream itself, and re-pinning a threshold
off the impaired tail would pin it to the transport rather than to the integrator.

**The counterfactual, and its exact limit.** Re-thresholding is applied **only** to
`correction_position_threshold` corrections, where it is exact: a correction whose magnitude falls
below a raised soft threshold, and which tripped no other rung, would not have fired. It is **not**
applied to any other rung, and the result must not present a whole-ladder counterfactual.

**The rule, evaluated in order — the first branch that matches is the outcome.**

- **D4 — ABSTAIN (evaluated first).** If `|M_clean| < 30`, the rule ABSTAINS. Outcome:
  **`UNDETERMINED — insufficient soft-position corrections to select a value`**; 0.25 m remains
  PROVISIONAL and a later bundle re-pins it from a longer or busier sample. *This branch is
  declared first and deliberately: M4b measured four applied corrections in 19.55 s on a clean
  link, so a thin clean-condition sample is a live possibility and an executor must not be free to
  reach for a different rule when it happens.*
- **D1 — NOT BINDING, the data selects a larger value.** Else, if `p05(M_clean) ≥ 0.50 m`, then no
  observed soft-position correction was triggered by an error anywhere near 0.25 m. The data
  selects the **largest value in the ladder {0.25, 0.50, 1.00} that is ≤ `p05(M_clean)`**, because
  at that value **no observed correction would have been suppressed**. Outcome: *"the data selects
  X m; 0.25 m is not the trigger for any correction this matrix observed."*
- **D2 — BINDING AND OVER BUDGET.** Else, if the soft-correction rate in **any** counted clean
  condition exceeds `CorrectionBudgets.SoftCorrectionsPerSecondCeiling` (**2.0/s**) **and**
  `p50(M_clean) < 0.50 m`, the threshold is binding and generating traffic beyond the budget the
  design wrote down. The data selects the **smallest value in {0.50, 1.00}** whose counterfactual
  soft rate — recomputed by re-thresholding `M_clean` as defined above — is **≤ 2.0/s** in every
  counted clean condition. If neither value achieves it, the outcome is
  **`RE-PIN INSUFFICIENT — the rate is not a threshold problem`**, which is a finding about the
  reconciliation path and not a number.
- **D3 — CONFIRMED.** Else (soft rate within budget in every counted clean condition, and
  `p05(M_clean) < 0.50 m`): the data **CONFIRMS 0.25 m as measured-supported**, and the site's
  PROVISIONAL label is discharged for the soft-position value only.

The analyzer emits the branch taken, every input to it (`|M_clean|`, p05, p50, per-condition soft
rates, the counterfactual table), and the selected value or the named abstention. **Re-pinning the
literal in the composition root is not M6's act** — M6 measures and records; a later bundle moves
the number, citing this outcome.

---

## 7. OQ-1 tripwire 1 — attach-edge correction clustering

**A counter, never a gate.** B2-2 measured attachment robustness in one physics scene, in one
process. The tripwire exists so a bifurcation that grid could not see *"shows up as clustering
rather than as noise."* A clustering counter carrying a pass/fail threshold would convert an
unmeasured risk into a measured-looking one, so this one carries none.

**Tick spaces line up, and that is verified rather than assumed.** `correction_applied.tick` is
`OwnerCorrection.AuthoritativeTick`, which `OwnerPredictionController.cs:701-712` documents as
**server space**, chosen so *"a reader correlates [it] with the SERVER's own record of the same
correction."* The server's `b1_authoritative_sample` carries `tick`, `cid`, and `attached`
(`trace-events.tsv:115`). The two are therefore directly comparable, per client, without
translation.

**Definitions, fixed here:**

- An **attach edge** for client `cid` is a `b1_authoritative_sample` whose `attached` differs from
  the previous sample for that same `cid`, in `tick` order. The edge's tick is the later sample's.
- **The clustering radius is N = 8 ticks** (133 ms), and the derivation is the mechanism rather
  than a feel: 8 ticks is the landed blend window in
  `ProvisionalOwnerCorrectionThresholds` — the interval over which one correction is still
  settling — and half `SimulationProtocol.MaxRollbackTicks`. A correction inside ±8 ticks of an
  edge is inside that edge's own settling window.
- A `correction_applied` on client *i* is **clustered** if an attach edge for that client's `cid`
  exists with `|correction.tick − edge.tick| ≤ 8`.
- **Exposure baseline.** `exposure = (# authoritative ticks within ±8 of any edge) / (# authoritative
  ticks)`, per client. This is the fraction expected to be "clustered" if corrections were
  distributed uniformly over ticks and had nothing to do with attachment.
- **`clustering_ratio = clustered_fraction / exposure`.** ≈ 1 means corrections fall on attach
  edges exactly as often as chance puts them there. ≫ 1 is the signal the tripwire exists to make
  visible.

Reported per condition: `clustered`, `total`, `clustered_fraction`, `exposure`, `clustering_ratio`,
and — separately, because it is the ladder's own attachment answer rather than a positional
coincidence — the count of corrections whose `reason` is `correction_attachment_threshold`. A
condition with zero corrections reports `clustering_ratio: null` and the reason `no_corrections`,
never a ratio of 0 or 1 manufactured from an empty numerator.

---

## 8. Pass/fail — there is none on the prediction quantities

Following MH's landed precedent and `analyze-divergence.py`'s shape, **the analyzer's verdict is
`measured`, `void`, or `could_not_run` (exit 0 / 1 / 2). A divergence is a measurement.** No number
in §5, §6 or §7 has a pass threshold, and none may be given one after the data is seen.

**Reported against, never gating:**

| Budget | Value | Source |
|---|---|---|
| soft corrections / s | 2.0 | `CorrectionBudgets.SoftCorrectionsPerSecondCeiling` |
| hard snaps / 10 player-minutes | 1.0 | `CorrectionBudgets.HardSnapsPerTenPlayerMinutesCeiling` |
| frozen hard-correction metres | 2.0 | `CorrectionBudgets.FrozenHardCorrectionMetres` |
| expected health mismatches / death | 1 | `CorrectionGates.ExpectedHealthMismatchesPerDeath` |
| input-motion latency p95 | target RTT + 50 ms | B1's bound, carried for comparability only |

Each is emitted as a `within_budget` boolean beside the measured value. **A false does not fail the
matrix** — `impaired-150` is expected to breach several (§9), and OQ-4 already ruled that
degradation the product truth.

**`void` (exit 1)** is reserved for a matrix that cannot mean what it claims: protocol version
disagreement across traces, a run whose impairment does not match its `run.json`, a promoted
`calibration`/`debug` run, or a mixed executable hash. **`could_not_run` (exit 2)** is a truncated
or absent trace, an unreadable manifest, or a missing instrument the analysis depends on. **Exit 2
is a failure, never a skip.**

**Harness integrity still gates, and is not loosened.** The dirty-application-log scan
(`NullReferenceException|InvalidOperationException|ArgumentException|Assertion failed`) refuses the
run exactly as `b1-latency-matrix.sh:242-245` does. R27bis stands: *it is NOT to be loosened; the
fix makes the log clean, the gate stays.*

**Harness exit codes:** 0 pass · 1 measured failure · 2 cannot determine protocol version · 64 bad
usage · 66 missing input (player or preregistration) · 69 missing required tool · 73 output
directory not absent-or-empty.

---

## 9. `impaired-150` — the preregistered expectation, and the prohibition

`impaired-150` is D-3's first target and is expected to be the hardest. B1's replacement matrix
(`Artifacts/d-2-5-b1-matrix-full-r2`) failed there, and the failure is **reproducible and precisely
characterised** — recorded here before the D-3 run so the D-3 result is compared against a stated
expectation rather than an impression:

> At `impaired-150`, both clients connected, ran their tapes, and reached `b1_run_complete`; the
> server reached `client_scenario_completed` twice. But of 421 accepted commands, **every one was
> phase 0** — zero accepted in the course phase and zero in combat — against **23,755
> `command_stale` and 1,232 `command_duplicate` rejections**. The shutout is a **command-window
> shutout, not a connection failure.**

**The preregistered consequence for D-3, stated before the data.** If the server accepts no
commands during the scenario, `OwnerCorrection.LastAcceptedSequence` does not advance. Under the
ruled sequence-keyed addressing (OQ-B12bis), the owner's `≤`-newest lookup then resolves to an
ever-older entry until the 128-tick history no longer holds it. The expected observable signature is
therefore: **`rollback_history_exhausted` dominating the reason histogram, hard snaps rather than
soft blends, `applied_over_received` rising sharply toward 1, and the OQ-4 degraded state entered**
(`unacked_ticks` at 128). If that is what the data shows, **that is the result.**

**The prohibition, and it binds this milestone's executor.** Nothing may be tuned, widened, or
retried to make `impaired-150` pass. BUNDLE_PLAN §3.7 states the reading: a bundle that claimed to
have fixed it *"should be read as having moved the cost somewhere the matrix is not looking."*
A different observed signature is a **finding to report**, not a reason to adjust the run.

---

## 10. Run classification, and the two declared deviations from B1's harness

Every repetition is classified, and the class is written into its `run.json`:

- **`collected`** — completed, traces valid, every integrity gate green.
- **`shutout`** — completed, traces valid, every integrity gate green, but **no command was accepted
  in the course or combat phase**. **Analyzed, not discarded.**
- **`failed`** — a harness integrity failure: process exit, readiness/connection timeout, protocol
  disagreement, invalid or truncated trace, or a dirty application log.

**DEVIATION 1 — the analyzer runs over what was collected, even after a failed repetition.**
`b1-latency-matrix.sh:282-290` exits 1 on the first failed repetition *without analyzing*. This
harness records the failure in the manifest identically, then **still runs the analyzer over the
collected runs**, marks the matrix `partial`, and **then exits 1**. Justification: B1 was a pass/fail
experiment where a failed condition had already decided the verdict, so continuing bought nothing.
D-3 declares no pass threshold (§8), so a failed repetition is one datum lost and eight conditions'
data is not worth discarding to record it. The nonzero exit is unchanged; nothing is loosened, and
`partial` is carried into the result document.

**DEVIATION 2 — "no phase-1/phase-2 command accepted" is a `shutout`, not a `failed`.**
`b1-latency-matrix.sh:227-234` treats a missing phase-1/phase-2 `command_accepted` as a run failure.
That gate protects **B1's** course and combat metrics, which this matrix does not compute.
For D-3 the same observation is **the phenomenon under measurement** (§9), and classifying it as a
harness failure would discard the exact result this milestone was chartered to record. Every other
B1 gate — trace validity, protocol agreement across all three traces, connected-client count,
scenario completion, process exit, dirty log, calibration — is **kept identically and unloosened**.
The run is still fully validated for integrity; only its class changes, and the class is reported.

Both deviations are declared **here, before run 1**, which is the only place a deviation from a
preregistration's inherited discipline can honestly be declared.

---

## 11. Invalid-run rules

A run is **invalid — not failed** only for external interference recorded before analysis: the
executable hash changed mid-matrix, the machine slept or rebooted, another Unity player held the
port, or trace storage failed. The reason stays in the aggregate manifest.

Gameplay crashes, timeouts, disconnects, missed commands, and assertion failures are **counted
failures**. A run also fails if its impairment trace differs from its `run.json`, if a client has
other than one course/combat setup, or if phase order regresses.

`calibration` and `debug` runs can never be promoted into the 48 counted client-condition samples.

---

## 12. Output

- Per-condition, per-repetition NDJSON under `<out>/runs/<condition>-<NN>/`
  (`server.ndjson`, `client-1.ndjson`, `client-2.ndjson`, plus `.log` files and `run.json`).
- `<out>/manifest.json` — provenance (§3), final status, and the embedded analysis.
- `<out>/analysis.json` — the analyzer's JSON, top-level `verdict`.
- `<out>/calibration-analysis.json` — the calibration gate's own output.
- The result document (§0's sentence first, numbers not narrative), **frozen on writing**:
  **`docs/MULTIPLAYER_D3_B1_RESULT.md`**.

Artifacts live under `Artifacts/` and are gitignored; they stay on disk and are cited by path.
