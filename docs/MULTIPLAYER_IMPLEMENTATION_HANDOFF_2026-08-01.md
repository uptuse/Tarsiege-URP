# Multiplayer Implementation Handoff — 2026-08-01

Last updated: 2026-08-02

## Pause point

Multiplayer implementation is intentionally paused after stabilizing C3 and importing a tested but
unbound Phase C4 event/lifecycle foundation. Do not continue C4 integration, update protocol
goldens, bind a partial shipping manifest, or claim C4 or later roadmap phases complete until the
user explicitly resumes this lane.

Repository state at the pause:

- Branch: `master`
- HEAD: `eef4809dd4d51c97e7051f685339e69c156c95f7`
- Unity: `Tarsiege-URP@47449e40`, Unity `6000.5.3f1`
- Unity state at pause: not playing, not compiling, no test running, and ready for tools. A fresh
  script compile completed and the C4-focused EditMode suite passed 12/12.
  The only Console error is MCP package UI noise (`Connection verification failed: Bridge not
  running`), not a game/compiler error; the MCP session itself is connected and responsive.
- Worktree: extremely dirty, containing overlapping user, multiplayer, bot, visual, and tooling work
- C1/C2 and the accepted C3 slice are present and validated in the worktree but are not isolated in a
  safe integration commit. The C4 foundation is also uncommitted, incomplete, and not production-bound.

Never use `git reset`, `git clean`, `git stash`, branch switching, broad formatting, broad staging,
or mass Unity regeneration in this worktree. Do not assume an untracked file is disposable.

## Integrated commits already on `master`

| Commit | Accepted output |
|---|---|
| `221a513` | Phase E scale and G7 soak infrastructure |
| `01d0523` | C2 proposal docs |
| `c0868be` | C3 proposal docs |
| `02da497` | C4 proposal docs |
| `907fe0b` | dedicated-server stripping proposal docs |
| `5836edf` | StructureShatter proposal docs |
| `127f686` | B2 prediction/attachment integration design |
| `eef4809` | canonical content-manifest proposal docs |
| `811e6dd` | replay and observability cores |
| `a3fa602` | release-gate tooling |

## C1 and C2 status

C1 provides the serial 60 Hz host, two ordered movement substeps, command queue, fail-closed
capabilities, runtime bridges, and real-motor golden course. C2 provides stable collider identity,
deterministic query ordering, explicit overlap/overflow policies, authority-derived collider masks,
and `ISimWorldQuery` movement reads.

The last complete C1+C3 regression run before the final durability edits was:

- focused EditMode C1+C3 batch: **45/45 passed**, job
  `aaf6fbb722db4be29f49de21c30d19b2`
- focused PlayMode C1 plus GroundProbe poison-restore batch: **4/4 passed**, job
  `f6a8f223cbc54475b5f728b030998946`
- Unity Console after the final run: **0 errors**

Earlier C2-specific accepted jobs remain:

| Gate | Result | Unity job |
|---|---:|---|
| `Tarsiege.Tests.SimQueryOrderingTests` | 5/5 | `257f779a0438412aad4ba0f9be1e2e9d` |
| `Tarsiege.Tests.SimColliderRegistryTests` | 2/2 | `9725c72aced947d3ae021a02b2f12a0f` |
| `Tarsiege.Tests.UnityPhysicsWorldQueryTests` | 2/2 | `3c77696906564bbb87285e2926f8cd79` |
| `Tarsiege.Tests.WorldQuerySharedSceneTests` | 1/1 | `0fc7e20d52d0425397c80ac5bc940d98` |

C1 is still not shipping-scene complete. Runtime composition must not be bound with a fabricated or
partial content hash.

## Accepted C3 slice

The worktree now contains and compiles the following coherent C3 slice:

- deterministic state/codecs for PlayerMotor, GroundProbe header, EnergyPool, Health,
  WeaponController, AmmoInventory, and PackController;
- sealed adapter IDs 1 through 7 in `AvatarStateAdapterSet`, with stable layout fingerprint and
  table validation;
- stable ammo, pack, and weapon ID tables plus legacy authoring bridges;
- `AvatarGameplaySystem` at the weapons/actions phase, stepping Energy, Pack, then Weapon once per
  tick over EntityId-sorted actors;
- host/bootstrap actor registration and four-system pipeline composition;
- tick-based weapon cooldowns, state capture/restore, stable loadout fingerprints, deterministic
  EnergyPool stepping, fixed-slot ammo state, Health state, and Pack state;
- GroundProbe's gameplay-derived caches explicitly excluded from capture and proven overwritten by
  a PlayMode poison-restore test;
