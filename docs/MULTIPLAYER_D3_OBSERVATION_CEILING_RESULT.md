> Measured under this preregistration; envelope bounded by B2-2's one-scene, same-process evidence; the separate-process envelope is UNCLAIMED pending B2-3.

# Multiplayer D-3 authority-observation ceiling result — row 14 REFUTED; NGO's observed tick is not an absolute server authority reference

**FROZEN ON WRITING.** Written 2026-08-13 from
`Artifacts/d-3-prediction-matrix-r8/`, the BUNDLE_PLAN §21 measurement of the
one-sided authority-observation ceiling followed by paired `AdvanceOneTick` and
`EstimateSendTick` calls. H1 and H3 hold completely. H2 does not: nine rows exceed the
pre-registered future-admission ceiling. The §21 refusal therefore executes in this same
change: the ceiling, paired call, and row-14 pins are reverted; the two offline scorers and
the estimator's type-level capability pin stay.

## 1. Provenance

| | |
|---|---|
| Preregistration | `docs/MULTIPLAYER_D3_PREREGISTRATION.md`; SHA-256 `9e5f0d04c1a88a367f2949827657f5722ea91a9717ae58e05f77c8078869b401`; H1–H3 fixed in BUNDLE_PLAN §21 before code and run 1 (`d457b8b7`; factual R7 transcription erratum `fce05ec1` changed no mechanism or gate) |
| Measured tree | `234046e80967`, branch `claude/hud-playtest-fixes`; row-14 implementation `0c585656` |
| Executable | SHA-256 `a69c4b6e0f1e7018249e36815abc9e99eb4da249300db60acef69f6747dceb90`; release Mac client built by `Tarsiege.EditorBuild.PlayerBuilder.BuildMacClient` |
| Surface | protocol v10, fingerprint `c84c03cf571ad49e`, golden `44dc8771…5671e7`, 414 lines; byte-identical pre-run and post-analysis in `Artifacts/d3b-surface-r8/` |
| Harness | verdict `measured`; calibration 3/3 and counted grid 24/24 collected; no failed, shutout, or silently rerun repetition |
| Validation before build | focused row-14 pins green; PlayMode 95/89/6/0 `SAME`; EditMode 837/793/43/1 `SAME`; editor gates green; zero compiler errors |
| Analysis | `observation-ceiling-h1-h2.json` (15 red-first fixtures), `observation-ceiling-h3.json` (9 red-first fixtures), `estimator-r8.json`, `serverskew-r5-r8.json`, harness `analysis.json`, and raw NDJSON |

## 2. Headline finding

The ceiling solved exactly the failure it was designed to solve. It eliminated row 13's
wrong-ahead `+2` mode: lead p50 is `+1` in 47/48 rows and `0` in one, with no negative or +2
row. Stamps are quiescent (minimum post-10 s zero-slew fraction 0.99852; maximum absolute net
slew fraction 0.000740), server application skew stays quiet, and every H3 correction bar
holds. The filter algebra and its pins were therefore true.

But the premise that NGO `ServerTime.Tick` is an absolute authority reference is false. Nine
rows exceed the 0.5% `command_future` bar: 12,337 future rejections against 155,340 accepted
commands grid-wide (7.94%), worst row 62.04%. Ten rows have at least one future rejection; the
tenth remains below the bar. Of the rejected sequences, 12,289/12,337 carry instantaneous lead
`+1` and 48 carry lead `0`. The stamps are correctly bounded to NGO's observation and still
too far ahead of the server admission window. Every failing row is client 1, across clean and
impaired conditions, exposing a per-connection NGO server-view offset rather than filter
jitter or transport impairment. Four-command redundancy again prevents shutout and masks the
churn in the accepted stream.

## 3. Frozen readings, scored

| Reading | Result |
|---|---|
| H1 — safe absolute band and quiescent | **PASS 48/48.** Lead-p50 histogram `{0: 1, +1: 47}`; zero-slew minimum `0.9985218`; absolute net-slew maximum `0.00073937`. |
| H2 — smooth, admitted stamps | **FAIL.** Off-mode maximum `0.00274893`, holds+skips maximum `13`, delta p50 `+7…+12`, stale rejections `0`, and shutouts `0` all pass. Future admission fails 9/48 rows: 12,337 total; worst fraction `0.62035344`. |
| H3 — no behavioral regression | **PASS ALL BARS.** Attachment corrections `0` in every condition; soft rates `4.37…5.86/s`; grid soft total `12,426 <= 12,618`; hard snaps `44…51`; RHX `19…30/condition`, with terminal suffix maximum `0` for every client (non-absorbing). |

## 4. Disposition — pre-registered refusal executed

1. `NetworkPlayerOwnership.NextCommandTick` returns to the row-11 standing path:
   `EstimateSendTick(observed, rtt)` with no paired advance. `AuthorityObservationCeiling`, its
   state, and its `Feed` call are removed.
2. The two row-14 integration pins are removed with that implementation. The unchanged
   estimator type-level paired-sequence pin stays. Both H1/H2 and H3 scorers stay as audited
   evidence tools.
3. No protocol, Simulation surface, acceptance window, estimator threshold, correction budget,
   or frozen result moves. Protocol v10 / `c84c03cf571ad49e` remains required after refusal.

Post-disposition validation: Unity compilation settled with zero compiler errors; EditMode
completed 835 total / 791 passed / 43 inherited failed / 1 skipped (the two removed row-14
pins account exactly for the total change); PlayMode remained 95 / 89 / 6 / 0 with red-diff
`SAME`; editor gates passed; protocol v10 and fingerprint `c84c03cf571ad49e` remained unchanged.

## 5. What R8 decides next

- Cadence unification is **not eligible**: §18 required a designed, admitted margin before a
  cadence re-attempt, and H2 is false.
- Another observation filter around NGO `ServerTime.Tick` is not eligible. Rows 13 and 14 now
  jointly prove that smoothing its phase and bounding relative lead cannot make that view an
  absolute server reference.
- The successor must first characterize or consume an actual authority-carried time reference
  (the correction stream already carries authoritative ticks) and its arrival-age/margin
  budget, or move to the separately reviewed RTT/window contract. It may not threshold-fit R8,
  revive RTT, or move `FutureTicks` inside D-3b.
