> Measured under this preregistration; envelope bounded by B2-2's one-scene, same-process evidence; the separate-process envelope is UNCLAIMED pending B2-3.

# Multiplayer D-3 deadband result — row 13 REFUTED; smooth stamps can preserve the wrong connection offset

**FROZEN ON WRITING.** Written 2026-08-13 from
`Artifacts/d-3-prediction-matrix-r7/`, the BUNDLE_PLAN §20 measurement of the
measured-width observation deadband followed by the paired `AdvanceOneTick` and
`EstimateSendTick` calls. G1, G2, and G3 do not all hold. The pre-registered refusal
therefore executes in the same change as this document: the filter, paired call, and their
site/unit pins are reverted; the estimator's type-level capability pin stays.

## 1. Provenance

| | |
|---|---|
| Preregistration | `docs/MULTIPLAYER_D3_PREREGISTRATION.md`; SHA-256 `9e5f0d04c1a88a367f2949827657f5722ea91a9717ae58e05f77c8078869b401`; G1–G3 fixed in BUNDLE_PLAN §20 before run 1 |
| Measured tree | `90f31d7b18f0`, branch `claude/hud-playtest-fixes`; row-13 code originally landed at `2960364c`; later terrain commits did not touch the measured seam |
| Executable | SHA-256 `d6bfed5766684457cad124569f5a0515d0b9c425e174d018ca751dd100d88646`; release Mac client built by `Tarsiege.EditorBuild.PlayerBuilder.BuildMacClient` |
| Surface | protocol v10, fingerprint `c84c03cf571ad49e`, 414 lines; byte-identical pre-run and post-analysis in `Artifacts/d3b-surface-r7/` |
| Harness | manifest `passed`, verdict `measured`; calibration 3/3 and counted grid 24/24 collected; no failed or silently rerun repetition |
| Validation before build | PlayMode 95 total / 89 passed / 6 failed / 0 skipped, red-diff `SAME`; EditMode 837 / 793 / 43 / 1, red-diff `SAME` |
| Analysis | `estimator-r7.json`, `serverskew-r5-r7.json`, raw client/server NDJSON, and the harness `analysis.json`; both analyzers' planted-fixture self-tests passed before use |
| Comparator | R5 (`Artifacts/d-3-prediction-matrix-r5/`), the instrumented standing tree required by §20 |

## 2. Headline finding

The deadband solved row 12's local jitter problem but failed to establish the required absolute
lead. Post-settle stamps were almost perfectly quiescent: every row cleared the slew-fraction
and net-slew bars. But the filter advances its own fed stream from its connection-time seed and
only consults raw observation when cumulative deviation reaches two ticks. A stable one-tick
raw-versus-fed phase therefore remains inside the band and can persist for the session. The
result was three long-lived lead modes, not convergence: lead p50 was `+1` in only 14/48 rows,
`+2` in 30/48, and `0` in 4/48.

That wrong-but-smooth offset was operationally expensive. Eleven rows exceeded the
`command_future` ceiling; the grid recorded 14,614 future rejections against 155,311 accepted
commands (9.41%), with a worst row at 100.15%. Redundant command history kept every run
connected and the accepted stream early, so the server-skew lock readings still looked quiet;
the rejection stream is the discriminator the lead-only filter missed. The correction stream
also crossed the fixed grid ceiling: 13,300 soft corrections versus 12,618 allowed.

## 3. Pre-registered readings, scored

| Reading | Pre-registered | Result |
|---|---|---|
| G1 — converged and quiescent | Every row lead p50 `== +1`; post-10 s `slew == 0` fraction ≥ 0.95; absolute net slew ≤ 1% of mints | **FAIL.** Lead passes 14/48 only (`+2`: 30, `0`: 4). Quiescence itself passes 48/48: minimum zero-slew fraction 0.99924; maximum absolute net-slew fraction 0.000765. The deadband froze offsets instead of converging them. |
| G2 — stamp smoothness and in-window admission | Every row off-mode ≤ 0.01; holds + skips ≤ 50; delta p50 in `[+4,+14]`; `command_future` ≤ 0.5% of accepted; zero shutouts | **FAIL.** Smoothness and collection pass: off-mode max 0.00157, holds+skips max 5, delta p50 `+7…+12`, all 48 rows classified quiet, zero shutouts. Future admission fails in 11/48 rows: 14,614 grid-wide, 9.41% of accepted overall, worst row 100.15%. |
| G3 — no correction regression | Attachment ≤ 10/condition; soft ≤ 6.5/s/condition and grid total ≤ 12,618; hard ≤ 60/condition; `rollback_history_exhausted` non-absorbing | **FAIL.** Attachment 0 everywhere, soft rates 3.71–5.81/s, hard 33–51, and RHX 8–27/condition are within their bars. Grid soft total is **13,300**, exceeding 12,618 by 682 (5.41%). |

## 4. Disposition — pre-registered refusal executed

BUNDLE_PLAN §20 says any failure reverts the filter and paired call in the result-document
change. That disposition is executed:

1. `NetworkPlayerOwnership.NextCommandTick` again feeds raw `observed` directly to
   `EstimateSendTick`; `ObservationDeadband`, `DeadbandTicks`, its state field, and the
   per-mint `AdvanceOneTick` call are removed.
2. The row-13 deadband unit pin and paired-call site pin are removed with their implementation.
   `ClientTickEstimatorTests.ThePairedAdvanceThenEstimateSequenceConvergesADeficitTheLoneCallCannot`
   stays because it pins a true capability of the unchanged estimator type, not the refuted
   integration.
3. No protocol, acceptance-window, correction-budget, or Simulation value moves. D-11a and
   D-11b remain named defects on the standing tree.

Post-disposition Unity validation: compilation completed with zero compiler errors; EditMode
completed 835 total / 791 passed / 43 inherited failed / 1 skipped (the two removed row-13 pins
account exactly for the total change); PlayMode remained 95 / 89 / 6 / 0 with red-diff `SAME`;
the editor gates passed; protocol v10 and fingerprint `c84c03cf571ad49e` remained unchanged.

## 5. What this result does not claim

- It does not refute the measured fact that isolated observation jitter stays inside ±1
  cumulative tick, nor that this deadband makes the fed stream smooth under that process.
- It does not establish that every deadband is wrong. It refutes this self-anchored fed-stream
  deadband as a convergence mechanism because quiescence can preserve the wrong absolute phase.
- It does not claim the reverted row-11 tree is healthy. Its dead RTT read, saturated estimator,
  and accidental NGO-derived admission margin remain open.
- It does not authorize moving the preregistered thresholds after observing R7.
