# Multiplayer B1 Result — Unpredicted Latency Assessment

**Collected:** 2026-08-01 through 2026-08-02  
**Preregistration:** `MULTIPLAYER_B1_PREREGISTRATION.md`, revision 3  
**Artifact:** `Artifacts/multiplayer-b1-final-20260801-r7`  
**Result:** **failed — owner prediction/reconciliation remains required in Phase D**

## Decision

Seven of eight preregistered latency conditions passed. `impaired-150` failed in two of its three
fresh-process repetitions, so the all-conditions B1 gate failed. Per the frozen decision rule,
unpredicted movement is not eligible for the off-ramp and Phase D prediction/reconciliation stays
in the roadmap.

This was an automated objective assessment. It contains no human feel score and therefore could
not have cancelled prediction even if all eight conditions had passed.

## Evidence identity and validity

- Topology was one dedicated server plus two standalone clients; host mode was not used.
- The matrix contains three zero-impairment calibration repetitions and 24 counted repetitions:
  three repetitions for each of eight conditions, or 48 counted client-condition samples.
- The manifest records commit `32b2318083c0`, Unity `6000.5.3f1`, dirty-tree status, and executable
  SHA-256 `1e0a848dde7dcc7ddc0147fb81353804a14a436b77adf1944113ac7bebbb13b4`.
- The frozen preregistration SHA-256 is
  `8c0ecfda1b56e6cea1ac13dde21dbd8a927ba0ce89bc7b8d5101510213d0435e`.
- Calibration passed: every client crossed the fixed 100/200/300/400/450 m checkpoints, the
  minimum completion ratio was 1.0, and both reference lanes supplied 1,498 shared samples.
- All 27 runs passed scenario-integrity validation and matched their recorded impairment config.
  Every counted client connected and completed both tasks. The result is a counted failure, not an
  invalid or instrumentation-only run.

The source of truth is `analysis.json` plus the per-process NDJSON under the artifact directory.
The manifest deliberately has status `failed` because the frozen matrix command propagates the
analyzer's nonzero result.

## Condition results

| Condition | Result | Input-to-motion p95 | Hit-confirm p95 | Hits / fired | Relevant finding |
|---|---:|---:|---:|---:|---|
| clean-20 | pass | 25.034 ms | 66.221 ms | 743 / 743 | all gates passed |
| impaired-20 | pass | 25.389 ms | 62.279 ms | 750 / 750 | all gates passed |
| clean-50 | pass | 16.994 ms | 82.872 ms | 728 / 728 | all gates passed |
| impaired-50 | pass | 24.961 ms | 92.063 ms | 733 / 733 | all gates passed |
| clean-100 | pass | 16.736 ms | 127.461 ms | 732 / 732 | all gates passed |
| impaired-100 | pass | 25.084 ms | 174.616 ms | 741 / 741 | all gates passed |
| clean-150 | pass | 25.122 ms | 174.979 ms | 761 / 761 | all gates passed |
| impaired-150 | **fail** | 25.204 ms | 228.595 ms | 722 / 722 | tick overruns and >2 m discontinuities |

Across the counted matrix, all 5,910 actual server-fired rounds hit and all latency bounds passed.
The failure was not a combat-hit or response-latency failure.

## Why `impaired-150` failed

`impaired-150-01` and `impaired-150-03` recorded server fixed-step backlog clusters. The trace
contains 10 and 40 `tick_overrun` records respectively; the same backlog is reported by each
network player, so the record count is not a count of unique stalls, but the underlying backlogs
are real and ranged as high as 38 ticks. Those same repetitions produced maximum unexpected
authoritative discontinuities of 4.432 m and 5.851 m, above the frozen 2.0 m allowance.

`impaired-150-02` passed with zero overruns and a maximum discontinuity of 0.102 m. The
preregistration requires all three repetitions to pass and tolerates zero tick overruns, so one
passing repetition cannot rescue the condition. No post-run threshold or exclusion was applied.

## Engineering consequence

B1 answers the roadmap question: the unpredicted implementation is not durable across the full
target matrix. Phase D must implement owner prediction and reconciliation, while B2 first measures
the permanent simulation aggregate's divergence and attachment sensitivity. The 150 ms impaired
stall/discontinuity cluster is also a regression case for later replay, command-window, and
reconciliation tests; it must not be treated as proof that network impairment itself consumes CPU.
Separate-process profiling in the later scale phases should distinguish OS scheduling or local
harness contention from server simulation cost.

The scenario-time trajectory error remains diagnostic only, exactly as preregistered. Its large
nonlinear values are not used to make this decision; B2 owns divergence measurement after the
simulation clock, typed state adapters, and state hash are permanent.
