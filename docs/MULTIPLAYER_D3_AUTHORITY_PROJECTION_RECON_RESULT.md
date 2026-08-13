> Measured under this preregistration; envelope bounded by B2-2's one-scene, same-process evidence; the separate-process envelope is UNCLAIMED pending B2-3.

# Multiplayer D-3 authority-projection recon result — row 16 RESIDUE; ordinal aging preserves the wrong phase

**FROZEN ON WRITING.** Written 2026-08-13 from the complete R5+R8 counted grids
under BUNDLE_PLAN §23. The exact ack-aged phase-locked candidate is smooth, but its
fixed-h4 stamps remain too far ahead of the server admission phase. P3 and P4 fail;
no implementation row follows from row 16.

## 1. Provenance

| | |
|---|---|
| Ruling | §23 commit `1964e3e`; causal/runtime clarification `9b895f7`; exact control pin `c616971`, all before the governed read |
| Analyzer | `Tools/analyze-d3-authority-projection.py`; SHA-256 `3ddcb90434686914d095460462d83d85f9d46d32f9af801687955347b356f1b1`; self-test passed |
| Frozen output | `Artifacts/d-3-authority-projection-recon-r5-r8.json`; SHA-256 `754dec117d86112571117f4b5dcdd772fb07b166b3be8876e15eaf489a1f5fea`; verdict `residue`, exit 1 |
| Inputs | R5 tree `8ff926147138`, R8 tree `234046e80967`; 48 rows each; protocol v10; surface `c84c03cf571ad49e`; preregistration `9e5f0d04…b401` |

The analyzer validates all 310,688 client mint pairs and independently scores 310,680
terminal accepted observations plus 1,242,174 recorded per-command window observations.
Actual duplicate/rejection labels are not replayed as candidate outcomes.

## 2. Frozen readings

| Reading | Result |
|---|---|
| P1 — completeness | **PASS 96/96.** Post-10 s coverage `255,560/255,560`; corrections joined `309,956/309,956`; bridge span max 1; first-base shift 0. |
| P2 — progression/smoothness | **PASS.** No illegal projected-authority or stamp step; 605 candidate non-unit increments total, maximum 9/row; raw-aged control 784. The frozen control has 27,246 non-unit increments and 81/96 rows above 50. |
| P3 — margin/window | **FAIL 68/96 rows.** Terminal p50 range `+9…+16` with histogram `{9:4, 10:14, 11:10, 12:14, 13:23, 14:8, 15:8, 16:15}`. Attempt-window future eligibility is 357,073 (`38,003` R5; `319,070` R8); stale is 0. |
| P4 — controls | **FAIL.** Candidate smoothness discriminates, but P3 fails. The control replay also yields 27,246 rather than the separately frozen 27,288 exact total, while reproducing the decisive 81/96 rows-above-50 count; the exact control pin therefore refuses rather than being waived. |

## 3. Finding

`sentStamp(Q) + (currentOrdinal - sentOrdinal(Q))` advances smoothly, but it advances the
client's command-space phase. It does not remove the per-connection offset that caused R8.
The phase lock correctly suppresses boundary jitter; it cannot turn an offset client clock
into server admission phase. R8's failure class therefore returns, amplified by fixed h4.

This is a useful separation: row 16 refutes mint-origin ordinal aging, not correction echoes,
phase locking, or the row-15 bridge. Smoothness and absolute phase are independent requirements.

## 4. Disposition

- Row 16 is recon-only residue. No runtime, Unity, trace, Simulation, wire, RTT, cadence, or
  validator-window change follows.
- The candidate and h4 may not be retuned inside row 16.
- A distinct receipt-aged candidate discovered in independent family exploration is training
  evidence only. If attempted, it must be pre-registered exactly and judged by a fresh full
  matrix with mandatory refusal; R5/R8 cannot serve as its validation set.
- Any implementation must retain sequence-to-stamp history beyond the four-entry resend ring,
  pin wrap/reset/despawn behavior, and measure real future/stale attempts, shutouts, cadence,
  correction bars, and attribution.
