# Let Gravity Wait — Phase C Execution Map

**Written:** 2026-08-01, against working tree at `32b2318` (dirty) while A2 is still landing.
**Scope:** how Phase C of [`MULTIPLAYER_PLAN.md`](MULTIPLAYER_PLAN.md) is cut into executable bundles.

| This document holds | This document does not hold |
|---|---|
| Work decomposition, dependency order, file/type/test manifests, validation gates, proof designs, done criteria | Invariants or contracts — those are [`MULTIPLAYER_DESIGN.md`](MULTIPLAYER_DESIGN.md), cited by `§C` anchor |
| Reconciliation notes against the tree at the commit above | Phase sequence or budgets — those are [`MULTIPLAYER_PLAN.md`](MULTIPLAYER_PLAN.md) |
| Gaps found while reconciling, flagged as `G#` | Decisions — a new decision needs an [`adr/`](adr/) record |
| Bundles `C1`–`C6` | Bundles `E*`/`F*`/`G*` — those are [`MULTIPLAYER_E_G_EXECUTION_MAP.md`](MULTIPLAYER_E_G_EXECUTION_MAP.md), which shares the `Tools/boundary/a2/` TSV mechanism but no bundle IDs and no owned files with this map |

**Nothing here re-opens a settled contract.** Where this map adds a mechanism (a new assembly, a new
lint rule, a new TSV), it is named as *the implementation of* an existing `§C` clause, and the clause
is cited. Where reconciliation found the tree disagreeing with a contract, it is filed as a gap, not
as a contract amendment.

**Volatile numbers in §0 are as-measured on 2026-08-01 and will rot.** They are here because a
decomposition has to be argued against a real tree; re-measure with the two commands in §0.4 before
citing any of them.

---

## 0. Reconciliation against the tree

### 0.1 What A2 actually built

`Assets/Scripts/Simulation/` — 9 files, currently **untracked** (`git status` shows `?? Assets/Scripts/Simulation/`).
`Tarsiege.Simulation.asmdef` sets `noEngineReferences: true`, `autoReferenced: false`, `references: []`.
`SimulationDurabilityTests.SimulationAssembly_HasNoUnityEngineDependency` asserts the isolation at
runtime, so §C1's inner boundary is compiler-enforced *and* test-enforced. That is real and done.

| File | Ships |
|---|---|
| `SimulationPrimitives.cs` | `SimTick` `SimTime` `SimVec3` `EntityId` `PredictionId` `ComponentTypeId` `StableContentId` `StableColliderId` `ContentHash256` `SimulationAuthority` `SimulationExecutionMode` `SimulationConfig` `SimulationProtocol` (Version 1, 60 Hz, 2 substeps, 128 history, 16 rollback) |
| `SimulationCapabilities.cs` | `SimColliderClass` `SimRaycastQuery` `SimQueryHit` `ISimWorldQuery` · `EntityLifecycleKind/Request/Result` `IEntityLifecycle` · `SimulationEffectLayer` `SimulationEventKey` `SimulationEvent` `ISimEventSink` `ISimMutationSink` `ISimDiagnostics` `IDeterministicRngStreams` · **`SimContext`** |
| `SimulationPipeline.cs` | `SimStage` (11 stages, numbered, append-only) `ISimSystem` `SimPipeline` (Register / Seal / Tick / CopyScheduleTo) |
| `SimulationState.cs` | `SimFieldClass` `SimFieldAttribute` `StateValidationResult` `StateHashBuilder` (FNV-1a-64 + `AppendQuantized`) `IComponentStateAdapter` `ComposedStateAdapterRegistry` (`ExactStateHash` / `DiagnosticStateDigest` / `CaptureAll` / `RestoreAll` / `ValidateAll`) |
| `SimulationContent.cs` | `SimulationContentKind` `SimulationContentEntry` `SimulationContentManifest(+Builder)` (SHA-256, ID-sorted) `NetworkDeliveryPolicy` `ProtocolMessageDescriptor` `ProtocolMessageRegistry` `StableIdRegistry<T>` |
| `EntityPolicy.cs` | 7 §C11 policy enums + `EntityPolicy` |
| `DeterministicRng.cs` / `DeterministicRngStreams.cs` | PCG, `AlgorithmVersion = 1`, `RngStream{Movement, WeaponSpread, ProjectilePresentation, Ai, WorldEvents, Spawn}`, `RngState` capture/restore |
| `PlayerMovementState.cs` | 15 fields, all `[SimField(SimState)]`, `Validate`/`AppendExact`/`AppendDiagnostic` + `PlayerMovementStateCodec` (`ByteSize = 77`) |

Runtime side: `Assets/Scripts/Runtime/Movement/PlayerMotorStateAdapter.cs` — the **only**
`IComponentStateAdapter` in the tree, `ComponentTypeId(1)`.

Guardrails: two non-overlapping §C9 gates.
`Tools/boundary/` (Roslyn, `.github/workflows/boundary.yml`) owns `Runtime/**` + `Networking/**` with a
144-finding ratchet. `Tools/check-simulation-boundary.sh` (rg, `.github/workflows/multiplayer.yml`)
owns `Assets/Scripts/Simulation/**` at zero tolerance plus rules A2-003…A2-008, with a 26-fixture
`--self-test` suite. Both currently report their intended shape.

### 0.2 What Phase C inherits as empty contract

This is the load-bearing observation of the whole reconciliation:

> **`SimPipeline` has no registered `ISimSystem` in shipping code. `ISimWorldQuery`, `IEntityLifecycle`,
> `ISimEventSink`, `ISimMutationSink` and `ISimDiagnostics` have no production implementation.
> `SimContext` is never constructed outside `SimulationDurabilityTests`.**

A2 built the contract surface and one adapter. **Nothing in a running Tarsiege session goes through it.**
`PlayerMotor.Update` still owns its own accumulator (`PlayerMotor.cs:406`), still calls static
`Physics` through `GroundProbe` (`PlayerMotor.cs:727`, `:771`, `:947`), still calls
`_health.ApplyDamage` mid-tick (`PlayerMotor.cs:495`), and `Health.ApplyDamage` still ends in
`Destroy(gameObject)` (`Health.cs:97`). Phase C is the phase that puts a body inside the contract.

### 0.3 Gaps found while reconciling

| # | Gap | Evidence | Disposition |
|---|---|---|---|
| **G1** | **Resolved: `StructureShatter` was misfiled as simulation.** | The script and its `.meta` now live under `Assets/Scripts/Runtime/Presentation/`; the GUID is preserved. `Tools/boundary/boundary check` is green at 73 simulation / 42 presentation files, SIM001 76/76 and SIM003 13/13. | No baseline bump was taken. The independent durability findings in [`MULTIPLAYER_STRUCTURE_SHATTER_AUDIT.md`](MULTIPLAYER_STRUCTURE_SHATTER_AUDIT.md) remain a presentation hardening task, not a simulation-boundary blocker. |
| **G2** | **`Tools/boundary` has no self-test.** The rg gate has 26 planted fixtures; the Roslyn gate has none. | `Tools/boundary/README.md`, `Tools/boundary/boundary` — no `--self-test`, no fixture tree. | A2's gate is *"the guardrails fail a deliberately-planted violation of each rule in §C9."* Half of it is unproven. C1 adds fixtures (§C1 bundle, lint delta). |
| **G3** | **`boundary.json`'s role table is inferred from directory names and was never reviewed.** Every per-rule number is downstream of it. | The file says so in its own `$comment`. G1 is the first bill for it. | C1 reviews the table as a named deliverable. 8 of the 67 predicted-loop findings (§5.2) sit in files whose role is in doubt. |
| **G4** | **§C1's outer boundary does not exist.** No `Tarsiege.Simulation.Unity`, no `Tarsiege.Presentation`. `Tarsiege.Networking` references `Tarsiege.Runtime` **and** `Unity.Cinemachine` directly. | `Tarsiege.Networking.asmdef`. §C1: *"`Tarsiege.Networking` … must never reference Presentation, UI, Cinemachine, URP, audio."* | **Partially in C.** C1 creates `Tarsiege.Simulation.Unity` (§C1 names it; C2 needs it). The `Tarsiege.Presentation` extraction that would let Networking drop its Runtime edge is **not** C scope — it is a whole-tree move with no Phase C deliverable depending on it. Recorded here so it is not lost; belongs before the Phase D dedicated-server stripping gate. |
| **G5** | **A transport callback writes live simulation input.** `SubmitInputRpc` calls `_avatar.SetExternalInput(...)` inside the RPC. | `Assets/Scripts/Networking/Players/NetworkPlayerOwnership.cs:260` vs §C16 *"Network callbacks only validate, parse, and enqueue bounded data."* | **Minimal fix in C1, full fix in D.** C1 must give the RPC a bounded queue drained at `AcceptAndValidateCommands`, or C's restore/replay proofs race a transport thread and mean nothing. Acceptance windows, rate limits, wrap rules and fuzzing stay Phase D per the plan. |
| **G6** | **Reclassified after live-code review: reset touches gameplay and presentation caches, but the recursive value is presentation-only.** | Current `PlayerMotor` reads `GroundProbe.Normal`; only `PlayerAnimationDriver` reads `VisualNormal` / `_smoothedNormal`. `Probe` recomputes gameplay `_normal` from spatial queries before the motor consumes it. | Do **not** expand protocol state merely to preserve visual smoothing. C3 still needs a poison restore-then-replay test. If that test proves gameplay divergence before the next probe, fix the ordering/cache seam; otherwise explicitly classify the smoothed normal as presentation and keep it out of SimState. |
| **G7** | **`Explosion.Apply` iterates a `Dictionary<Health, Entry>`.** Enumeration order over object references is not stable across processes. | `Explosion.cs:44`. §C6: results ordered by *"quantized distance, then stable entity/collider role ID"*. | C5. Damage order changes who dies first when two targets are within one lethal splash. |
| **G8** | **`AmmoInventory` is keyed by `string`.** Two `Dictionary<string,int>`, enumerated for any capture. | `AmmoInventory.cs:26-62`. §C7 forbids string hashing in the protocol; §C8 says identity is never a name. | C3. Needs a `StableContentId` ammo-type key before it can be captured canonically. |
| **G9** | **Local evidence-log gate is calibrated; native CI authority is still reporting-only.** | A2-008 passes against `Builds/Logs/mac-client.log`, but `.github/workflows/multiplayer.yml` keeps `a2-evidence` `continue-on-error: true`. | Local C evidence may rely on the clean, bounded log gate. C6 must turn the native CI lane into an enforcing authority after its runner baseline is measured; until then CI alone cannot prove the console prerequisite. |