- every declared instance field in the seven avatar components classified with `[SimField]`;
- all mutable static arrays in the ammo/pack/weapon ID tables classified as `SimConfig`.
- WeaponController resolves authored weapon/ammo strings to stable IDs when a loadout is bound; the
  simulation tick uses the cached IDs and rejects an invalid replacement before mutating the live
  loadout;
- PackController's tick path uses `PackBehaviour` values rather than string matching;
- live pack deployables fail closed during capture/restore until C4 supplies lifecycle identity;
- an aggregate seven-adapter poison/restore/replay PlayMode gate now proves exact state for adapters
  2–7 and the diagnostic digest, plus the documented tolerance envelope for PhysX motor state.
- authoritative cloak visibility and its post-fire break are now tick-owned by PackController,
  captured as a schema-v2 deadline, restored into TargetableEntity, and triggered only after a
  successful WeaponController tick fire; CloakState is presentation-only material fading.

Focused acceptance evidence at this pause:

- cloak/pack/weapon/codec/field focused gate: 23/23, job
  `44f04278b1f947b0aedd0b5d20a12e41`
- complete focused C1–C3 EditMode set: 47/47, job
  `4a760abdee96448eb15c5c6c50cfaa67`
- C1, GroundProbe poison restore, and seven-adapter aggregate replay PlayMode set: 5/5, job
  `f5f4c8e2513145be8cc0671f0f6a2dae`
- scoped `git diff --check` on the C3 paths: clean

## C3 durability status

C3's planned durability closure is complete. `CloakState` still uses `Time.deltaTime` only for its
presentation fade; it no longer writes gameplay visibility. Remaining roadmap dependencies are:

1. Phase C4 lifecycle/event ownership has started but is not integrated into live session
   composition. It must own spawn/despawn/deployable identity before pack deployables or projectile
   restore can be durable.
2. Only after C3+C4 freeze should A2-006 be resolved by one conscious protocol-version bump and
   regenerated goldens/history.

MissileLock, projectile, and death deterministic migration remains C5 work; it was not smuggled into
the C3 closure.

## C4 checkpoint — foundation only, not accepted phase completion

The worktree contains a coherent C4 core foundation:

- the frozen event-key tuple `(sourceEntity, gameTick, actionSequence, perActionOrdinal)`, with
  server/projectile/environment lanes encoded in `actionSequence` rather than adding a competing
  identity shape;
- bounded committed-event storage, replay/retransmission suppression, deterministic ordering, and
  tick-local ordinal allocation;
- a simulation event router, simulation-tick scope, host tick-scope wiring, and an Editor guard that
  prevents the static `GameEvents` presentation bus from firing inside a simulation tick;
- a bounded, idempotent `EntityLifecycleService`, predicted-artifact registry, commit adapter, and
  local-cue suppression policy;
- focused lifecycle/event coverage: **12/12 passed**, Unity job
  `c0e4fd1aaab54916a69ffb490fe5fe24` after the final pause compile.

This is deliberately not called complete. The following work remains, in order:

1. Classify or redesign the twelve new mutable internal event-log/ordinal fields so A2-002 is green.
2. Resolve the A2-001 boundary finding in `SimulationEventRouter.BeginTick`; the checker currently
   treats the `context.Time.Tick` expression as forbidden wall-clock use and the implementation must
   be reviewed rather than blindly allowlisted.
3. Create a required `SimulationSessionCapabilities` composition bundle. It must inject the exact
   same committed log/router into lifecycle, cue, and commit systems, validate handlers and ordering,
   and make the old unavailable C1 lifecycle/event placeholders fail closed.
4. Add and register a bounded local-cue pump before committed effects. Defer predicted-artifact
   payload pumping until its C5 payload protocol is defined rather than inventing it in C4.
5. Supply a production Unity/NGO lifecycle backend and concrete handlers for all five current event
   types; add PlayMode host/replay/retransmission coverage.
6. Migrate pack deployables and direct `ObjectPool` lifecycle callers to durable entity identity,
   then make the legacy pool path an internal bridge.
7. Only after the complete C2/C3/C4 surface freezes, perform the single protocol version/golden/history
   update.

The live `SimulationHostBootstrap` still constructs `C1UnavailableEntityLifecycle` and
`C1UnavailableEventSink`, and `PhaseC1SimulationHostPlayModeTests` still expects four systems. Those
are the exact next composition seams; do not interpret the green C4 core tests as shipping wiring.

## Boundary and protocol state

At the final 2026-08-02 pause, after the C4 foundation import,
`Tools/check-simulation-boundary.sh` reports:

- A2-001: one C4 `SimulationEventRouter.BeginTick` finding requiring review
- A2-002: twelve unclassified C4 internal fields
- A2-003 through A2-005: green
- A2-007: green
- A2-008 allowlist/baseline: green, with evidence-log measurement skipped because none was supplied
- A2-006: two expected protocol-freeze findings

