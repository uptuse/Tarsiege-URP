# Multiplayer D-3b closure and successor route

**CLOSED ADMINISTRATIVELY — 2026-08-14.** This is the scope-bounded closure required by
`POSTURE.md` row 19. It closes the activation bundle, not the behavioral budget. It authorizes no
new clock, cadence, correction, threshold, protocol, or trace mechanism.

## Disposition

**D-3b = activation landed, absorbing failure fixed, residual routed.**

- Activation landed: the owner-only client session composes the sole production
  `IOwnerPredictionPath`, accepts local commands, applies owner corrections through the prediction
  controller, and suppresses the competing owner transform path. Authoritative and host roles are
  guarded from carrying that path.
- The absorbing sequence-addressing failure is fixed: a correction that cannot resolve its
  acknowledged sequence is reported and does not silently consume an older history entry. History
  exhaustion and overflow remain named outcomes rather than latches that absorb later corrections.
- Row 18's remaining evidence is routed, not fitted. R9 remains characterization evidence and no
  further D-3b implementation row may train on it.

## Source census

| Contract | Live source |
|---|---|
| Prediction marker and authority refusal | `Runtime/Simulation/IOwnerPredictionPath.cs`; `OwnerPredictionPathGuard.cs` |
| Sole production implementation | `Runtime/Simulation/OwnerPredictionController.cs` |
| Predicting-owner composition and reset | `Networking/Simulation/SandboxSimulationSessionInstaller.cs` |
| Local command ingress, correction receive, prediction reporting, transform suppression | `Networking/Players/NetworkPlayerOwnership.cs` |
| Authoritative correction egress | `Networking/Simulation/OwnerCorrectionSendSystem.cs` |
| Sequence/history refusal policy | `Simulation/ReconciliationPlan.cs`; `Runtime/Simulation/OwnerPredictionController.cs` |

The census finds one production `IOwnerPredictionPath` implementation. No row-17 receipt-aged
projector, h6 headroom mechanism, or observation-deadband implementation remains in the live
networking source. The protocol surface is unchanged at v10 / `c84c03cf571ad49e`; golden SHA-256
is `44dc8771a34bac67f18d1a7beeb5e4663227a120d122500e781d7350535671e7`.

## Verification in the current Editor session

- Unity 6000.5.3f1 compiled the current tree with zero C# errors.
- Full PlayMode: 99 total, 93 passed, 6 inherited failures, 0 skipped. The failure set is the
  documented presentation/movement red set; no D-3b or networking test failed.
- Full EditMode ran 839 tests before the final content-registry cleanup. Its failure feed was
  capped at 25; the only networking failure shown was a test fixture with no registered weapon ID,
  repaired by giving the fixture the existing `Blaster` ID. A final full EditMode rerun belongs to
  the aggregate validation after the wire/content gates settle.
- Both §C9 gates are green after the current content and prefab-policy repairs. A2-008 remains a
  deliberate no-evidence skip unless a real console evidence log is supplied.

## Routed successor debt

These are explicitly outside D-3b and remain unresolved:

1. the RTT/window/designed-absolute-margin contract;
2. the five row-18 velocity hard corrections;
3. a fresh closed-loop result meeting soft corrections `<= 2.0/s` and thrust bias `< 0.3`;
4. B2-3's separate-process impaired divergence envelope;
5. the D-3 behavioral and D-11 host/dedicated parity verdicts.

Any future correction-clock work is a separately reviewed D-3 successor capable of owning atoms,
with fresh preregistration and fresh evidence. It is not another D-3b row.

## Not claimed

- no D-3 behavioral pass;
- no correction-budget pass;
- no B2-3 or D-11 pass;
- no inference that the five velocity hards are harmless;
- no release or scale verdict.