### 0.4 Entry criteria — check before starting C1

```bash
Tools/boundary/boundary check                 # must print "at or below baseline"; currently green after G1
Tools/check-simulation-boundary.sh --self-test && Tools/check-simulation-boundary.sh
git status --porcelain                        # Assets/Scripts/Simulation/** must be committed, not untracked
```

Phase C starts when: A2's six items are committed; **both** gates are green; `Tools/generate-status.sh`
has been re-run so `STATUS.generated.md` reflects the post-A2 tree (it currently reports 163 files
and 71 simulation; the tree is at 167 and 74).

---

## 1. Dependency DAG

### 1.1 Nodes and edges

```
                        ┌──────────────────────────────────────────┐
                        │  C1  Host, context, and the outer         │
                        │      boundary  (§C1 §C3 §C4 §C16 ingress) │
                        └───────────────┬──────────────────────────┘
                    ┌───────────────────┼───────────────────┐
                    ▼                   ▼                   ▼
        ┌────────────────────┐ ┌──────────────────┐ ┌──────────────────────┐
        │ C2  World queries  │ │ C3  Aggregate    │ │ C4  Lifecycle and    │
        │     (§C6 §C10)     │ │     + contract 1 │ │     committed effects│
        │                    │ │     (§C6 §C10.1) │ │     (§C5 §C6)        │
        └─────────┬──────────┘ └────┬────────┬────┘ └────────┬─────────────┘
                  │                 │        │               │
                  │                 │        └───────┬───────┘
                  │                 │                ▼
                  │                 │      ┌──────────────────────────┐
                  │                 │      │ C5  Death, damage and    │
                  │                 │      │     projectile migration │
                  │                 │      │     (§C5 §C6 §C7)        │
                  │                 │      └────────────┬─────────────┘
                  └────────┬────────┴──────────────────┬┘
                           ▼                           ▼
                 ┌────────────────────────────────────────────────┐
                 │ C6  Completeness analyzer + cross-process       │
                 │     divergence harness  (§C9 §C10.2 §C13)       │
                 └────────────────────────────────────────────────┘
```

Edges, and **why each one is real** (an edge with no forcing reason is a scheduling mistake):

| Edge | Forcing reason |
|---|---|
| C1 → C2 | `UnityPhysicsWorldQuery` compiles into `Tarsiege.Simulation.Unity`, which C1 creates. |
| C1 → C3 | Adapters are exercised by capturing *between ticks*; without a host owning tick boundaries there is no defined moment to capture at. |
| C1 → C4 | The lifecycle service and the commit adapter run at `CommitConfirmedEffects` — a pipeline stage that only exists once the pipeline runs. |
| C3 → C5 | Splitting `Health.ApplyDamage` into layer 1 + layer 3 requires `HealthStateAdapter` to already carry `Current`, or the split silently drops health from the capture set. |
| C4 → C5 | Plan, verbatim: *"Build committed-event and entity-lifecycle paths **before** migrating death and projectile behaviour, because `Health.ApplyDamage` currently destroys the GameObject and no state restore can undo that."* |
| C2, C3, C4 → C6 | The analyzer asserts registry completeness against the adapter set (C3) and the classified surface (C2, C4). |
| C5 → C6 | C6's gate must re-run after C5 or it certifies a tree that no longer exists. Only the *final gate* depends on C5; C6's harness construction does not. |

**Non-edges, stated so nobody adds them:** C2 ↮ C3 (the world query is injected as an interface; C3
tests against a deterministic fake). C2 ↮ C4. C3 ↮ C4 (see the file-ownership split in §1.3).

### 1.2 Parallel waves

| Wave | Runs | Concurrency |
|---|---|---|
| 0 | **C1** | Serial. The spine. Nothing else may start. |
| 1 | **C2 ∥ C3 ∥ C4** | Three agents, no shared owned file. |
| 2 | **C5**, with **C6's harness construction in parallel** | C6 builds `Tools/divergence-two-process.sh` + the analyzer against the wave-1 tree while C5 lands. |
| 3 | **C6 gate** | Re-run everything against the post-C5 tree. |

Rebasing rule: wave-1 bundles rebase onto C1 before their first commit; C5 rebases onto C3+C4; C6
rebases onto C5. No bundle merges with a red gate — see §7.

### 1.3 File ownership — the conflict map

Parallelism is only real if two bundles never edit the same file. Ownership is **exclusive**; a bundle
that needs a change in a file it does not own files it as a follow-up, it does not sneak it in.

| File | Owner | Nature of edit |
|---|---|---|
| `Assets/Scripts/SimulationUnity/**` (new) | C1 creates, C2 extends | C1: engine-facing host/context factory/null capabilities only; this assembly references Simulation, never Runtime or Networking. C2: `UnityPhysicsWorldQuery`, `SimColliderRegistry`. Disjoint files inside one folder. |
| `Runtime/Movement/PlayerMotor.cs` + `Runtime/Simulation/PlayerMotorSystem.cs` | **C1 then C2** | Runtime owns the `PlayerMotor` bridge because Runtime may reference Simulation.Unity, while Simulation.Unity must not reference Runtime. C1 owns drive-mode entry points and two stage-specific system instances; C2 owns the three cast sites (`:727 :771 :947`). **No third bundle touches `PlayerMotor.cs`.** |
| `Runtime/Movement/GroundProbe.cs` | C2 | Casts (`:65 :98 :111`) → `ISimWorldQuery`; explicitly classify `_smoothedNormal` as presentation only after C3's poison replay proves gameplay never consumes it. |
| `Runtime/Core/Health.cs` | **C3 (attributes only) then C5 (behaviour)** | C3 adds `[SimField]` to `Current`, `maxHealth`, `team`, `category`, `destroyOnDeath`, `damageModifier`. C5 splits `ApplyDamage`. Merge rule: **attributes land first**, always. |
| `Runtime/Energy/EnergyPool.cs`, `Weapons/AmmoInventory.cs`, `Weapons/WeaponController.cs`, `Packs/PackController.cs` | C3 | Clock → tick, classification, adapters. |
| `Runtime/Core/GameEvents.cs`, `Runtime/Core/ObjectPool.cs` | C4 | Commit channel; pool becomes lifecycle-internal. |
| `Runtime/Weapons/Projectile.cs`, `HomingMissile.cs`, `Explosion.cs`, `MissileLock.cs`, `Flare.cs`, `DeployableMine.cs`, `DeployableWeaponDef.cs`, `HitscanWeaponDef.cs`, `BeamWeaponDef.cs` | C5 | Whole-file migration. |
| `Networking/Players/NetworkPlayerOwnership.cs` | C1 | Ingress queue only (G5). C5 does **not** touch it; hit confirmation stays Phase D. |
| `Tools/boundary/boundary.json` | C1 | Role table review (G3) + the new `SimulationUnity` role. One owner, or the table forks. |
| `Tools/boundary/baseline.json` | Every bundle, **append-only downward** | Re-record after each bundle's cleanup. A bundle that *raises* a count has failed. |
| `Tools/check-simulation-boundary.sh` + `Tools/boundary/a2/**` | C1 (A2-009), C6 (A2-010) | Two disjoint rules. |
| `Assets/Tests/**` | Per bundle, new files only | No bundle edits another's test file. C1 may *extend* `FixedStepEquivalenceTests`; nobody else may. |

