> Measured under this preregistration; envelope bounded by B2-2's one-scene, same-process evidence; the separate-process envelope is UNCLAIMED pending B2-3.

# Multiplayer D-3 receipt-aged authority result — row 17 REFUTED; admission nearly held, attribution did not

**FROZEN ON WRITING — 2026-08-14.** This is the binding result for BUNDLE_PLAN §24 and
`Artifacts/d-3-prediction-matrix-r9/`. R5 and R8 selected/trained the exact receipt-aged h6,
width-2 candidate; they satisfy no validation gate. Fresh R9 decides J1–J3. J1 and J3 fail, so
the pre-registered refusal was executed in the same governed closeout without retuning.

## Provenance

| Item | Frozen reading |
|---|---|
| Preregistration | `docs/MULTIPLAYER_D3_PREREGISTRATION.md`, SHA-256 `9e5f0d04c1a88a367f2949827657f5722ea91a9717ae58e05f77c8078869b401`; §24 commit `1e546833` |
| Candidate | Runtime `2b605454`; final two boundary pins `6da815ac`; R5/R8 training only |
| Measured tree | `6da815aca36f`, branch `claude/hud-playtest-fixes`; manifest honestly records `dirty=true`, `dirty_count=862` |
| Player | Unity `6000.5.3f1`; release Mac `PlayerBuilder.BuildMacClient`; measured executable SHA-256 `663d9445231d789ad78cc14652f4a84c8d036fd9545d6504899646c64b50eccd` |
| Harness | status `passed`, verdict `measured`; calibration 3/3 and counted grid 24/24 collected; no missing condition or silent rerun |
| Surface | protocol v10; fingerprint `c84c03cf571ad49e`; golden `44dc8771a34bac67f18d1a7beeb5e4663227a120d122500e781d7350535671e7`; 414 lines; pre-run, post-analysis, and post-refusal surfaces byte-identical |
| Frozen artifacts | manifest SHA `1e9e1c5e95bc612487219f6609b726ae44e106a228263b95c15efa4e5eb6a7a8`; J1 `73ec729f8d2c766e3db5e1f8714f5b7729318c92282f38f3f50162469d872130`; J2 `bbe0720fc1e649d2c6690c0918dd3d3d4b73f041aec85e6642f55d2876180fa0`; J3 `71706ad1242a8cb561f31466e679c703c41d32efc7509728281d5606b51f5012` |

The measured Player was later overwritten by unrelated terrain work; R9 remains bound by the
manifest and collected run artifacts, but this result does not claim the old executable remains
rehashable at `Builds/Mac/`.

## Frozen readings

### J1 — FAIL, 47/48 rows

Every row was collected. Holds+skips pass at `0…49`; accepted-delta p50 passes at `+6…+8`;
actual `command_future=0`, `command_stale=0`, and command shutouts `0`. The grid contains
155,495 accepted commands and 466,200 duplicate observations, ratio `2.9981671436380593`.

One absolute gate fails: `clean-20-03/client-2` has 32 holds over 3,186 joined correction
intervals, off-mode `0.01004394 > 0.01`; that row's holds+skips are 49 and delta p50 is +6.
The miss is small, but §24 says ANY failure, not a confidence interval. No threshold moves.

### J2 — PASS, 8/8 conditions

Attachment corrections are 0 throughout. Soft rates are `3.9792…4.5738/s` and grid soft total
is `10,966 <= 12,618`. Hard snaps are `46…57 <= 60`. `rollback_history_exhausted` is
non-absorbing: every client has terminal RHX suffix zero.

### J3 — FAIL

Attribution verdict is `residue`, not `attributed`; unexplained hard corrections are `15`, not
zero. The hard decomposition is connect burst 227, placement 120, settlement 48, attachment 0,
and unexplained 15. Every condition contains at least one unexplained hard except none: clean
20 has 6, clean 100/150/50 have 1 each, impaired 100 has 2, impaired 20 has 2, and impaired
50/150 have 1 each. Protocol/surface invariants themselves pass.

## Disposition — pre-registered refusal executed

Row 17 is **REFUTED**. The exact experiment was removed without changing h6, width 2, validator
windows, correction thresholds, RTT behavior, wire, or Simulation:

1. `CorrectionAuthorityProjector` and its meta were removed.
2. The row-17 constant, projector field, sequence-to-stamp recording, correction staging,
   receipt-age arm, paired h6 call, and lifecycle resets were removed from
   `NetworkPlayerOwnership`.
3. Both row-17 focused test assets and metas were removed, including the two final boundary pins.
4. `NetworkPlayerOwnership.cs` is byte-identical to `2b605454^`: row 11's standing
   `EstimateSendTick(observed, rtt)` path and pre-row-17 lifecycle are restored.

Post-refusal Unity MCP compilation completed with zero console errors. The surviving estimator
and row-11 instrument set is 17/17 green. EditMode is 838 total, derived exactly from the last
851/808/42/1 SAME boundary minus the 13 green row-17 pins: 795/42/1, inherited red set unchanged.
Live PlayMode is 95/89/6/0 with the same six ambient presentation/movement reds. The on-disk
reddiff PlayMode XML was stale and was not used to overrule the live MCP result. Protocol v10,
fingerprint `c84c03cf571ad49e`, and the golden remain unchanged; the post-refusal surface compares
byte-for-byte equal to the R9 pre-run surface.

## What this result does not claim

- It does not validate or implement cadence unification. Cadence remains ineligible because
  J1–J3 did not all hold.
- It does not claim the clean `soft <= 2.0/s` or thrust-bias `< 0.3` target.
- It does not fit h6, width 2, windows, or thresholds to R9.
- It does not change wire, Simulation, RTT, correction delivery, or spend a protocol atom.
- It does not extend the evidence envelope beyond B2-2; B2-3 remains unclaimed.

The governed successor is a new ruling, not an implicit cadence implementation. It must explain
the single off-mode miss and the 15 unexplained hard corrections without reusing R9 as fresh
validation or tuning the refuted candidate.
