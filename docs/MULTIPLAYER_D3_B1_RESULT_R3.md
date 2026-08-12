# Multiplayer D-3 Matrix Result R3 — the Row-8b Cadence Fix, Measured and REFUTED

**FROZEN on landing.** Measured under this preregistration; envelope bounded by B2-2's one-scene,
same-process evidence; the separate-process envelope is UNCLAIMED pending B2-3.

**Why an R3 exists:** row 8b (BUNDLE_PLAN §15) landed a client-side cadence fix — mint commands on
the sim tick, ship on the network tick — with a pre-registered expectation: *clean soft rates fall
from 3.75–3.97/s to ≤ 2.0/s, the thrust-bias fraction collapses, hard-snap counts stay at their
scenario-driven values.* R3 is that measurement. **The expectation is REFUTED and the fix is
REVERTED in the same change that lands this document.** R2 stays frozen as the pre-fix record.

## 1. Provenance

- Matrix: `Tools/d3-prediction-matrix.sh` under the SAME frozen preregistration
  (`docs/MULTIPLAYER_D3_PREREGISTRATION.md`, hash recorded in the manifest), output
  `Artifacts/d-3-prediction-matrix-r3/`, verdict **`measured`**, 27/27 runs `collected`, zero
  shutouts, dirty-log gate unloosened.
- Player: rebuilt at row-8b code (`82ac144`), **via `manage_build` defaults rather than
  PlayerBuilder's pinned options** (R2 used the pins). CAVEAT, recorded not dismissed: a build
  configuration difference is a confound in principle; the regression signal below is
  RTT-structured (clean-20 improves, RTT ≥ 50 storms), which a build config does not produce.
- Surface: byte-identical `c84c03cf571ad49e` (414 lines, `Artifacts/d3b-surface-r3/`) — the fix
  spent zero atoms, as pre-declared.
- Attribution tool: `Tools/analyze-d3-attribution.py` (row 8's, self-test green) re-run over R3 —
  verdict **`residue`** (exit 1): both pre-registered readings now FAIL.

## 2. THE HEADLINE — an attachment branch-disagreement storm at RTT ≥ 50

| Condition | hard snaps | of which attachment | hard p50 (m) | soft/s (budget 2.0) | vel-bias fraction |
|---|---:|---:|---:|---:|---:|
| clean-20 | **23** | 2 | 478.4 | 4.54 | 0.700 |
| impaired-20 | 918 | 892 | 0.0042 | ~5 | 0.620 |
| clean-50 | 3,737 | 3,708 | 0.0042 | 6.79 | 0.421 |
| impaired-50 | 1,023 | 1,002 | 0.0042 | ~5 | 0.615 |
| clean-100 | 3,498 | 3,475 | 0.0042 | 7.38 | 0.399 |
| impaired-100 | 890 | 868 | 0.0042 | ~5 | 0.631 |
| clean-150 | 982 | 958 | 0.0042 | ~5 | 0.603 |
| impaired-150 | 1,921 | 1,900 | 0.0042 | 5.94 | 0.563 |

- The hard-magnitude p50 of 0.0042 m says it plainly: **the trajectories agree; the ski-attach
  BOOLEAN disagrees**, persistently enough to exhaust the 2-tick branch grace at a storm rate.
  R2 had 0–2 attachment-hards per condition; R3 has up to 3,708.
- Soft rates ROSE (4.5–7.4/s clean vs R2's 3.75–3.97/s); the thrust-bias fraction did not
  collapse (0.40–0.70 vs R2's 0.72–0.77 — diluted by new corrections, not dissolved).
- **clean-20 alone moved the intended direction**: hard snaps 43 → 23, `rollback_history_exhausted`
  24 → 0, the 15.54 m settlement class gone from the median (p50 now 478 m, the course placement).
  On a loopback-clean link the cadence unification did what §15 predicted.

## 3. Reading — §15's mechanism was real but INCOMPLETE

The client mint/predict split was one half. The R3 storm localizes the other half **server-side**:
the ingress queue applies a late-but-in-window command at the CURRENT server tick rather than its
stamped one (`SimCommandQueue.cs` due-now application, already named by the §12 recon), and fills
hold the last input — so the server's per-tick input phase can sit one tick off the client's
prediction phase regardless of client-side minting. Attach/detach edges are phase-sensitive to
exactly this class of shift: a one-tick input offset flips the attach boolean at edge after edge,
which the branch rung then answers with hard snaps. Moving the client's mint clock changed stamp
timing enough to *excite* that seam at RTT ≥ 50 while genuinely fixing the loopback case.

## 4. Disposition — the pre-registered refusal, executed

§15 pre-registered: *"If the rate does NOT fall, the attribution missed a second mechanism — the
result reports it and row 8b does not claim the budget."* Both readings failed, and the fix
additionally regressed attachment behaviour — the forbidden momentum regression. Therefore:

1. **The row-8b code is REVERTED** in the change that lands this document. The tree returns to
   R2's measured behaviour (the R2 numbers are the standing record).
2. **The pins and the mechanism knowledge stand**: the phantom equation (one tick of thrust,
   0.5417 m/s, measured exactly), the cadence-split analysis, and this document.
3. **No threshold, budget, or tuning value moves.**
4. **The successor row's first deliverable is a SERVER-SIDE recon**: characterize the
   application-tick skew (stamp vs applied tick distribution, per condition, from existing
   traces — `command_accepted.delta` already carries it) and the attach-edge phase sensitivity,
   BEFORE any new fix is proposed. A fix that touches the ingress schedule is §C16 surface-adjacent
   and needs its own ruling.

## 5. What this result does NOT claim

- No claim the reverted tree is healthy: R2's findings (scenario-driven hard budget breach,
  ~3.9/s clean soft rate from the one-tick phantom) stand exactly as frozen.
- No claim about the build-config confound beyond its RTT-structure argument (§1).
- Same envelope sentence as every D-3 result (§0).