---

## 2. The bundles

Every bundle carries: mandate · contract anchors · files · types · tests · lint delta · MCP gate ·
done criteria · failure modes. "Done" is a command and an expected output, never a judgement.

---

### C1 — Simulation host, context, and the outer boundary

**Mandate.** Make `SimContext` real. One process-wide 60 Hz authoritative tick builds one context and
runs one sealed `SimPipeline`. Two distinct registered movement systems, at `MovementSubstep1` and
`MovementSubstep2`, each call `PlayerMotor.Tick` once. The host does **not** run the whole pipeline
twice; doing so would execute every other stage twice and tick movement four times.

**Anchors.** §C1 (assembly direction) · §C2 (60 Hz, 2 substeps, overrun is a metric) · §C3 (stage
order) · §C4 (the only capabilities) · §C16 (ingress discipline, minimal).

**Files — new**

| Path | Holds |
|---|---|
| `Assets/Scripts/SimulationUnity/Tarsiege.Simulation.Unity.asmdef` | `references: ["Tarsiege.Simulation"]`, `noEngineReferences: false`, `autoReferenced: false`. **Never** references `Tarsiege.Runtime`, `Tarsiege.Networking`, URP, Cinemachine, UI, Input System. |
| `.../SimulationHost.cs` | `MonoBehaviour`. Owns the fixed-step accumulator at `SimulationProtocol.AuthoritativeTickRate`, `maxCatchUpTicks`, and `SimTick`. Builds the `SimContext` once per tick and calls `SimPipeline.Tick` once. Reports backlog beyond the per-frame catch-up budget through `ISimDiagnostics` and retains that accumulator debt for later frames — **never absorbs or drops it** (§C2). Exposes registration without naming Runtime types, then seals before the first tick. |
| `.../SimContextFactory.cs` | Assembles `SimContext` from the registered capability instances. Single construction site. |
| `.../NullSimCapabilities.cs` | `NullWorldQuery` (returns 0 hits), `NullEntityLifecycle` (applies, never duplicates), `NullEventSink`, `NullMutationSink`, `CountingDiagnostics`. Lets C1 ship before C2/C4 and lets C3 test against a fixed world. |
| `Assets/Scripts/Simulation/SimCommandQueue.cs` | Bounded ring of parsed input intents keyed by `(EntityId, sequence)`. Pure; no engine types. Drained at `AcceptAndValidateCommands`. This is the §C16 landing site for G5. |

**Files — modified**

- `Assets/Scripts/Runtime/Simulation/PlayerMotorSystem.cs` — Runtime-side bridge. Two instances use
  stable IDs 1 and 2 and stages `MovementSubstep1` / `MovementSubstep2`; each calls
  `motor.Tick((float)context.Time.SubstepSeconds)`. Runtime may depend on Simulation.Unity; the reverse
  dependency is forbidden.
- `PlayerMotor.cs` — add `public bool DrivenExternally { get; set; }`. When set, `Update` performs
  **render interpolation only** and never ticks. `Tick(float dt)` stays public and unchanged in
  behaviour. Delete nothing: `FixedStepEquivalenceTests` and `AttachmentDeterminismTests` both drive
  `Tick` directly and must keep passing untouched.
- `Tarsiege.Runtime.asmdef` — add `"Tarsiege.Simulation.Unity"`. Do not add Runtime or Networking to
  `Tarsiege.Simulation.Unity.asmdef`.
- `NetworkPlayerOwnership.cs:260` — `SubmitInputRpc` enqueues into `SimCommandQueue` instead of calling
  `_avatar.SetExternalInput`. The host applies the newest accepted command at
  `AcceptAndValidateCommands`. **Validation logic is unchanged** — the existing `sender_mismatch` /
  `duplicate_or_out_of_order` / `non_finite` / `range` checks stay exactly where they are; only the
  *application* moves. Windows, rate limits and wrap rules remain Phase D.
- `Tools/boundary/boundary.json` — G3 role-table review; add `Assets/Scripts/SimulationUnity/**` as a
  new role `simulation-unity`. `StructureShatter.cs` is already under Presentation and needs no exception.

**Tests**

| Test | Assembly | Asserts |
|---|---|---|
| `SimulationHostTickTests.HostRunsExactlyTwoSubstepsPerAuthoritativeTick` | PlayMode | `motor.SimulationTickCount` advances by exactly 2 per host tick over 480 host ticks. |
| `SimulationHostTickTests.HostDrivenGoldenCourseMatchesDirectTick` | PlayMode | Host-driven trace vs the `FixedStepEquivalenceTests` direct trace: ≤ 0.02 m position, ≤ 0.02 m/s velocity, **zero** attachment mismatches. Same tolerances as the existing test — it is the same claim, and C1 must not weaken it. |
| `SimulationHostTickTests.OverrunIsReportedNeverAbsorbed` | PlayMode | Inject a stall > `maxCatchUpTicks`; `SimulationDiagnostics.TickOverrunObservations` increments and **no logical tick is skipped** (§C2). |
| `SimPipelineSealTests.ProductionPipelineIsSealedBeforeFirstTick` | EditMode | `SimPipeline.IsSealed` is true at the host's first tick; registering after seal throws. |
| `SimCommandQueueTests.*` | EditMode | Bounded capacity; oldest dropped with a diagnostic, never silently; duplicate sequence discarded idempotently (§C16). |
| `SimulationUnityBoundaryTests.AssemblyReferencesAreOneWay` | EditMode | `typeof(SimulationHost).Assembly` references neither `Tarsiege.Runtime` nor `Tarsiege.Networking` — the runtime twin of §C1, matching the existing `SimulationAssembly_HasNoUnityEngineDependency`. |