Current deferred A2-006 values:

- `SimulationConfig` golden: `c7ba221535d2a906` -> `6b86c1a414fac313`
- protocol fingerprint: `275a5cc1fbbd0077` -> `70ed77d8bb32e9aa`
- `SimulationProtocol.Version`: still `1`

Do not bless these values yet. C4 is incomplete and deliberately changes the same protocol surface.

## Protected integration paths

An outside worker must not edit, delete, move, format, stage, regenerate, or test through the shared
Unity Editor on any of these paths:

- `Assets/Scripts/Simulation/**`
- `Assets/Scripts/SimulationUnity/**`
- `Assets/Scripts/Runtime/Simulation/**`
- `Assets/Scripts/Runtime/Movement/{GroundProbe,PlayerMotor,AvatarStateAdapterSet,*StateAdapter}.cs`
- `Assets/Scripts/Runtime/Energy/**`
- `Assets/Scripts/Runtime/Core/{Health,HealthStateAdapter}.cs`
- `Assets/Scripts/Runtime/Weapons/{AmmoInventory,AmmoInventoryStateAdapter,WeaponController,WeaponControllerStateAdapter}.cs`
- `Assets/Scripts/Runtime/Packs/{PackController,PackControllerStateAdapter}.cs`
- `Assets/Scripts/Runtime/Core/GameEvents.cs`
- `Assets/Scripts/Runtime/Presentation/{CommitAdapterSystem,LocalCuePolicy}.cs`
- `Assets/Tests/EditMode/Simulation/**`
- `Assets/Tests/PlayMode/{PhaseC1SimulationHostPlayModeTests,WorldQuerySharedSceneTests,GroundProbeDerivedCachePlayModeTests}.cs`
- `Assets/Tests/PlayMode/C3AvatarAggregateReplayPlayModeTests.cs`
- the Runtime/EditMode/PlayMode asmdefs
- `Tools/boundary/**`
- `docs/MULTIPLAYER_IMPLEMENTATION_HANDOFF_2026-08-01.md`
- `docs/MULTIPLAYER_PARALLEL_BOARD.md`

They must also avoid scenes, prefabs, `ProjectSettings/**`, `Packages/**`, and every other currently
dirty file unless the user names the exact file as that worker's exclusive task.

Existing Fable bot files under `Assets/Scripts/Runtime/AI/**`, `Assets/Tests/EditMode/AI/**`, and
`Assets/Tests/PlayMode/BotCompetenceTests.cs` belong to the outside worker/user and must be preserved.
They are not accepted multiplayer C3 evidence.

## Shared-Editor warning

Several Claude/Fable desktop sessions were observed connected to the same project and Unity Editor.
They repeatedly entered PlayMode while C3 validation was running. Do not kill those processes
without the user's authorization, but do not allow them to use `Tarsiege-URP@47449e40` for new work.
An outside Unity worker needs a separate worktree, a separate Editor process, and its own MCP instance.

## Canonical manifest and later release blockers

The canonical-manifest proposal is not production binding. Known blockers include permanent collider
identity authoring, referenced gameplay-prefab coverage, a complete Player field audit, production
manifest build/bind/approval, remaining content classification, removal of string identity, and
gameplay-constant inventory.

Later release blockers remain unchanged: native Linux server evidence, R3 release-candidate evidence,
dedicated-server strip violations reaching zero, real scale/soak evidence, provider/live-fidelity
evidence, and final adversarial audit. Existing tooling or proposal tests are not substitutes for
those runtime artifacts.

## Resume order

1. Re-read this document and `docs/MULTIPLAYER_PARALLEL_BOARD.md`; inspect the dirty worktree before
   writing anything.
2. Reconnect Unity MCP to the exact instance, confirm no other worker owns the Editor, compile, and
   reproduce the C1-C3 jobs `4a760abdee96448eb15c5c6c50cfaa67` and
   `f5f4c8e2513145be8cc0671f0f6a2dae`, plus C4 job
   `c0e4fd1aaab54916a69ffb490fe5fe24`.
3. Close the seven numbered C4 checkpoint items above serially through one Unity writer. Start with
   boundary classification/review and the required session-capability bundle; do not jump directly
   to deployables.
4. Freeze C2+C3+C4 and perform the single A2-006 version/golden/history update.
5. Close the canonical manifest and shipping composition gates.
6. Continue StructureShatter, C5/C6, B2/D, then E/F/G evidence and final adversarial audit.

The copy-ready outside-worker prompt is stored in `docs/FABLE_SAFE_WORK_PROMPT.md`.
