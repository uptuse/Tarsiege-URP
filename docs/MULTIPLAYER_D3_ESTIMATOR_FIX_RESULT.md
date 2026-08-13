# Multiplayer D-3 Estimator Fix Result — row 12 (paired AdvanceOneTick) REFUTED; convergence works, un-deadbanded slew turns clock noise into stamp noise

> Measured under this preregistration; envelope bounded by B2-2's one-scene, same-process evidence; the separate-process envelope is UNCLAIMED pending B2-3.

**FROZEN ON WRITING.** Written 2026-08-13 from `Artifacts/d-3-prediction-matrix-r6/` — the
matrix run of BUNDLE_PLAN §19's D-11b fix (the mint site drives `AdvanceOneTick()` before
`EstimateSendTick`). **All three pre-registered reading families fail as stated; the
pre-registered refusal executes: the call-site line is reverted in the change that lands this
document.** What the readings measured is sharper than a miss — the fix's convergence claim is
TRUE and its side effect is a new named mechanism.

## 1. Provenance

| | |
|---|---|
| Preregistration | `docs/MULTIPLAYER_D3_PREREGISTRATION.md`, `prereg_sha256` byte-identical to R1–R5's; readings F1–F3 fixed in BUNDLE_PLAN §19 before run 1 |
| Commit | `3c642021f68e` (the row-12 code landing), branch `claude/hud-playtest-fixes` |
| Executable | `12d3db13…c3ff9b` (batch `PlayerBuilder.BuildMacClient`, release pins) |
| Surface fingerprint | **`c84c03cf571ad49e` (414 lines)**, byte-identical pre-run and post-analysis (`Artifacts/d3b-surface-r6/`) — zero atoms held |
| Harness | `passed`; prediction analyzer `measured`; 27/27 collected; instruments live (row 11's, unchanged) |
| Comparator | R5 (`Artifacts/d-3-prediction-matrix-r5/`) — the instrumented standing tree, like-for-like |

## 2. THE HEADLINE — convergence achieved exactly; the cost is stamp jitter at the one-tick scale the ladder punishes

**(a) The convergence claim is TRUE, everywhere.** Estimator lead p50 == **+1 in all 48 rows**
(R5: −3, frozen) — the connect-burst deficit is GONE and the estimate sits exactly at
`observed + 1` by design. Margins became deterministic: `delta` p50 **+7…+10** (R5: +3…+10 —
the low tail, the per-connection dice rows 8b/10 died on, is eliminated). `command_future`
rejections: **zero in every run**; shutouts: zero. The saturation signature is dead in spirit:
net slew ≈ 0 (e.g. net +1 over 2,676 settled mints on the worst row).

**(b) The side effect: un-deadbanded per-mint slewing converts OBSERVATION jitter into STAMP
jitter.** With the budget freed from tracking, the estimator now answers every ±1 wobble of
NGO's `ServerTime` view with a ±1 slew (worst row: slew −1 ×306 / 0 ×2,063 / +1 ×307 — symmetric,
net +1). A ±1 stamp wobble between consecutive sequences produces stamp-tick GAPS and
COLLISIONS, which the tick-keyed drain expresses as hold-fills and skips even though every
command arrives EARLY (`delta_negative_fraction` 0.0 in all 48 rows, margins +7…+10): across the
grid, **7,439 holds ≈ 7,442 `hold_last_input` fills paired with 7,279 skips** (R5: near zero).
That is a one-tick input-phase wobble — the same class as the phantom rows 8/8b characterized —
and the soft stream answers: **rates 5.32–6.90/s vs R5's 3.64–5.86/s**. Notably: NO attachment
storm (att ≤ 2 per condition) — corroborating row 9's finding that phase wobble alone is not
sufficient for the storm when arrival margins stay fat.

## 3. Pre-registered readings, scored

| Reading | Pre-registered | Result |
|---|---|---|
| F1 (convergence) | lead p50 == +1 all rows AND slew==0 ≥ 80% of mints post-10 s | **lead half CONFIRMED 48/48; slew half FAILS on 1 row** (impaired-150-02/c1: 0.771 — symmetric jitter-tracking, not saturation; the operationalization did not anticipate the jitter regime) |
| F2 (margins deterministic, in-window) | all rows locked (off-mode ≤ 0.01), delta p50 ∈ [+4,+14], command_future ≤ 0.5%, zero shutouts | **delta/future/shutout halves CONFIRMED** (p50 +7…+10, zero, zero); **lock half FAILS 43/48 rows as stated** (off-mode 0.02–0.107) — attributed in §2(b) to stamp jitter, not application-phase oscillation (zero negative deltas, fills=holds pairing) |
| F3 (no behavioural regression) | att ≤ 10; soft ≤ 6.5/s; hard ≤ 60; rhx non-absorbing | **soft half FAILS in 3 conditions** (impaired-20 6.79, impaired-50 6.65, impaired-150 6.90); att ≤ 2 ✓, hard 37–44 ✓, rhx 15–24 non-absorbing ✓ |

## 4. Disposition — the pre-registered refusal, executed

§19: *"Any failure ⇒ the pre-registered refusal: the call-site line is REVERTED in the change
that lands the result doc."* Three families fail as stated, and the F3 soft-rate failure is a
REAL regression (the §2(b) mechanism), not a calibration artifact. Therefore:

1. **The call-site line is REVERTED** (tree returns to row 11's measured standing behaviour:
   saturated estimator, accidental margins). The site pin goes with it; the TYPE-level pin
   (`ThePairedAdvanceThenEstimateSequenceConvergesADeficitTheLoneCallCannot`) deliberately
   stays — it documents the estimator's capability and row 11's defect, both still true.
2. **The knowledge stands:** convergence restoration WORKS and is cheap; margins become
   deterministic and in-window with zero churn; but a converged estimator must not spend slew
   on noise. **The successor needs a persistent-error DEADBAND** — slew only when |error| ≥ 2
   (or on N consecutive same-sign errors) so a settled estimator issues locally-smooth stamps.
   A deadband literal in Simulation would be a surface atom; expressing it as a composition of
   the existing `MaxSlewTicksPerUpdate` const (e.g. threshold = `MaxSlewTicksPerUpdate + 1`)
   or hosting the filter at the Networking call site are the two atom-free shapes — the
   successor ruling chooses with this document as its citation.
3. **No threshold, budget, or tuning value moves.** D-11a (the dead RTT input) remains dark
   and remains a defect on the books.

## 5. What this result does NOT claim

- No claim the reverted (standing) tree is healthy: row 11's findings stand — saturated
  estimator, margins that are NGO's accident.
- No claim the deadband shape is decided; only that un-deadbanded per-mint slewing is REFUTED
  as a convergence mechanism at this jitter level.
- The R6 soft-rate comparison is instrumented-vs-instrumented (R5), not against R2's
  uninstrumented envelope.
- Same envelope sentence as every D-3 result (§0).