**Lint delta.** New rule **A2-009 — `Tarsiege.Simulation.Unity` forbidden APIs**, in
`Tools/check-simulation-boundary.sh`, zero tolerance. `Physics.*` and `CharacterController` are
**allowed** (that is the assembly's purpose); `Time.*`, `Input`, `UnityEngine.Random`, `GameEvents`,
`NetworkManager`, `Instantiate`, `Destroy` are forbidden. Add `sim_unity_root` to `a2/config.tsv` and
fixtures `rule-9-simunity-forbidden-api` + `unable-7-simunity-root-missing`, following the existing
fixture contract in `a2/fixtures/README.md`.
Also **G2**: add `Tools/boundary/fixtures/` and `boundary --self-test`, one planted violation per
SIM001–SIM007, each asserting its exact code.

**Done**

```bash
Tools/boundary/boundary check                       # at or below baseline, and StructureShatter is gone from it
Tools/boundary/boundary --self-test                 # NEW: 7 planted violations, 7 exact codes
Tools/check-simulation-boundary.sh --self-test      # 28 fixtures (26 + 2 new)
Tools/check-simulation-boundary.sh                  # A2-001…A2-009 all OK
```
Plus the MCP gate (§3) with EditMode filter `Tarsiege.Tests.Simulation` and PlayMode filter
`SimulationHostTickTests`, and: `TarsiegeSandbox.unity` contains **exactly one** `SimulationHost`.

**Failure modes.** (a) `DrivenExternally` defaults wrong and the motor double-ticks — the
`HostRunsExactlyTwoSubstepsPerAuthoritativeTick` count assertion is the only thing that catches it, so
it must assert an exact count, never "greater than". (b) The pipeline is never sealed, and a late
`Register` silently reorders the schedule. (c) The command queue is drained at the wrong stage and
input lands one tick late — visible only as a uniform 16.7 ms feel regression, which no gate here
detects; the golden-course equivalence test is the guard.

---

### C2 — Deterministic world queries

**Mandate.** Every `Physics.*` call reachable from a tick goes through `ISimWorldQuery`, with the
ordering, limits and overflow behaviour §C6 requires, and every collider that can be hit carries a
`StableColliderId`.

**Anchors.** §C6 (world queries, canonical ordering, per-class prediction policy) · §C10 (shared-scene
fixtures, not isolated `PhysicsScene`).

**Files — new**

| Path | Holds |
|---|---|
| `Assets/Scripts/SimulationUnity/UnityPhysicsWorldQuery.cs` | `ISimWorldQuery` over PhysX. Sorts by **quantized distance, then `StableColliderId`** — never Unity instance ID (§C6). Result buffer is caller-supplied; a full buffer signals deterministic overflow, and the query records a `ISimDiagnostics` counter. |
| `.../SimColliderRegistry.cs` | `Collider → (StableColliderId, EntityId, SimColliderClass)`. Populated at scene load from a `SimColliderAuthoring` component; an unregistered collider hit is a **hard, named** diagnostic, never a silent skip. |
| `.../SimColliderAuthoring.cs` | Serializes `stableColliderId` + `SimColliderClass`. |
| `Assets/Scripts/Simulation/SimQueryOrdering.cs` | `QuantizeDistance(float, float quantum) → uint` and the comparator. Pure, unit-testable without Unity. Quantum is a `SimulationConfig` value so §C8 hashes it. |

**Files — modified.** `GroundProbe.cs` (`:65 :98 :111`), `PlayerMotor.cs` (`:727 :771 :947` —
`BallisticClearsSurface`, `SnapToSurface`'s ground sample, `SampleDown`). Layer masks travel as the
`uint LayerMask` field `SimRaycastQuery` already carries, so `GameLayers` never crosses the assembly
edge.

**Tests**

| Test | Assembly | Asserts |
|---|---|---|
| `SimQueryOrderingTests.TiedDistancesBreakOnStableColliderId` | EditMode | Two hits at identical quantized distance sort by ID, both directions of insertion. |
| `SimQueryOrderingTests.OverflowIsDeterministicAndReported` | EditMode | `results.Length` hits returned, closest-first, counter incremented. |
| `SimQueryOrderingTests.NeverSortsByInstanceId` | EditMode | Reflection/source assertion that `GetInstanceID` appears nowhere in `SimulationUnity`. |
| `WorldQueryParityTests.MotorTraceIsIdenticalThroughTheAdapter` | PlayMode | The golden ski course through `UnityPhysicsWorldQuery` produces a trace **bit-identical** to the pre-migration static-`Physics` trace. This is a refactor; anything but identity is a behaviour change. |
| `WorldQueryParityTests.SharedSceneMultiAvatarOrdering` | PlayMode | Two avatars + a projectile in one scene; overlapping queries return a stable order across 100 repeats. §C10 forbids resting on one-avatar fixtures. |
| `SimColliderRegistryTests.UnregisteredColliderIsNamedNotSkipped` | PlayMode | Hitting an unregistered collider yields a diagnostic naming the collider, and the query does not silently drop it. |

**Lint delta.** SIM005 in `PlayerMotor.cs` (1) and `GroundProbe.cs` (2) → **0**; re-record baseline.
The remaining `SIM005` counts belong to C5 and to Phase F.

**Done**

```bash
Tools/boundary/boundary check     # SIM005 for PlayerMotor.cs and GroundProbe.cs is 0 in the re-recorded baseline
Tools/check-simulation-boundary.sh
```
MCP gate with PlayMode filter `WorldQueryParityTests`, EditMode filter `SimQueryOrderingTests`.

**Failure modes.** (a) Quantum too coarse and genuinely different hits tie, making the ID tie-break
the *primary* sort — the ordering test must include a case where quantized distances legitimately
differ by one. (b) The registry is populated at `Awake` but terrain colliders register later, so early
ticks see an empty registry: registration must be asserted complete before the host's first tick.
(c) `RaycastAll` overflow silently truncates the *nearest* hits if the buffer fills before sorting —
the implementation must select-then-sort, not sort-a-truncated-set.

---

### C3 — The avatar aggregate and restore completeness

**Mandate.** Every predicted component of the avatar owns a versioned `IComponentStateAdapter`; the
composed registry captures the whole avatar; and contract 1 (§C10) is *proved* — with a failure that
names the missing field.

**Anchors.** §C6 (classification, typed composed adapters, three hashes) · §C10 contract 1.

**Files — new** (`Assets/Scripts/Runtime/…/…StateAdapter.cs` + a `…State.cs` record in
`Assets/Scripts/Simulation/`, mirroring the existing `PlayerMovementState` + `PlayerMotorStateAdapter`
pair exactly — that pair is the template and must not be re-invented):

| `ComponentTypeId` | Component | Notes |
|---:|---|---|
| 1 | `PlayerMotor` | **exists** |
| 2 | `GroundProbe` | `_normal`/`Grounded`/`GroundAngle` are `DerivedCache` recomputed by `Probe`; `_smoothedNormal` is currently consumed only by `PlayerAnimationDriver` and should be `Presentation` if the poison replay confirms that live fact. Decide with a test, not a comment. |
| 3 | `EnergyPool` | `Value` → `SimState`; `_regenBlockedUntil` → `SimTick` deadline, `SimState`. Kills `EnergyPool.cs:33,35,77,85`. |
| 4 | `Health` | `Current` → `SimState`. **Attributes only in this bundle.** |
| 5 | `WeaponController` | `_nextFireTime` → tick deadline; `_spinupTime`, `_bloom`, `_slot`, `_fireHeld`, `_triggerQueued` → `SimState`. `_triggerQueued` is the pressed-edge latch §C2 says is consumed once at `WeaponsAndActions`. |
| 6 | `AmmoInventory` | **G8**: `Dictionary<string,int>` → `StableContentId`-keyed, fixed-order array. |
| 7 | `PackController` | Timers → ticks. |

`Assets/Scripts/Runtime/Movement/AvatarStateAdapterSet.cs` — builds and **seals** the
`ComposedStateAdapterRegistry` for one avatar. Registration order is irrelevant (`Seal` sorts by
`ComponentTypeId`), which is the §C6 *"fixed, generated order"* guarantee.

**Tests.** The contract-1 proof, in full, is §4.1. Summary of the four tests it decomposes into:
`RestoreCompletenessTests.RoundTripReturnsExactHash`,
`.RestoreThenReplayReproducesTheHashTrace`,
`.PoisonedFieldsAreAllRestored` ← **this is the one that names the field**,
`.EveryFieldInTheRegistryIsClassified`.
Plus `SchemaVersionTests.RejectsUnknownSchemaVersion` and
`.DefaultConstructionIsValid` — §C6 requires both to be defined.

**Lint delta.** SIM001 → 0 for `EnergyPool.cs` (4), `WeaponController.cs` (3), `PackController.cs` (1),
`CloakState.cs` (1). Adding classification to the *Runtime* assembly is not covered by either gate
today — that hole is closed by C6's analyzer, and until then `EveryFieldInTheRegistryIsClassified` is
the only enforcement. Say so in the bundle's PR description.

**Done**

```bash
Tools/boundary/boundary check    # SIM001 zero for the four files above
```
MCP gate with EditMode filter `RestoreCompletenessTests` and PlayMode filter
`RestoreCompletenessTests` (the replay test needs a live PhysX scene).
**A restore-completeness failure must print `Type.Field`.** Verify by deliberately deleting one field
from one codec and confirming the failure message names it. Record that verification in the PR.

**Failure modes.** (a) The poison test uses reflection and silently finds nothing because the
`BindingFlags` miss private fields — assert a nonzero poisoned-field count first. (b)
`CharacterController`'s internal state is not addressable: `RestoreSimulationState` toggles
`_controller.enabled` to move the transform (`PlayerMotor.cs:302-305`), and the controller's internal
collision cache is not part of any capture. **This is an accepted §C10 contract-1 limitation** — bound
it with a test that restores and replays 240 ticks and reports the residual, rather than pretending it
is zero. (c) An adapter is written but never registered; only C6's analyzer catches that, so until C6
lands, `AvatarStateAdapterSet` must assert `registry.Count == 7`.

---

### C4 — Entity lifecycle and committed effects

**Mandate.** Nothing in gameplay calls `Instantiate`, `Destroy` or `ObjectPool` directly. Domain events
are recorded, classified into the four §C5 layers, and translated into VFX/audio/UI/telemetry by one
commit adapter, once, after confirmation.

**Anchors.** §C5 (three layers, 2a/2b split, the confirmation frontier, the event key) · §C6 (lifecycle
is centralized) · §C11 (stable type ID, lifecycle owner).

**Files — new**

| Path | Holds |
|---|---|
| `Assets/Scripts/SimulationUnity/EntityLifecycleService.cs` | `IEntityLifecycle` over `ObjectPool` + NGO. Assigns `EntityId`/`PredictionId`, validates authority, records spawn/despawn for late join and replay, makes repeats idempotent (`EntityLifecycleResult.WasDuplicate` already exists for this), integrates pooling without changing network identity. |
| `.../PredictedArtifactRegistry.cs` | Layer 2a. `PredictionId → instance`; merge on authoritative arrival, cancel on timeout. Timeout is a `SimTick` count, not seconds. |
| `Assets/Scripts/Simulation/CommittedEventLog.cs` | Records `SimulationEvent`s with `SimulationEffectLayer`. Dedups on `SimulationEventKey` = `(sourceEntity, gameTick, actionSequence, perActionOrdinal)` — already defined, do not redesign. Trims at **frontier = last acked authoritative tick**, retaining rollback window (16 ticks) + reliable-retransmission window. Resets on reconnect/hard snap. |
| `Assets/Scripts/Runtime/Presentation/CommitAdapter.cs` | The **only** translator from confirmed `SimulationEvent` to `GameEvents`, VFX, audio, UI, telemetry, progression. Runs at `CommitConfirmedEffects`. Never runs when `context.IsReplay`. |
| `Assets/Scripts/Runtime/Presentation/LocalCuePolicy.cs` | Layer 2b. At-most-once per local action key; never replayed; never repeated on confirmation; a server rejection leaves the cue as cosmetically uncorrectable (§C5, verbatim). |

**Files — modified.** `GameEvents.cs` — add a `[Obsolete]`-style guard, or an assert, that raising from
inside a tick throws in Editor builds; simulation must record instead. `ObjectPool.cs` — becomes
`internal` to the lifecycle service (its `PoolRunner` coroutine already survives sessions via
`ResetStatics`; keep that).

**Tests**

| Test | Asserts |
|---|---|
| `LifecycleIdempotenceTests.RepeatedSpawnRequestIsADuplicateNotASecondEntity` | `WasDuplicate == true`, one instance. |
| `LifecycleIdempotenceTests.PooledReuseKeepsNetworkIdentity` | Rent/return across three cycles; `EntityId` stability rules hold. |
| `PredictedArtifactTests.MergeAdoptsAuthoritativeAndCancelsOnTimeout` | Both branches; timeout is tick-counted. |
| `CommittedEventTests.EmittedOnceUnderReplay` | Replay 32 ticks over a tick that emitted a death: the commit adapter fires **zero** additional times. |
| `CommittedEventTests.EmittedOnceUnderRetransmission` | Same reliable event delivered three times: one commit. §C5 — *"'Emitted once' means at-most-once locally, under replay **and** retransmission."* |
| `CommittedEventTests.OrdinalDistinguishesTwoSameTypeEventsInOneTick` | Two kills in one tick both commit. |
| `FrontierTrimTests.KeysOlderThanBaselineAreDiscardedOnReconnect` | Frontier reset drops stale keys, and a post-reset duplicate is **not** suppressed by a stale key. |
| `LocalCuePolicyTests.CueNeverReplaysAndNeverRepeatsOnConfirmation` | Rollback + confirmation = one cue. |

**Lint delta.** SIM003/SIM004 unchanged for now — C4 builds the destination, C5 moves the callers. That
is deliberate: a bundle that both builds a mechanism and migrates callers cannot be reviewed.

**Done.** MCP gate with EditMode filter `Tarsiege.Tests.Lifecycle`, PlayMode filter
`CommittedEventTests`. Plus: `rg -n "ObjectPool\.(Rent|Return)" Assets/Scripts/Runtime` returns only
`EntityLifecycleService` and presentation-role files.

**Failure modes.** (a) Dedup keys never trimmed → unbounded growth over a multi-hour soak; the frontier
test must assert the retained-key count is bounded, not merely that trimming happens. (b) The commit
adapter subscribes to `Health.Died` "just for now" and the layer-3 discipline is bypassed on day one.
(c) `perActionOrdinal` is a `ushort` — define and test wrap behaviour, or two events 65 536 apart in
one tick collide. (d) Server-originated events have no player `actionSequence`; §C5 says they use a
server action stream in that slot — the log must reject a zero `actionSequence` rather than treat all
server events as one key.

---

### C5 — Death, damage, and projectile migration

**Mandate.** The damage path stops being irreversible. Projectiles move onto the sim clock, the world
query, deterministic spawn and the lifecycle service.

**Anchors.** §C5 (layers 1/3, predicted death is a state flag) · §C6 (canonical ordering) · §C7
(no `UnityEngine.Random` in the boundary).

**The `Health.ApplyDamage` split** (`Health.cs:73-99`), in order:

| Today | After |
|---|---|
| `Current = Mathf.Max(0, Current - amount)` | **Layer 1.** Unchanged, always re-executed on replay. |
| `Damaged?.Invoke` / `Changed?.Invoke` | **Suppressible** mutation notification (§C5 requires this explicitly), or presentation moves to a post-confirmation channel. |
| `GameEvents.RaiseDamageDealt` (`:91`) | **Layer 3.** Recorded as a `SimulationEvent`; the C4 commit adapter raises it. |
| `Died?.Invoke` + `GameEvents.RaiseObjectDestroyed` (`:95-96`) | **Layer 3.** Recorded. |
| `if (destroyOnDeath) Destroy(gameObject)` (`:97`) | **Deleted.** Death becomes an `IsDead` `SimState` flag. Despawn is a committed effect the server owns, executed through `IEntityLifecycle`. §C5: *"Predicted death never calls `Destroy` on a network object."* |

Existing `Health.Died` subscribers to re-point at the commit channel: `Generator.cs:27`,
`RepairableSwitch.cs:73`, `VehicleRoot.cs:59`, `PlayerAnimationDriver.cs:100`, `RespawnManager.cs:90`,
`TargetDummy.cs:54`, and `B1ScenarioCoordinator.cs:486` (`Damaged`). **`B1ScenarioCoordinator` is a B1
evidence file — do not modify it.** It sets `destroyOnDeath = false` (`:483`), so it is unaffected by
the deletion; confirm that and leave it alone.

**Projectile migration** (`Projectile.cs`): `Update` → `ISimSystem` at `ProjectilesAndCollisions`;
`_launchTime`/`_fuseAt`/`_dieAt` (`:94 :95 :113 :118 :129`) → `SimTick` deadlines; `ProjectileSweep`
(`:35`) → `ISimWorldQuery`; `ObjectPool.Return` (`:228`) → `IEntityLifecycle.Despawn`;
`ImpactPresentation.Spawn` (`:227`) → layer 2b cue. Same treatment for `HomingMissile`, `DeployableMine`,
`Flare`, `MissileLock`. `HitscanWeaponDef` and `HomingMissile` each hold one `UnityEngine.Random` use
(SIM002 ×2) → `RngStream.WeaponSpread` / `RngStream.Ai` (§C7 names both explicitly).

**G7 — `Explosion.Apply`.** Replace the `Dictionary<Health, Entry>` enumeration (`:44`) with a
fixed-capacity array sorted by **quantized distance, then `StableColliderId`**. `Physics.OverlapSphere`
(`:25`) and `Physics.Linecast` (`:55`) → `ISimWorldQuery`. Declare and test the result limit and
overflow behaviour (§C6).

**Tests**

| Test | Asserts |
|---|---|
| `DeathIsReversibleTests.CaptureRestoreAcrossADeathReturnsTheSameHash` | Capture before a lethal hit, apply it, restore, replay: identical hash trace. **The test that proves the whole bundle.** |
| `DeathIsReversibleTests.PredictedDeathNeverDestroysANetworkObject` | The GameObject survives a predicted lethal hit; only a confirmed one despawns. |
| `SplashOrderingTests.TwoTargetsInOneSplashResolveInStableOrder` | 200 repeats, identical order and identical who-dies-first. |
| `SplashOrderingTests.OverflowIsDeterministic` | More targets than the result limit: the same subset every time. |
| `ProjectileClockTests.FuseAndLifetimeAreTickExact` | A fuse set for 30 ticks detonates on tick 30 at 60 Hz and at a stalled frame rate. |
| `ProjectileReplayTests.RollbackDoesNotDuplicateAnImpactEvent` | Rollback 16 ticks over an impact: one commit. |
| `WeaponSpreadTests.SpreadIsSeededNotUnityRandom` | Same seed, same spread; `UnityEngine.Random.state` is untouched. |

**Lint delta.** SIM003 → 0 for `Health.cs`, `PackController.cs`, `DeployableMine.cs`,
`DeployableWeaponDef.cs`. SIM004 → 0 for `Health.cs`. SIM001 → 0 for `Projectile.cs` (7),
`HomingMissile.cs` (4), `MissileLock.cs` (3), `Flare.cs` (3), `DeployableMine.cs` (4). SIM002 → **0
project-wide**. SIM005 → 0 for the weapons set.

**Done**

```bash
Tools/boundary/boundary check
rg -n "Destroy\(gameObject\)" Assets/Scripts/Runtime/Core/Health.cs   # no match
```
MCP gate with PlayMode filter `DeathIsReversibleTests` and `SplashOrderingTests`.

**Failure modes.** (a) A subscriber to `Health.Died` is missed and silently never fires again — enumerate
the seven call sites above and assert each in a test. (b) `destroyOnDeath` becomes dead configuration
but stays serialized on ~10 prefabs (`PrefabForge.cs:1688` and friends); leaving it live is worse than
removing it, because it reads as a working switch. Decide and record. (c) `RespawnManager` destroys the
corpse (`:63 :111 :139`) — that is a harness-role file, so the Roslyn gate does not see it, but it is
in the death path. Route it through the lifecycle service or state, in this bundle, why it is safe.

---

### C6 — Completeness analyzer and cross-process divergence

**Mandate.** Make completeness *mechanical* rather than reviewed, and produce the contract-2
measurement §C10 asks for — without claiming bit identity.

**Anchors.** §C9 (analyzer graduation; "no build counts as evidence") · §C10 contract 2 · §C13
(component-level diagnostics).

**Part A — the classification analyzer.** §C6: *"an unclassified mutable field in a simulation component
fails the build."* Today that is enforced only inside `Assets/Scripts/Simulation` (A2-002, rg) —
`Runtime/**` is not covered by either gate. Add rule **SIM008** to `Tools/boundary` (Roslyn, semantic
model, `appliesTo: ["simulation"]`): a mutable instance field of a type that implements
`IComponentStateAdapter`, or is registered into a `ComposedStateAdapterRegistry`, with no `[SimField]`,
is an error. Two companion checks:

- **SIM009 — registry completeness.** Every type in the `simulation` role that declares any
  `[SimField(SimFieldClass.SimState)]` field **must** be registered in a `ComposedStateAdapterRegistry`.
  This is the anti-rot mechanism: it is what makes a *future* predicted component unable to escape the
  aggregate silently. Without it, C's completeness proof is true on the day it lands and false a month later.
- **A2-010 — predicted-loop debt is zero.** New `Tools/boundary/a2/predicted-loop.tsv` listing the 16
  C-core files (§5.2). The rule fails if any of them holds a nonzero entry in
  `Tools/boundary/baseline.json`. That converts "clock migration covers only what the predicted loop
  touches" from a sentence into a gate. Reads `baseline.json` with awk, per the script's
  no-jq/bash-3.2 portability contract.

Both `Tools/boundary --self-test` (added in C1) and `check-simulation-boundary.sh --self-test` gain
planted fixtures for the new rules. **G9**: the local evidence baseline is calibrated and passes;
measure it on the native CI runner, then delete `continue-on-error` from the `a2-evidence` job and add
`--require-evidence` — the workflow comment already names the exact two lines.

**Part B — the divergence harness.** Full design in §4.2. Deliverables:
`Tools/divergence-two-process.sh`, `Tools/analyze-divergence.py`,
`Assets/Scripts/Simulation/GoldenCourse.cs` (the single source for the scripted command stream, shared
by the EditMode tests, the PlayMode tests and both processes), and
`docs/MULTIPLAYER_C_DIVERGENCE_RESULT.md` (the measurement, written once, never hand-edited after).

**Tests.** `DivergenceHarnessTests.SelfReproducibleInOneProcess` — the same gate
`AttachmentDeterminismTests.SelfReproducible` applies to the two-process harness: two runs in one
process must be identical, or every cross-process number is noise. `ComponentDiagnosticTests.
FirstDifferingComponentIsNamed` — inject a one-bit difference in one component and assert the report
names that component and its typed error values (§C6: *"a bare mismatch is undiagnosable at 60 Hz"*).

**Done**

```bash
Tools/boundary/boundary check --self-test && Tools/boundary/boundary check
Tools/check-simulation-boundary.sh --self-test && \
  Tools/check-simulation-boundary.sh --require-evidence --evidence-log Artifacts/ci/editmode.log
Tools/divergence-two-process.sh --ticks 3600 --out Artifacts/divergence
```
Last command produces `Artifacts/divergence/report.md` with: first differing tick, first differing
**component**, `_attached` disagreement rate per ski-minute, and p50/p95/max position and velocity
delta envelopes. **A number is the deliverable. There is no pass threshold in Phase C** — the threshold
belongs to B2 and D, and inventing one here would be a contract this design does not offer.

**Failure modes.** (a) SIM009 is written against the registration *call site* and a registry built by
reflection defeats it — require explicit registration. (b) The harness's two processes drift on
something trivial (frame pacing, a stray `Time.time`) and the measurement reads as a determinism
failure; the self-reproducibility gate and a fixed initial-state blob are what separate signal from
setup error. (c) Someone reads "cross-process hashes matched" as a guarantee. §C10 is explicit: two
processes may well agree; nothing may depend on it. The report must state that on its first line.

---

## 3. The Unity MCP validation gate

### 3.1 Prerequisite — met

`Packages/manifest.json` has `com.coplaydev.unity-mcp` at `v10.0.0`. The live editor instance
`Tarsiege-URP@47449e40` is connected and reports `/Users/koshy/Tarsiege-URP` as its project root.
Set that exact instance active after any bridge or domain reload before running the sequence below.

### 3.2 The standard sequence — run for every bundle, in order

| # | Call | Pass condition |
|---|---|---|
| 1 | `read_console` `{action: "clear"}` | Clean slate; otherwise step 3 measures the previous run. |
| 2 | `refresh_unity` | Compilation completes. |
| 3 | `read_console` `{action: "get", types: ["error"], format: "detailed", includeStacktrace: true, count: 200}` | **Zero entries.** A compile error here ends the gate — no test result from a stale assembly counts. |
| 4 | `run_tests` `{mode: "EditMode", groupNames: [<bundle filter>], includeFailedTests: true, includeDetails: true}` → poll `get_test_job` `{job_id}` until `status != "running"` | Zero failed, zero errored; the expected test count is nonzero. **Assert the count** — a filter that matches nothing returns "0 failed". |
| 5 | `run_tests` `{mode: "PlayMode", groupNames: [<bundle filter>], …}` → poll `get_test_job` | Same. |
| 6 | `read_console` `{action: "get", types: ["error", "warning"], format: "json", count: 500}` | Zero errors. Warnings compared against `Tools/boundary/a2/evidence-baseline.tsv` — §C9's allowlist-and-count rule, **not** literal silence. New warning text, or a count above baseline, fails locally. Native CI becomes authoritative only after C6 removes its reporting-only setting. |

If `run_tests` returns `tests_running`, retry after `retry_after_ms`; if a job is wedged,
`run_tests {clear_stuck: true}` then restart. Never report a bundle green off a cleared job.

### 3.3 Per-bundle additions

| Bundle | Extra MCP step | Pass condition |
|---|---|---|
| C1 | `manage_scene {action: "load", name: "TarsiegeSandbox"}` then `find_gameobjects` for `SimulationHost` | **Exactly one**, enabled. Two hosts double-tick; zero means the pipeline never ran and every test below passed vacuously. |
| C2 | `find_gameobjects` for `SimColliderAuthoring` in `TarsiegeSandbox` | Count matches `SimColliderRegistry.Count` after load. |
| C3 | `manage_editor {action: "play"}`, run 10 s, `read_console` for restore diagnostics, `manage_editor {action: "stop"}` | No `movement.*` / `energy.*` validation codes; `AvatarStateAdapterSet` reports 7 adapters. |
| C4 | `read_console {filterText: "GameEvents"}` after a scripted death | Exactly one kill-feed line per death, under a forced rollback. |
| C5 | `manage_editor` play + scripted lethal hit | The victim GameObject still exists after a predicted death, and is despawned after confirmation. |
| C6 | `run_tests {mode: "PlayMode"}` **unfiltered**, plus `read_console` across the whole run | Full regression; this is the only bundle that runs everything. |

**Two things the MCP gate cannot do, and must not be claimed to do.** It runs one Editor on one
machine — it is not the dedicated-server evidence §C11 requires (*"host mode is developer convenience,
never evidence"*), and it is not the Linux CI gate. Every bundle's real gate is the CI workflows plus
the two boundary checks; MCP is the fast local loop that stops a bundle reaching CI broken.

---

## 4. Proof designs

### 4.1 Contract 1 — restore completeness (C3)

§C10 contract 1 proves *capture completeness*, and specifies: **"A failure names the missing field."**
That sentence is the design constraint. Four tests, layered, each catching what the previous cannot:

**T1 — round trip.** `capture → mutate every SimState field → restore → ExactStateHash equal`.
This already exists for the motor (`FixedStepEquivalenceTests.MovementStateAdapter_CaptureMutateRestore_ReturnsExactHash`).
*Catches:* a broken codec. *Blind to:* any field the adapter never knew about — the hash is built from
the same field list as the capture, so an omitted field is omitted from both sides and cancels out.
**T1 alone is not a completeness proof, and the current tree has only T1.**

**T2 — restore-then-replay.** On the golden ski course:
1. tick 0 → K; `CaptureAll()`; keep ticking to N, recording `ExactStateHash` per tick;
2. `RestoreAll(capture_K)`; re-tick K → N with the identical command stream, recording per-tick hashes;
3. assert the two hash traces are **identical**, element by element.

*Catches:* any authoritative field that is not captured — it retains its run-1 value at the restore
point and the traces separate. *Reports:* the first differing tick. *Blind to:* which field. Use
`N - K = 240` ticks (4 s), long enough for recursive gameplay state to express itself. For G6 this
test is a discriminator: present evidence says visual smoothing is outside SimState, so a failure
must first prove a gameplay read before expanding the captured protocol surface.

**T3 — poison-and-restore.** *The test that names the field.*
1. `CaptureAll()`;
2. reflect over every type in the registry; for every field carrying
   `[SimField(SimFieldClass.SimState)]`, write a distinct sentinel (`float` → `-77777.5f`, `bool` →
   flipped, `SimVec3` → `(-7,-7,-7)`, integer → `long.MinValue + index`). **Assert the poisoned count is
   nonzero** before continuing, or a `BindingFlags` mistake makes this test pass by finding nothing;
3. `RestoreAll(capture)`;
4. compare **field by field, by reflection**, against the captured snapshot.

A field that is `SimState`-classified but absent from its codec still holds its sentinel, and the
assertion message is `"{DeclaringType.Name}.{Field.Name} was not restored"`. That satisfies §C10's
naming requirement mechanically rather than by hoping the author reads a hash diff.

**T4 — classification sweep.** Reflect over every type registered in the composed registry; any
instance field with no `[SimField]` fails, printing `Type.Field`. T3 covers *classified but uncaptured*;
T4 covers *unclassified*. Together they are the completeness argument, and C6's SIM008/SIM009 promote
T4 from a test to a build failure.

**Declared limitations, tested rather than asserted away.**
`CharacterController` internal state is not addressable — `RestoreSimulationState` toggles
`_controller.enabled` to move the transform and PhysX rebuilds internally. T2 over 240 ticks measures
the residual; publish it. `PhysicsScene` broadphase ordering is likewise outside the capture. Neither
is a contract-1 failure; both are contract-1 *scope*, and §C10 already says isolated `PhysicsScene`
fixtures are scaffolding, not evidence.

### 4.2 Contract 2 — separate-process divergence (C6)

§C10 contract 2: *"Separate-process, same-build shadow simulation"* → *"bounded divergence envelope and
branch-disagreement rate."* Phase C builds the machinery and takes the first measurement; Phase B2
runs it across the latency matrix. **Neither claims bit identity** — §C10 is explicit that `GroundProbe`
casts and `CharacterController.Move` against PhysX do not guarantee it.

**Topology.** Two processes from **one build artifact** (`Tools/build-multiplayer.sh server`, run
twice), no network between them, launched by `Tools/divergence-two-process.sh` — modelled on the
existing `Tools/smoke-two-process.sh` so the launch, impairment and teardown conventions are shared.

**Identical initial state — the part that is usually wrong.** Do not trust spawn to agree. Process A
writes `ComposedStateAdapterRegistry.CaptureAll()` to `state0.bin` at tick 0 and blocks; process B
`RestoreAll`s it before its first tick. Both then advance from a byte-identical aggregate. Without
this, any measured divergence is contaminated by placement, and the harness measures the spawn
allocator instead of the motor.

**Identical command stream.** `Assets/Scripts/Simulation/GoldenCourse.cs` holds the scripted stream —
one source, read by both processes, by `FixedStepEquivalenceTests.ApplyCourseInput` and by
`AttachmentDeterminismTests.BuildSkiCourse`. Three copies of a "golden course" already exist in the
tree with slightly different inputs; unify them or the divergence number is not comparable to the
attachment sensitivity probe it is meant to extend.

**Per-tick record**, emitted through the existing `NdjsonTrace` (schema version bump required —
`TarsiegeProtocol.TraceSchemaVersion`):
`tick`, `ExactStateHash`, `DiagnosticStateDigest`, per-component digest keyed by `ComponentTypeId`, and
the typed divergence-relevant values: position, velocity, `Attached`, `Skiing`, `Jetting`, `Grounded`,
`GroundAngle`. Typed values, not just digests — §C13: a correction carries *"state-hash mismatch **by
component**"*, and §C6 requires *"the first differing component and its typed error values"*.

**`Tools/analyze-divergence.py` reports:**

| Metric | Why |
|---|---|
| First tick where `DiagnosticStateDigest` differs, and which `ComponentTypeId` | The §C6/§C13 diagnosability requirement, exercised end to end. |
| `_attached` disagreement count, and rate per ski-minute | Directly comparable to `AttachmentDeterminismTests.AttachmentSensitivityToEpsilon`, which is the sensitivity probe that sizes the Phase D quantization grid. |
| Position / velocity delta: p50, p95, max, and time-to-2 m | The envelope. 2 m is the hard-correction threshold the existing probe already uses. |
| Whether `ExactStateHash` ever agreed, and for how long | **Reported as an observation, never asserted.** |
| Ticks skiing | The probe's own false-green guard: a course that never attaches produces a clean sweep of zeroes that reads exactly like robustness. |

**Harness self-gate.** Two runs in *one* process must be bit-identical, exactly as
`AttachmentDeterminismTests.SelfReproducible` gates the sensitivity probe. If that fails, the harness
is measuring frame order or scene state and every cross-process number is meaningless. This gate fails
the build; the envelope itself does not.

---

## 5. Side-effect and lifecycle migration order

### 5.1 The ordered call-site list

Order is forced by the plan's own reason: *no state restore can undo a `Destroy`.* Build the
destination, then move the callers. Never both in one bundle.

| # | Bundle | Move | Layer (§C5) |
|---|---|---|---|
| 1 | C4 | `GameEvents` gains a commit channel; simulation stops calling the static bus | infrastructure |
| 2 | C4 | `ObjectPool.Rent/Return` → `IEntityLifecycle`; pool becomes service-internal | infrastructure |
| 3 | C4 | `ImpactPresentation.Spawn`, `FxUtil`, muzzle flash (`WeaponController.cs:307-308`), weapon audio, rumble | **2b** — at most once, never replayed, never repeated on confirmation |
| 4 | C4 | Locally spawned projectile + trail with a `PredictionId` | **2a** — mergeable/cancellable |
| 5 | C5 | `Health.Current` mutation | **1** — always re-executed |
| 6 | C5 | `Health.Changed` / `Damaged` | **1**, suppressible during replay (§C5 names this requirement) |
| 7 | C5 | `Health.Died`, `GameEvents.RaiseObjectDestroyed` (`:95-96`), `RaiseDamageDealt` (`:91`) | **3** — recorded, committed once |
| 8 | C5 | `Destroy(gameObject)` (`Health.cs:97`) → `IsDead` flag + server-owned despawn | **3** |
| 9 | C5 | `Projectile.Detonate` → `Explosion.Apply` ordered resolution; `ObjectPool.Return` (`:228`) → despawn | 1 + 3 |
| 10 | C5 | `RespawnManager` corpse destruction (`:63 :111 :139`) | 3, or documented as harness-only |
| 11 | *deferred* | `MatchWorldReset`, `StructureShatter`, `SkyDirector`, base objects, vehicles | Phase F, per §C14 feature-by-feature |

### 5.2 Clock migration partition

Plan, verbatim: *"Clock migration covers only what the predicted loop touches. Server-authoritative
timers keep wall-clock until their Phase F slot."* Measured against `Tools/boundary/baseline.json` on
2026-08-01 (144 findings total):

**C-core — 59 findings across 16 files. Must reach zero by the end of Phase C.**

| File | Debt | Bundle |
|---|---|---|
| `Weapons/Projectile.cs` | 8 | C5 |
| `Packs/PackController.cs` | 6 | C3 + C5 |
| `Weapons/DeployableMine.cs` | 6 | C5 |
| `Weapons/HomingMissile.cs` | 5 | C5 |
| `Movement/PlayerMotor.cs` | 4 | C1 + C2 |
| `Energy/EnergyPool.cs` | 4 | C3 |
| `Weapons/MissileLock.cs` | 4 | C5 |
| `Weapons/DeployableWeaponDef.cs` | 4 | C5 |
| `Core/Health.cs` | 3 | C3 + C5 |
| `Weapons/WeaponController.cs` | 3 | C3 |
| `Weapons/Flare.cs` | 3 | C5 |
| `Movement/GroundProbe.cs` | 2 | C2 |
| `Weapons/HitscanWeaponDef.cs` | 2 | C5 |
| `Weapons/BeamWeaponDef.cs` | 2 | C5 |
| `Weapons/Explosion.cs` | 2 | C5 |
| `Packs/CloakState.cs` | 1 | C3 |

**Role-review tier — 8 findings across 6 files.** `PlayerAvatar.cs` (1), `PlayerInputRelay.cs` (2),
`JetpackMotionState.cs` (2), `JetpackPoleSolver.cs` (1), `BEDiscCradle.cs` (1), `SpinfusorDisc.cs` (1).
All are plausibly presentation misfiled by the inferred role table (**G3**). C1 decides each one — as a
role-table edit with a stated reason, or as C-core debt. Do not migrate a file whose role is in doubt.

**Deferred to Phase F — 77 findings.** `MatchDirector` (17, of which 16 are SIM004), `TurretBrain` (8),
`VehicleSeat` (7), `SkyDirector` (4), `FlyerAI` (4), and the base/world/vehicle set. These are
server-authoritative timers and match-presentation event raises; §C14's Definition of Done applies to
each when its feature enters the boundary.

**Mechanism, not intention.** Rule A2-010 (C6) reads `predicted-loop.tsv` and fails if any C-core file
holds a nonzero baseline entry. Without it, "C-core reaches zero" is a promise in a document.

---

## 6. Durability failure modes

How this decomposition rots, and what stops it.

| Failure | What it looks like | Guard |
|---|---|---|
| **A new predicted component escapes the aggregate.** | Someone adds `ShieldPack` with `SimState` fields, forgets to register an adapter. Every test passes; restore silently drops it. | **SIM009** (C6). This is the single most important durability item in Phase C, and the one most likely to be dropped as "nice to have". |
| **The gate is green because a rule stopped running.** | A regex breaks, a role pattern stops matching, a rule reports OK forever. | `--self-test` on **both** gates. The rg gate has it; the Roslyn gate does not (**G2**), and C1 adds it. |
| **The inferred role table quietly narrows the gate.** | Move a file into `Runtime/Presentation/` and its SIM debt vanishes from the count. | C1's role review with stated reasons; `boundary.json` is owned by one bundle; role changes are reviewed as architecture, not cleanup. |
| **Baseline is re-recorded upward to make a bundle green.** | `boundary baseline --update` after adding debt. | Bundle done-criteria require the *specific* per-file counts to reach zero, not the total to be "at or below". A2-010 makes the C-core zeros permanent. |
| **A dirty console contaminates every measurement in C.** | The local A2-008 gate is calibrated, but the native CI job remains `continue-on-error` (**G9**). | Use the local evidence-log gate for every bundle; C6 calibrates the native runner and turns on CI enforcement. |
| **Three golden courses drift apart.** | `FixedStepEquivalenceTests`, `AttachmentDeterminismTests` and the divergence harness each hold their own command stream; numbers stop being comparable. | `GoldenCourse.cs`, one source, C6. |
| **Contract 1 is "proved" by T1 alone.** | The round-trip test passes because the hash is built from the same field list as the capture. | T2/T3/T4 (§4.1). A completeness proof that cannot name a missing field has not proved completeness. |
| **Cross-process agreement gets quoted as a guarantee.** | The harness reports matching hashes; someone builds on it. | §C10 forbids depending on it; the report states it on line 1; nothing asserts it. |
| **Dedup keys grow without bound.** | Multi-hour soak OOM, or a reconnect that suppresses a legitimate kill feed. | Frontier trim test asserts a **bounded retained-key count**, not merely that trimming occurs. |
| **The pipeline is never sealed in production.** | A late `Register` reorders the schedule between sessions; divergence with no proximate cause. | `SimPipelineSealTests.ProductionPipelineIsSealedBeforeFirstTick` (C1). |
| **Phase C is declared done with the aggregate unused.** | The contracts have bodies but `SimulationHost` is not in the shipping scene, exactly as A2 ended with `SimContext` never constructed outside tests (**§0.2**). | The MCP scene assertions (§3.3) and §7's headless requirement. |

---

## 7. Phase C done criteria

All of the following, at one commit, with no bundle in flight:

1. **Both gates green, with self-tests.**
   `Tools/boundary/boundary --self-test && Tools/boundary/boundary check` — at or below baseline.
   `Tools/check-simulation-boundary.sh --self-test && Tools/check-simulation-boundary.sh` — A2-001…A2-010 all OK.
2. **Predicted-loop debt is zero.** A2-010 passes: every file in `predicted-loop.tsv` has no entry in
   `baseline.json`. Expected total drop: **144 → ≤ 85**.
3. **The aggregate is used, not merely built.** `SimulationHost` exists exactly once in
   `TarsiegeSandbox.unity`, ticks in the headless Linux server build, and `SimPipeline.SystemCount ≥ 4`
   with the pipeline sealed. Proven by `Tools/smoke-linux-server.sh --seconds 10`, not by the Editor.
4. **Contract 1 proved.** T1–T4 green, and a deliberately-removed field produces a failure naming
   `Type.Field`. The verification is recorded in the C3 PR.
5. **Contract 2 measured.** `Artifacts/divergence/report.md` exists with first-differing-tick,
   first-differing-**component**, `_attached` disagreement rate per ski-minute, and the position and
   velocity envelopes. No bit-identity claim anywhere.
6. **The death path is reversible.** `rg -n "Destroy\(gameObject\)" Assets/Scripts/Runtime/Core/Health.cs`
   returns nothing; `DeathIsReversibleTests` green.
7. **`SimulationEvent` layers are enforced.** Nothing in the `simulation` role calls static `GameEvents`
   (SIM004 zero for `Health.cs`); one commit adapter owns the translation.
8. **`STATUS.generated.md` regenerated** at that commit, so the debt table and role counts are the
   post-C tree and not this document's 2026-08-01 snapshot.
9. **The B1 artifacts are untouched.** `git diff --stat` shows no change to
   `Assets/Scripts/Networking/Evidence/**`, `Tools/analyze-b1.py`, `Tools/b1-latency-matrix.sh`, or
   `docs/MULTIPLAYER_B1_*`.

**Explicitly not required by Phase C**, so nobody blocks on them: owner prediction, reconciliation,
command acceptance windows, rate limits, or fuzzing (Phase D); the latency matrix (B2/D); the
`Tarsiege.Presentation` extraction (**G4**); shipping bots or the remaining weapons (Phase F).

---

## 8. Start here — the first two bundles for Codex

### First: **C1 — Simulation host, context, and the outer boundary**

G1 is already resolved: `StructureShatter` was moved to Presentation with its GUID preserved and the
Roslyn ratchet is green without a baseline increase.

Then C1, because every other bundle's first line of code needs a `SimContext` that exists and a
pipeline that runs. Order within the bundle:

1. `Tarsiege.Simulation.Unity` asmdef + `boundary.json` role entry + A2-009 with its two fixtures —
   **the gate before the code**, so the new assembly is never briefly ungated.
2. `NullSimCapabilities` + `SimContextFactory`.
3. `SimulationHost` with the §C2 accumulator and overrun reporting.
4. `PlayerMotorSystem` + `PlayerMotor.DrivenExternally`. `PlayerMotor.Tick` behaviour must not change
   by one float — `FixedStepEquivalenceTests` and `AttachmentDeterminismTests` pass unmodified, and
   that is the acceptance test for this step.
5. `SimCommandQueue` + the `SubmitInputRpc` re-point (**G5**). Validation logic moves nowhere.
6. G3 role-table review, and `Tools/boundary --self-test` (**G2**).

Done when §2/C1's four commands are green, the MCP gate passes, and `TarsiegeSandbox.unity` has exactly
one `SimulationHost`.

### Second: **C3 — The avatar aggregate and restore completeness**

C2, C3 and C4 all unblock at the same moment, so the choice is about information, not dependency. C3
first, for three reasons:

- **It is where Phase C can actually fail.** C2 is a mechanical refactor with a bit-identity acceptance
  test. C4 builds new machinery against fresh interfaces. C3 asks the question the whole phase exists
  to answer — *is the avatar's state capturable at all?* Current code has already separated gameplay's
  spatial normal from presentation-only temporal smoothing (**G6**), so the first job is to prove that
  boundary with a poison restore-then-replay test rather than serializing the visual cache by assumption.
- **It sizes C5.** The health, energy and weapon adapters determine what the death split has to
  preserve. Doing C5 before knowing that is guesswork.
- **It is the input to C6.** SIM009 asserts registry completeness against C3's adapter set.

Order within the bundle: `EnergyPool` (simplest, and its clock migration is self-contained) →
`GroundProbe` (**prove the G6 classification first**, before relying on later replay tests) →
`Health` (attributes only — C5 owns behaviour) → `WeaponController` → `AmmoInventory` (**G8**) →
`PackController` → `AvatarStateAdapterSet` → the four contract-1 tests, **written in T1→T4 order and
each confirmed to fail before its fix lands.** A completeness test that has never failed has not been
shown to detect anything.

C2 and C4 run in parallel with C3 if a second and third agent are available; the file-ownership table
in §1.3 is what makes that safe.
