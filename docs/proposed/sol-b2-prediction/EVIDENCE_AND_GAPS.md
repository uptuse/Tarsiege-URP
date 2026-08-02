# Evidence inspected and current-code gaps

## Sources inspected

The proposal was prepared from the following local sources on 2026-08-01/02 workspace state:

- `docs/MULTIPLAYER_DESIGN.md`, especially §C1–§C6, §C10, §C13–§C16
- `docs/MULTIPLAYER_PLAN.md`, Phase B1, Phase B2, Phase C, and Phase D
- `docs/MULTIPLAYER_B2_D_EXECUTION_MAP.md`, B2-1/B2-2/B2-3 and D-0 through D-5
- `docs/MULTIPLAYER_B1_PREREGISTRATION.md`
- `docs/MULTIPLAYER_B1_RESULT.md`
- `Artifacts/multiplayer-b1-final-20260801-r7/{manifest,analysis,calibration-analysis}.json`
- current C1 source/proposals under `Assets/Scripts/Simulation/**`,
  `Assets/Scripts/SimulationUnity/**`, `Assets/Scripts/Runtime/Simulation/**`,
  `Assets/Scripts/Runtime/Movement/{PlayerMotor,PlayerMotorStateAdapter}.cs`, and
  `docs/proposed/phase-c1/**`
- current ingress/ownership code in
  `Assets/Scripts/Networking/Players/NetworkPlayerOwnership.cs`
- the incomplete sibling proposal under `docs/proposed/phase-d-prediction/**`

## B1 facts used

The counted r7 artifact identifies commit `32b2318083c0`, Unity `6000.5.3f1`, a dirty build, and
`dedicated+2-standalone` topology. Its result is failed: seven of eight conditions passed and
`impaired-150` failed. That condition reports:

- input-to-authoritative-motion p95: 25.204 ms;
- hit-confirm p95: 228.595 ms;
- 722 authoritative fired rounds and 722 hits;
- failures in zero tick overruns, sessions/clients, and authoritative discontinuity.

`MULTIPLAYER_B1_RESULT.md` attributes the invalid repetitions to 10 and 40 `tick_overrun` records,
backlogs as high as 38 ticks, and unexpected discontinuities beyond 2 m. The document explicitly
keeps owner prediction/reconciliation required and assigns the stall/discontinuity cluster as a
regression case. This package uses that cluster only as a named regression input. It does not infer
causality from network impairment and does not convert B1's diagnostic trajectory error into a
prediction tolerance.

## Unity MCP observation

Unity MCP reported one running `Tarsiege-URP` Editor at `/Users/koshy/Tarsiege-URP`, Unity
`6000.5.3f1`, idle and not compiling or running tests. The active scene was untitled/unsaved. The
console query returned MCP bridge/port warnings and one bridge-verification error; it did not return
gameplay compilation or test evidence. No Editor mutation was performed from this worktree.

## C1 assets worth preserving

- One process-wide 60 Hz `SimulationHost`, with retained accumulator debt and a fatal partial-tick
  latch.
- One sealed `SimPipeline` with two named movement substeps and stable system ordering.
- Explicit `SimulationAuthority` and `SimulationExecutionMode` in `SimContext`.
- A pure `Tarsiege.Simulation` assembly and Unity-facing adapter assembly.
- Typed `PlayerMovementState` capture/restore plus exact and diagnostic hashes.
- A bounded, thread-safe command ingress seam and named acceptance stage.
- A single `PlayerMotor.Tick` implementation reached through `ISimMovementActor`.

These are integration points, not disposable B2 scaffolding.

## Gaps that block correct owner prediction

1. **No tick on a command.** `SimPlayerCommand` has a sequence but no target game tick, so the server
   cannot apply a command at a declared tick or distinguish a future command from a stale one.
2. **Newest-wins drain loses scheduled intent.** `SimCommandQueue.DrainAtAcceptance` empties the ring
   and applies at most one newest command per entity. Redundant packets or multiple scheduled ticks
   arriving together collapse into one value.
3. **No owner pre-tick sampler.** The host advances one or more ticks inside `Advance`; an `Update`
   sender cannot guarantee exactly one sample for every game tick during catch-up.
4. **No replay context override.** `SimContextFactory.Create` always uses its construction-time mode.
5. **No replay stage range.** `SimPipeline.Tick` always includes ingress, snapshots, and committed
   effects. Replaying the whole method would recursively reconcile, consume transport data, and
   duplicate external output.
6. **No prediction aggregate registration.** `PlayerMotorStateAdapter` exists but the bootstrap does
   not compose per-owner capture/restore history.
7. **Internal/wire tick width mismatch.** C1 uses `SimTick.Value : ulong`; the D execution map uses
   `uint` on commands/corrections without an explicit unwrap seam.
8. **Sequence width mismatch.** C1 uses `uint`; the frozen D-1 sketch uses `ushort`.
9. **Digest contains a non-network clock.** `PlayerMovementState.SimulationTick` increments once per
   movement substep and is not the authoritative game tick, yet it is part of the diagnostic digest.
10. **Effects are only classified.** `SimulationEffectLayer` and `SimulationEventKey` exist, but no
    bounded replay-aware artifact/cue/commit ledgers or confirmation frontier exist.
11. **Current B1 ingress still uses wall time.** Command pacing and timeout use
    `Time.realtimeSinceStartupAsDouble`; acceptance has sequence ordering but no tick window,
    per-peer byte/rate budget, or bounded held-input policy.
12. **Current owner-authoritative NetworkTransform scaffolding must be removed.** Owner prediction
    must simulate input locally while the server remains the only gameplay authority; owner-written
    position is not reconciliation.

## Sibling proposal gaps

The existing `docs/proposed/phase-d-prediction` candidates contain useful typed divergence and fixed
history ideas, but their README references absent files (`INTEGRATION.md`, several proposed source
files), assumes `uint` history instead of preserving C1's `SimTick`, and does not supply the C1 replay
seams or effect-frontier implementation. This package treats it as design input, not runnable code.
