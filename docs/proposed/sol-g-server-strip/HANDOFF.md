# Bounded integration handoff

## Recommended serial order

1. Move the six contract/helper files and `B1ScenarioTimeline` with Unity MCP, preserving `.meta`
   GUIDs. Create the Evidence asmdef and move `B1ScenarioCoordinator` into it.
2. Replace the Networking asmdef, add `Tarsiege.Networking` to Runtime's references, and compile.
   Stop on a cycle or any remaining Runtime type consumed by core Networking.
3. Import the adapter contract and Runtime implementation. Add
   `NetworkPlayerRuntimeAdapter` to `Player.prefab` through Unity MCP.
4. Refactor `NetworkPlayerOwnership` to resolve the interface, fail closed when absent, and delegate
   input sampling, role gating, spawn placement, simulation registration/queueing, local-player
   notifications, and weapon evidence. Do not yet delete the old path until tests cover parity.
5. Import a client observer in the supplied `!UNITY_SERVER` assembly, migrate the camera/audio/
   renderer toggles there, validate client ownership, then delete `SetOwnerPresentation` and all
   concrete presentation fields/lookups from Networking.
6. Harden the R2 policy (direct Runtime/Presentation; transitive Cinemachine), add planted fixtures,
   and require zero with `--no-baseline`.
7. Build the Linux Dedicated Server. Inspect Unity BuildReport and native ELF dependencies. If URP,
   Input System, Cinemachine, Animation Rigging, graphics, or audio survives, split legacy Runtime
   presentation code; do not baseline it.

Each step is a rollback boundary. The Unity MCP writer should commit only after clean compilation,
clean console, and the focused tests for that step.

## Acceptance checklist

- [ ] `Tarsiege.Networking.asmdef` has no Runtime, Presentation, Cinemachine, URP, Input System,
      Animation Rigging, UI, or audio reference.
- [ ] Core Networking sources name none of `PlayerAvatar`, `PlayerMotor`, `PlayerInputRelay`,
      `CameraModeController`, `CameraDirector`, `Cinemachine*`, `Camera`, `AudioListener`, or
      `Renderer`.
- [ ] `check-server-strip.sh --no-baseline` exits 0 with zero violations.
- [ ] A planted direct Runtime edge, direct Presentation edge, and transitive Cinemachine edge each
      fail the gate.
- [ ] Missing Runtime adapter stops registration and command application with a visible error.
- [ ] Dedicated server has no local command source and never creates/runs the presentation observer.
- [ ] Owner client enables input and local camera; remote client cannot steal the Cinemachine brain;
      remote world representation remains visible.
- [ ] Server keeps motor/gameplay authority and registers/unregisters exactly once.
- [ ] Existing sender, sequence, finite, range, scenario, timeout, queue-overflow, and evidence
      behavior remains covered.
- [ ] Domain-reload-disabled session restart leaves no stale adapter/observer/static subscriber.
- [ ] Linux server BuildReport contains no client presentation assembly or forbidden package payload.
- [ ] `verify-server-elf.sh` passes on the native Linux server ELF.
- [ ] One dedicated server plus two standalone clients passes the B1/evidence topology; host mode is
      not substituted.

## Risks

- Moving `IMatchAuthority`/`ISessionControl` changes assembly ownership while preserving namespace.
  Editor/test asmdefs may need explicit Networking references.
- The candidate Runtime adapter mirrors current behavior but was not compiled. Event ordering,
  `PlayerMotor` startup, missing spawn points, and duplicate registration need Unity tests.
- `NetworkPlayerCommandSample` currently uses UnityEngine value types. This is legal for Networking's
  present asmdef, but a future no-engine network contract would need pure equivalents.
- The presentation observer implementation is not supplied. A static event installer risks reset
  order with domain reload disabled; prefer an idempotent client bootstrap and tests.
- Removing renderers from a shared network prefab can break remote visibility. If assets themselves
  must be absent from server builds, use a separate client presentation shell and prove its build
  exclusion; do not merely deactivate it at runtime.
- `Tarsiege.Runtime` still directly references client packages. Reversing the edge proves core
  Networking purity, not final binary stripping. BuildReport/ELF are authoritative.
- Evidence assembly intentionally references Runtime. It must not be mistaken for the core network
  boundary or silently included in a shipping flavor without an explicit decision.

## Exact limitations of this worker result

- No live Unity file or asset was modified.
- No candidate C# file was imported or compiled by Unity.
- No EditMode, PlayMode, dedicated-server build, BuildReport, ELF, or two-process behavior test was
  run for the proposal.
- The current tree's adopted static gate was run and reproduced 13 violations; it was expected red.
- The supplied Networking, Evidence, and Presentation asmdefs are complete candidate files.
- The adapter interface and Runtime adapter are complete design candidates but not compile-proved.
- The `NetworkPlayerOwnership` refactor, presentation observer, policy patch, planted fixtures, and
  Unity tests remain for the coordinator/integration writer.
