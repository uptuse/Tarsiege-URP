# Sol B2 — owner prediction/reconciliation integration package

Status: **proposal only**. Nothing in this directory is a live Unity asset. No Unity compilation,
EditMode test, PlayMode test, target build, latency run, or visual validation is claimed.

This handoff targets the current durable C1 direction visible in this worktree and keeps the
architecture in `docs/MULTIPLAYER_DESIGN.md` and the ordering/gates in
`docs/MULTIPLAYER_PLAN.md` authoritative. It is intended for the main-checkout Unity MCP writer to
review and integrate after D-0/D-2 and the B2 divergence artifacts exist.

## Outcome

The proposal adds owner prediction without creating a second locomotion implementation or a second
clock:

1. The process-wide `SimulationHost` still owns the 60 Hz game tick and both 120 Hz movement
   substeps.
2. The owning client samples exactly one command immediately before its next local game tick,
   enqueues it locally, and sends the identical quantized command. Movement therefore waits for no
   round trip and begins no later than the next game tick.
3. Transport callbacks only parse, validate, unwrap wire ticks, and enqueue bounded data.
4. Reconciliation runs first at `AcceptAndValidateCommands`. A correction for post-tick state K
   restores K, replays K+1 through the last completed predicted tick with the existing pipeline and
   `SimulationExecutionMode.Replay`, then lets the current live tick continue normally.
5. Replay skips transport ingress, snapshot building, and committed-effect delivery. It re-executes
   deterministic mutations and the same `PlayerMotor.Tick` systems.
6. Typed movement tolerances decide whether to retain prediction, restore/replay with a presentation
   blend, or hard-snap/reset. Soft values remain unset until sized from B2; the frozen 2 m hard
   discontinuity allowance remains a ceiling, not a guessed tuning value.
7. Confirmation, speculative cues, reversible artifacts, and committed effects use separate bounded
   ledgers and explicit reset rules.

## Handoff map

| Artifact | Purpose |
|---|---|
| `EVIDENCE_AND_GAPS.md` | Evidence inspected, current-code findings, and non-evidence caveats |
| `INTEGRATION.md` | Exact tick lifecycle, ownership rules, queue bounds, tolerances, diagnostics, failures, and rollout |

The coordinator stopped this worker before proposed C# files, patch files, executable tests, or a
D3 preregistration artifact were authored. `INTEGRATION.md` contains concrete target seams, ordered
runtime behavior, named validation cases, metrics, and failure policies, but it is a design handoff
rather than an apply-ready patch set.

## Required integration order

1. Land/freeze D-0 diagnostic codes and D-1/D-2 command schema, acceptance windows, redundancy,
   rate/byte limits, and missing-command policy.
2. Produce B2-1/B2-2/B2-3 artifacts. Do not choose soft thresholds or an attachment quantum without
   them.
3. Implement the C1 seams described in `INTEGRATION.md` after reconciling them with the
   main-checkout implementation.
4. Land the pure prediction types and EditMode tests.
5. Wire the runtime aggregate, owner input source, correction RPC/inbox, and server correction sender.
6. Use Unity MCP to wait for compilation and clear every new console error before adding components
   or changing the player prefab/policy.
7. Run the proposed PlayMode gates, re-forge through the established editor path, then run the
   preregistered dedicated-server matrix. Host mode is not evidence.

## Explicit non-goals

- This package does not change a prefab, scene, asmdef, protocol table, golden vector, live script,
  or project setting.
- It does not select B2-derived soft tolerances, predicate quantum, blend length, velocity ceiling,
  event retention window, or disconnect budget.
- It does not claim cross-process bit identity. Cross-process typed divergence is measured and
  reconciled.
- It does not make remote players run gameplay prediction.
- It does not treat the B1 matrix's diagnostic trajectory-error field as a correction tolerance.

## Known merge blockers

The handoff must not be implemented until these are resolved in the protocol lane:

- C1 currently uses a monotonic `SimTick` (`ulong`) internally while D-1/D-3 wire sketches use a
  `uint` tick. This package preserves `SimTick` and unwraps the 32-bit wire value near the receiving
  frontier; narrowing the host tick is rejected.
- C1's `SimPlayerCommand.Sequence` is currently `uint`; the execution map freezes the wire sequence
  as `ushort`. One canonical `SequenceMath` implementation must replace all ad-hoc predicates.
- `PlayerMovementState.SimulationTick` is actually a per-substep motor counter and currently enters
  `DiagnosticStateDigest`. It must be renamed/treated as an integrator-step counter and excluded
  from cross-peer diagnostic equality, or replaced with the authoritative game tick with a movement
  schema/golden update.
- The current `SimCommandQueue` drains every arrival and reduces it to newest-per-entity. Prediction
  requires target-tick scheduling and retention of future commands; that behavior is a replacement,
  not an additive wrapper.
