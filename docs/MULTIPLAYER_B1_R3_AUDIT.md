# Multiplayer B1 r3 — Post-run Validity Audit

**Audit date:** 2026-08-01  
**Artifact:** `Artifacts/multiplayer-b1-final-20260801-r3`  
**Disposition:** retained as instrumentation-validation evidence; invalid for the B1 prediction decision

Claude Opus performed an independent read-only audit after r3 collection. Codex reproduced the
findings from the raw traces and installed Unity package sources. The audit found measurement
defects and one real scenario durability defect. No r3 threshold result will be used to pass or fail
unpredicted multiplayer.

## Blocking findings

1. **The impaired conditions were not 2% loss.** The harness supplied both
   `simLossPercent=2` and `simLossInterval=5`. Unity's network-simulator UI treats those as
   mutually exclusive modes. Observed command gaps were approximately 21.9%, consistent with an
   additional every-fifth-packet loss mode. Revision 2 uses percentage 2 and interval 0.
2. **The course reference failed its own calibration.** The three zero-delay repetitions disagreed
   by roughly 12.9–203.7 m at p95 against their median reference. Ordinal sample alignment and a
   path-length ratio cannot measure a nonlinear ski trajectory reliably. Scenario-time alignment
   is retained diagnostically; the decision gate uses fixed 100/200/300/400/450 m checkpoints.
3. **The two course lanes collided.** The closest player separation in each r3 calibration was
   about 1.9–2.4 m despite the preregistration claiming collision isolation. The replacement
   scenario disables cross-player collider pairs and records that setup in the trace.
4. **Combat accuracy was not deterministic.** The selected chaingun used global unseeded
   `UnityEngine.Random` spread and bloom, yielding an approximately 0.13 hit ratio even at zero
   latency. B1 now uses an explicit zero-spread evidence override while preserving the normal
   server weapon, damage, and confirmation paths.
5. **Network server-time regression repeated task phases.** Under loss, clients observed elapsed
   time moving backward, announced phase 1→0→1, and the server repeated course setup teleports.
   Client evidence time is now monotonic and the command/server commit paths reject phase
   regressions defensively.
6. **Hit-confirm measurements required protocol review.** r3's small hit sample and incorrect loss
   made nearest-rank p95 effectively a maximum. Replacement evidence must identify the actual
   firing command and confirmation directly and provide a sufficient deterministic sample.

## Replacement-run requirements

- The exact build must pass Networking EditMode and full PlayMode suites.
- Three fresh-process zero-delay calibrations must all cross the fixed map-space checkpoints and
  pass the fail-closed integrity gate before any counted condition is launched.
- Impaired run metadata and session traces must both report loss percent 2 and interval 0.
- Every run must contain exactly one barrier, course setup, combat setup, and monotonically ordered
  phase transition per client; a phase-regression event fails the run.
- Player-collision isolation and zero-spread evidence configuration must be explicit trace events.
- The old r3 artifact remains unchanged and excluded.
