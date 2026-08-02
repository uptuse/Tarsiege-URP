# Phase C1 — implementation candidates

**Status: proposal. Nothing here is installed.** Every file in this directory is a
`.proposed` candidate; no file under `Assets/`, `Tools/`, `.github/`, `Artifacts/` or any
existing document has been modified. Paths under `docs/proposed/phase-c1/Assets/...`
mirror where each file would land, so installing is a copy plus a `.proposed` strip.

Written against the working tree at `32b2318` (dirty), reading
[`MULTIPLAYER_C_EXECUTION_MAP.md`](../../MULTIPLAYER_C_EXECUTION_MAP.md) §C1 and
[`MULTIPLAYER_DESIGN.md`](../../MULTIPLAYER_DESIGN.md) §C1–§C16 as the contract.

---

## 1. What is here

| Candidate | Lands at | Holds |
|---|---|---|
| `Assets/Scripts/Simulation/SimCommandQueue.cs.proposed` | `Assets/Scripts/Simulation/` | `SimPlayerCommand` · `SimCommandEnqueueResult` · `ISimCommandApplier` · `SimCommandQueue` · `SimCommandIngestSystem` |
| `Assets/Scripts/Simulation/SimHostContracts.cs.proposed` | `Assets/Scripts/Simulation/` | `ISimFrameClock` · `ISimMovementActor` · `ISimMovementActorSet` · `SimMovementSubstepSystem` |
| `Assets/Scripts/SimulationUnity/Tarsiege.Simulation.Unity.asmdef.proposed` | `Assets/Scripts/SimulationUnity/` | the outer boundary assembly |
| `Assets/Scripts/SimulationUnity/SimulationHost.cs.proposed` | `Assets/Scripts/SimulationUnity/` | `SimulationHost` — accumulator, seal, overrun |
| `Assets/Scripts/SimulationUnity/SimContextFactory.cs.proposed` | `Assets/Scripts/SimulationUnity/` | the single `SimContext` construction site |
| `Assets/Scripts/SimulationUnity/NullSimCapabilities.cs.proposed` | `Assets/Scripts/SimulationUnity/` | five null objects + `CountingSimDiagnostics` |
| `Assets/Scripts/SimulationUnity/SimulationUnityContracts.cs.proposed` | `Assets/Scripts/SimulationUnity/` | `SimMetrics` · `ISimRenderInterpolator` |
| `Assets/Scripts/Runtime/Core/SimulationHostBootstrap.cs.proposed` | `Assets/Scripts/Runtime/Core/` | `UnityFrameClock` · `RuntimeSimDiagnostics` · `SimulationHostBootstrap` |
| `Assets/Scripts/Runtime/Movement/PlayerAvatarSimAdapters.cs.proposed` | `Assets/Scripts/Runtime/Movement/` | `PlayerMotorMovementActor` · `PlayerMotorActorSet` · `PlayerAvatarCommandApplier` |
| `Assets/Tests/EditMode/Simulation/SimCommandQueueTests.cs.proposed` | `Assets/Tests/EditMode/Simulation/` | 11 tests, ns `Tarsiege.Tests.Simulation` |
| `Assets/Tests/EditMode/Simulation/SimPipelineSealTests.cs.proposed` | `Assets/Tests/EditMode/Simulation/` | 8 tests, ns `Tarsiege.Tests.Simulation` |
| `Assets/Tests/EditMode/Simulation/SimulationUnityBoundaryTests.cs.proposed` | `Assets/Tests/EditMode/Simulation/` | 5 tests, ns `Tarsiege.Tests.Simulation` |
| `Assets/Tests/PlayMode/SimulationHostTickTests.cs.proposed` | `Assets/Tests/PlayMode/` | 5 tests, ns `Tarsiege.Tests` |

Nine existing files need edits. All nine are in §3, with anchors.

---

## 2. Three places the execution map cannot be implemented as written

Each was found by trying to write the code, not by reading. Each is resolved below in the
way that keeps the **contract** (`MULTIPLAYER_DESIGN.md`) intact, because the map is
explicit that it never re-opens a settled contract — so where the two disagree, the map is
what gives.

### 2.1 `PlayerMotorSystem` cannot live in `Tarsiege.Simulation.Unity`

The map puts `PlayerMotorSystem.cs` in `SimulationUnity` and has it call
`motor.Tick(...)`. `PlayerMotor` is in `Tarsiege.Runtime`. The same bundle's asmdef spec
says SimulationUnity must **never** reference `Tarsiege.Runtime`, and its own test
`SimulationUnityBoundaryTests.AssemblyReferencesAreOneWay` asserts exactly that. The file
as specified cannot compile and pass its own test.

**Resolved as:** the *system* is pure and lives in `Tarsiege.Simulation`
(`SimMovementSubstepSystem`); the *adapter* that knows what a `PlayerMotor` is lives in
`Tarsiege.Runtime` (`PlayerMotorMovementActor`) behind `ISimMovementActor`. §C1 already
names `Tarsiege.Runtime` "the ONLY layer allowed to wire these", which is what the
bootstrap does. The stable system IDs the map assigns (1 and 2 for the substeps) are kept.

### 2.2 The host cannot call `SimPipeline.Tick` twice per authoritative tick

The map says the host "calls `SimPipeline.Tick` twice for the substeps". The pipeline holds
**every** stage, so a second pass would also re-run `AcceptAndValidateCommands`,
`WeaponsAndActions`, `DamageImpulseAndDeathState`, `BuildSnapshots` and
`CommitConfirmedEffects` — and would consume a pressed edge twice, which §C2 forbids in the
same sentence that asks for two substeps. `SimStage` settles it independently: it declares
`MovementSubstep1` and `MovementSubstep2` as two numbered stages of one tick.

**Resolved as:** one `SimPipeline.Tick` per authoritative tick, with two
`SimMovementSubstepSystem` instances registered at the two movement stages.
`SimPipelineSealTests.OnePipelinePassPerAuthoritativeTick_NotOnePerSubstep` asserts the
command stage runs exactly once per tick while the motor advances twice, which is the
observable the map's own acceptance test asks for.

### 2.3 The host cannot read a clock, and A2-009 is why

The map has `SimulationHost` own a fixed-step accumulator, and in the same bundle adds rule
A2-009 forbidding `Time.*` in `Tarsiege.Simulation.Unity`. An accumulator needs elapsed
real seconds.

**Resolved as:** `ISimFrameClock` (declared in `Tarsiege.Simulation`), implemented by
`UnityFrameClock` in the composition layer, where a wall clock is legitimate. A2-009 stays
exactly as the map wrote it, and both assemblies inside the boundary are clock-free *by
construction*. The side benefit is what makes the overrun proof possible at all:
`SimulationHostTickTests.OverrunIsReportedNeverAbsorbed` injects a 40-tick stall as a
number rather than trying to make a real frame take two-thirds of a second.

---

## 3. Patch notes — nine existing files

### 3.1 `Assets/Scripts/Runtime/Movement/PlayerMotor.cs` — one guard line, four members

**Edit A — the drive-mode guard.** In `Update()`, currently at `:373-376`. Anchor on the
existing two lines and insert the third:

```csharp
        void Update()
        {
            if (armor == null || !_controller.enabled) return;
            if (_relay != null && !ExternalInput) skiHeld = _relay.SkiHeld;
+           if (DrivenExternally) return;   // the host owns the accumulator; see BeginExternalTick

            double fixedDt = 1d / Mathf.Max(tickRate, 1f);
```

The relay read stays **above** the guard: `skiHeld` is pulled from the sibling relay for a
locally-controlled avatar whether or not the host advances the body, and moving it below
would silently disable skiing for a host-driven local player.

**Edit B — the external-drive entry points.** Insert as one contiguous block between the
end of `Teleport` (`:267`) and `CaptureSimulationState` (`:269`). Anchor:

```csharp
            _attached = false;
            _reattachTimer = 0f;
        }
+
+       <block below>

public PlayerMovementState CaptureSimulationState()
```

```csharp
        /// <summary>
        /// True while a SimulationHost owns this body's tick boundaries. Update then does
        /// nothing but leave render interpolation to ApplyExternalRenderAlpha; Tick is
        /// unchanged and is still called with the same dt, by the host instead of by
        /// Update. Clearing this returns the motor to its own accumulator with no other
        /// change, which is how this bundle is reverted without a revert.
        /// </summary>
        public bool DrivenExternally { get; set; }

        /// <summary>
        /// Opens one authoritative tick. Undoes the previous frame's render interpolation
        /// and snapshots the boundary the frame will be interpolated from.
        ///
        /// The pair brackets a TICK, not a substep, because the alpha it is interpolated
        /// with is the host's residual accumulator measured in ticks. Bracketing a substep
        /// and interpolating with a tick alpha would extrapolate a body up to one whole
        /// substep past where it actually is — at 60 m/s, a half metre.
        /// </summary>
        public void BeginExternalTick()
        {
            if (!_simInitialized)
            {
                _simPosition = _prevSimPosition = transform.position;
                _simInitialized = true;
            }

            transform.position = _simPosition;
            _prevSimPosition = _simPosition;

            // The activation-frame latch exists to discard a Time.deltaTime spanning a
            // frame this motor was not authoritative for. Under external drive there is no
            // such delta — the host owns the clock — so the latch is cleared rather than
            // honoured. The self-driven path and LifecycleTeleport_DiscardsActivationFrame-
            // AndFollowingDelta are untouched.
            _discardDeltaThroughFrame = -1;
            _accumulator = 0d;
        }

        /// <summary>Closes one authoritative tick.</summary>
        public void EndExternalTick() => _simPosition = transform.position;

        /// <summary>
        /// Draws the body between the last two tick boundaries. Presentation only: it moves
        /// the transform and touches no simulation field, and BeginExternalTick undoes it
        /// before the next tick (§C15.4).
        /// </summary>
        public void ApplyExternalRenderAlpha(float alpha)
        {
            if (!DrivenExternally || !enableRenderInterpolation || !_simInitialized) return;
            transform.position = Vector3.Lerp(_prevSimPosition, _simPosition, Mathf.Clamp01(alpha));
        }
```

Nothing is deleted, `Tick` is not touched, and no new `Time.*`, `Physics.*` or
`UnityEngine.Random` reference is introduced — so `PlayerMotor.cs`'s Roslyn counts
(`SIM001` 4, `SIM005` 1, per `baseline.json`) are unchanged. `FixedStepEquivalenceTests`
and `AttachmentDeterminismTests` drive `Tick` directly and must pass **unmodified**; that
is the acceptance test for this edit.

### 3.2 `Assets/Scripts/Networking/Players/NetworkPlayerOwnership.cs` — G5

**Edit A — usings** (`:1-3`), add:

```csharp
+using Tarsiege.Simulation;
```

**Edit B — fields.** After `NetworkTraceRecorder _trace;` (`:56`):

```csharp
+       SimCommandQueue _ingress;
+       EntityId _simEntity;
+       static bool s_WarnedNoSimulationHost;
```

and extend the existing static reset at `:65-66` — the project runs with domain reload
disabled, so a static that is not reset survives into the next play session:

```csharp
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
-       static void ResetStatics() => s_WarnedOwnerAuthority = false;
+       static void ResetStatics()
+       {
+           s_WarnedOwnerAuthority = false;
+           s_WarnedNoSimulationHost = false;
+       }
```

**Edit C — bind the entity on spawn.** In `OnNetworkSpawn`, immediately after the existing
server input reset at `:107-109`:

```csharp
            if (IsServer && _avatar != null)
                _avatar.SetExternalInput(Vector2.zero, false, false, false,
                                         transform.eulerAngles.y, 0f);
+
+           // §C16 ingress wiring. NetworkObjectId is the C1 entity identity; C4's
+           // IEntityLifecycle takes this over and assigns real ones.
+           if (IsServer && _avatar != null && NetworkObjectId != 0UL)
+           {
+               SimulationHostBootstrap bootstrap = SimulationHostBootstrap.Instance;
+               if (bootstrap != null)
+               {
+                   _simEntity = new EntityId(NetworkObjectId);
+                   _ingress = bootstrap.Commands;
+                   bootstrap.RegisterAvatar(_simEntity, _avatar);
+               }
+           }
```

**Edit D — the RPC.** This is the whole of G5. Replace **one line** in `SubmitInputRpc`
(`:261-262`):

```csharp
            _lastServerCommandSequence = sequence;
            Vector2 move = new Vector2(moveX, moveY);
            float safeYaw = Mathf.Repeat(yaw, 360f);
-           if (_avatar != null)
-               _avatar.SetExternalInput(move, space, ski, fire, safeYaw, pitch);
+           EnqueueOrApplyCommand(sequence, move, space, ski, fire, safeYaw, pitch);
            ServerScenarioPhase = scenarioPhase;
```

and add the method next to `RejectCommand` (`:280`):

```csharp
+       /// <summary>
+       /// §C16: a transport callback validates, parses and enqueues. Simulation consumes at
+       /// AcceptAndValidateCommands. Every acceptance check above this call is unchanged and
+       /// stays where it is — only the moment of the write moves.
+       ///
+       /// The fallback is deliberate and is what keeps this bundle behaviour-preserving. A
+       /// process whose scene has no SimulationHost (a scene forged before this bundle, an
+       /// isolated test fixture) applies input exactly as it did before, and says so once.
+       /// Rejecting the command instead would freeze the player, which is a worse answer to
+       /// a deployment problem than a warning.
+       /// </summary>
+       void EnqueueOrApplyCommand(uint sequence, Vector2 move, bool space, bool ski,
+                                  bool fire, float yawDegrees, float pitchDegrees)
+       {
+           if (_ingress != null && _simEntity.Value != 0UL)
+           {
+               _ingress.TryEnqueue(new SimPlayerCommand(
+                   _simEntity, sequence, move.x, move.y, yawDegrees, pitchDegrees,
+                   space, ski, fire));
+               return;
+           }
+
+           if (!s_WarnedNoSimulationHost)
+           {
+               s_WarnedNoSimulationHost = true;
+               Debug.LogWarning("[NetworkPlayerOwnership] no SimulationHost in this scene — " +
+                   "commands are being applied inside the transport callback, which " +
+                   "docs/MULTIPLAYER_DESIGN.md §C16 forbids. Re-forge TarsiegeSandbox.", this);
+           }
+
+           if (_avatar != null)
+               _avatar.SetExternalInput(move, space, ski, fire, yawDegrees, pitchDegrees);
+       }
```

**Edit E — despawn.** In `OnNetworkDespawn` (`:387-395`), before `ClearSyntheticCommand()`:

```csharp
+           if (IsServer && _avatar != null)
+               SimulationHostBootstrap.Instance?.UnregisterAvatar(_avatar);
+           _ingress = null;
+           _simEntity = default;
```

**What is NOT edited, on purpose.** `sender_mismatch`, `duplicate_or_out_of_order`,
`non_finite`, `range`, `scenario_metadata`, `scenario_client_changed` and
`scenario_phase_regression` stay byte-for-byte where they are. `_hasServerCommand`,
`_serverCommandTimedOut`, `_lastServerCommandAt`, `_lastServerCommandSequence`,
`ServerScenarioPhase`, `ServerScenarioClientIndex` and every `RecordEvidence` call are
untouched — including the `command_accepted` payload, so B1's NDJSON schema does not move
and `Tools/analyze-b1.py` is unaffected. **No new trace event type is introduced.**

The RPC's signature, `SendTo`, delivery and parameter list are unchanged, so
`protocol-messages.tsv` row 1, the `ProtocolMessageSchema` golden
`94cd79c6278db95d`, and A2-006/A2-007 are all untouched.

`Time.realtimeSinceStartupAsDouble` stays in the RPC, so `NetworkPlayerOwnership.cs` keeps
its baselined `SIM001: 2, SIM004: 1` exactly — this bundle neither adds to nor clears them.

### 3.3 `Assets/Scripts/Runtime/Tarsiege.Runtime.asmdef`

```json
     "references": [
         "Tarsiege.Simulation",
+        "Tarsiege.Simulation.Unity",
         "Unity.InputSystem",
```

### 3.4 `Assets/Tests/EditMode/Tarsiege.Tests.EditMode.asmdef`

```json
         "Tarsiege.Networking",
-        "Tarsiege.Simulation"
+        "Tarsiege.Simulation",
+        "Tarsiege.Simulation.Unity"
     ],
```

### 3.5 `Assets/Tests/PlayMode/Tarsiege.Tests.PlayMode.asmdef`

```json
         "Tarsiege.Simulation",
+        "Tarsiege.Simulation.Unity",
         "Tarsiege.Runtime",
```

### 3.6 `Assets/Scripts/Editor/Build/SceneForge.cs` — exactly one host in the scene

In `CreateManagers()` (`:444-448`):

```csharp
            var managers = new GameObject("Managers");
            _managers = managers;
            managers.AddComponent<GameBootstrap>();
+           // SimulationHostBootstrap carries [RequireComponent(typeof(SimulationHost))], so
+           // this adds both and the Editor assembly needs no new asmdef reference. Exactly
+           // one, on the one scene-level Managers object: two hosts double-tick, and the
+           // MCP gate for this bundle asserts the count.
+           managers.AddComponent<SimulationHostBootstrap>();
            managers.AddComponent<FrameBudgetMonitor>();
```

`TarsiegeSandbox.unity` must then be re-forged through the existing pipeline. **The scene
asset is not hand-edited.**

### 3.7 `Tools/boundary/boundary.json` — role table

Two entries. Add to the `infrastructure` patterns block (`:47-60`), keeping alphabetical
order within the group:

```json
         "Assets/Scripts/Runtime/Core/ObjectPool.cs",
         "Assets/Scripts/Runtime/Core/Registry.cs",
+        "Assets/Scripts/Runtime/Core/SimulationHostBootstrap.cs",
         "Assets/Scripts/Runtime/Core/TarsiegePaths.cs"
```

*Reason to record in the review:* it is composition and the process's single wall-clock
read — the same category as `GameBootstrap.cs`, which is already listed. Without this entry
the file falls through to `unclassified` and reports `BND001` (severity `warn`), so the
gate stays green either way; the entry is about saying what the file is, not about making a
number go down.

The `simulation-unity` role the map asks for is **not** added to `boundary.json`: its
`roots` are `Assets/Scripts/Runtime` and `Assets/Scripts/Networking`, so
`Assets/Scripts/SimulationUnity/**` is outside the Roslyn gate's scope entirely. Adding a
role for a path the tool never walks would read as coverage that does not exist. The new
assembly is covered by A2-009 in the rg gate (§3.8), which is what the map assigns it to.

**G1 and G3 are prerequisites of this bundle and are not attempted here.** The
`StructureShatter.cs` reclassification has its own audit
(`MULTIPLAYER_STRUCTURE_SHATTER_AUDIT.md`) carrying the patch, and the role-table review is
a judgement over 8 files that belongs in a review, not in generated code.

### 3.8 `Tools/boundary/a2/config.tsv` + A2-009 — specified, not written

The rule is shell inside `check-simulation-boundary.sh`. This proposal does not write it —
it is outside "compilable `.cs`" and inside the forbidden `Tools/` tree — but it is a C1
deliverable, so here is exactly what it has to be, and **the gate lands before the code**
so the new assembly is never briefly ungated.

Config rows to append next to `sim_root` (`config.tsv:18`):

```
sim_unity_root	Assets/Scripts/SimulationUnity
sim_unity_asmdef	Assets/Scripts/SimulationUnity/Tarsiege.Simulation.Unity.asmdef
```

Rule A2-009 — *forbidden APIs in the engine adapter assembly*, zero tolerance, same
`strip-cs.awk` + rg mechanism as A2-001, over `sim_unity_root`:

| Verdict | Patterns | Why |
|---|---|---|
| **allowed** | `Physics.*`, `CharacterController`, `Collider`, `MonoBehaviour` | this assembly exists to hold exactly these |
| **forbidden** | `\bTime[ \t]*\.` · `\b(Input\|InputSystem\|Keyboard\|Mouse\|Gamepad)[ \t]*\.` · `\bUnityEngine[ \t]*\.[ \t]*Random\b` · `\bGameEvents[ \t]*\.` · `\bNetworkManager\b` · `\bUnity\.Netcode\b` · `\b(Instantiate\|Destroy\|DestroyImmediate)[ \t]*\(` · `\bTarsiege\.Runtime\b` | §C1's edge and §C4's capability list, for the assembly the map creates |

Also assert the asmdef itself: `references` contains `Tarsiege.Simulation` and contains
neither `Tarsiege.Runtime` nor `Tarsiege.Networking` — the same shape A2-001 already
asserts for `sim_asmdef`.

Fixtures, per `a2/fixtures/README.md`: `rule-9-simunity-forbidden-api` (a
`SimulationUnity` file reading `Time.deltaTime`, `EXPECT` A2-009) and
`unable-7-simunity-root-missing` (`sim_unity_root` pointed at a path that does not exist,
`EXPECT` A2-009 `RULE COULD NOT RUN`, exit 2). Self-test count goes 26 → 28.

> **Note found while checking this**: `Tools/check-simulation-boundary.sh --root
> Tools/boundary/a2/fixtures/valid` is currently **red** on the pristine fixture —
> A2-006 reports `RULE COULD NOT RUN: SimulationConfig is not declared`, because the
> fixture's miniature `Contracts.cs` predates the `protocol_config_type` check. That is
> not caused by anything in this proposal (it reproduces on the untouched fixture), but it
> means the fixture tree needs a `SimulationConfig` declaration before two more fixtures
> are added to it. Filing it here rather than fixing it, since `Tools/` is out of scope.

### 3.9 `Tools/boundary/baseline.json`

No change. This bundle adds no finding and clears none: `PlayerMotor.cs` and
`NetworkPlayerOwnership.cs` keep their exact recorded counts (§3.1, §3.2), and the two new
Runtime files introduce zero. Do **not** re-record — a baseline touched by a bundle that
did not move a count is a baseline nobody can read.

---

## 4. Gate impact — measured, not asserted

The two new files under `Assets/Scripts/Simulation/` were run through the **real** rg gate
before this document was written, using the project's own `--root` fixture mechanism (no
repo file was touched):

```
cp -R Tools/boundary/a2/fixtures/valid            /tmp/c1gate/real
rm  -f /tmp/c1gate/real/Assets/Scripts/Simulation/*.cs
cp     Assets/Scripts/Simulation/*.cs             /tmp/c1gate/real/Assets/Scripts/Simulation/
cp -R  /tmp/c1gate/real                           /tmp/c1gate/realc1
cp     <the two candidates, .proposed stripped>   /tmp/c1gate/realc1/Assets/Scripts/Simulation/
Tools/check-simulation-boundary.sh --root /tmp/c1gate/{real,realc1} --format tsv
Tools/check-simulation-boundary.sh --root /tmp/c1gate/{real,realc1} --print-fingerprint
```

Result:

| Measure | Without C1 files | With C1 files |
|---|---|---|
| A2-001 forbidden APIs | 0 | **0** |
| A2-002 unclassified mutable fields | 0 | **0** |
| Findings diff | — | **byte-identical** |
| `surface_fingerprint` | `70fca88460347a46` | **`70fca88460347a46`** |

(The absolute fingerprint is fixture-local — the fixture ships a miniature `Networking`.
The *invariance* is the claim, and that is what was measured.)

**Why the fingerprint matters more than it looks.** A2-006 hashes **every compile-time
constant and every enum value declared in the simulation assembly** into the protocol
surface. One `public const ushort` in `Assets/Scripts/Simulation/**` moves the fingerprint,
which fails the gate until `SimulationProtocol.Version` is bumped, the golden vectors are
regenerated and `protocol-history.tsv` gains a row — a §C8 content-version change for code
that puts nothing new on the wire. So the candidates declare **no new `const` and no new
`enum`** in that assembly:

- queue capacity is a constructor argument, defaulted by the composition layer;
- diagnostic codes are `static readonly string`, matching the `StateValidationResult` /
  `EntityLifecycleResult.RejectionCode` convention already in the tree;
- metric IDs are `const ushort` in **`Tarsiege.Simulation.Unity`**, which A2-006 does not
  scan, with the reasoning written into `SimMetrics`' doc comment.

If a reviewer decides diagnostics metric IDs *are* protocol — a defensible reading the
moment one peer reports counters to another — moving them into `Tarsiege.Simulation` is a
deliberate protocol version bump, which is the conversation the rule exists to force. It is
a two-line move; it is recorded here so it is a decision rather than an accident.

**Two textual traps in that assembly, for whoever edits these files next.** The rg gate
matches `\bTime[ \t]*\.` and `\b(Input|...)[ \t]*\.` against comment-stripped source with no
type information. `context.Time.SubstepSeconds` inside `Assets/Scripts/Simulation/**` is a
**gate failure**, and so is any member named `Input` that is dereferenced. Hence
`SimMovementSubstepSystem` binds `SimTime clock = context.Time;` first, and
`SimPlayerCommand` exposes `MoveX`/`MoveY` rather than an `Input` sub-struct. Both carry
comments saying so. The Roslyn gate on `Runtime/**` is semantic and has neither problem.

---

## 5. Behaviour preservation

| Path | Before | After |
|---|---|---|
| Offline sandbox | `PlayerMotor.Update` accumulator, 120 Hz, `maxTicksPerFrame` 8 | host accumulator, 60 Hz × 2 substeps of `1/120 s`, `maxCatchUpTicks` 8 — same integrator, same dt, same ceiling |
| Networked process, owning client | motor self-drives | **unchanged** — `AdoptRegisteredAvatars` returns immediately under a launch role, mirroring `PlayerMotor.Awake`'s existing gate |
| Networked process, server | motor disabled by `simulatesMovement` | **unchanged** — registered with the host, but `IsActive` is false while the component is disabled |
| Command application | inside `SubmitInputRpc`, at arrival | at `AcceptAndValidateCommands`, ≤ 1 tick later, newest-wins (the same value the last arrival would have left) |
| Scene with no `SimulationHost` | — | identical to before, plus one warning |
| B1 evidence | — | identical: no trace event added, removed or reshaped |

`Time.deltaTime` (not `unscaledDeltaTime`) is what `UnityFrameClock` reads, so pause, slow
motion and `Time.captureDeltaTime` behave as they did.

**The one honest behavioural delta** is the ≤ 16.7 ms command-application shift, which is
the map's own failure mode (c) and is inherent to fixing G5 — applying at a tick boundary
*is* the fix. No gate detects it; `HostDrivenGoldenCourseMatchesDirectTick` bounds the
movement half of it, and the latency half is measurable in B2's matrix, not here.

**Revert is a checkbox.** Clear `SimulationHostBootstrap.driveLocalAvatars` and no motor is
ever registered, so every motor keeps its own accumulator and the pre-C1 path runs. A
movement change that can only be undone by a `git revert` is one nobody can bisect.

---

## 6. Assumptions

1. **`NetworkObjectId` is an acceptable C1 entity identity.** Nonzero for a spawned
   `NetworkObject`, stable for its lifetime, server-assigned. C4's `IEntityLifecycle` owns
   real IDs; this is scaffolding and is commented as such. Local (offline) IDs start at
   `1UL << 48` so the two spaces cannot collide.
2. **A disabled `PlayerMotor` component is the project's authority gate.** Every path that
   takes a body out of the simulation today — network role gating, `DisableForSeat`,
   teardown — does it by disabling the component, so `IsActive` honouring
   `isActiveAndEnabled` keeps exactly the same set of bodies moving. The one guard it
   cannot see is `_controller.enabled` (private); every caller that disables the controller
   also disables the motor, so this holds, and it would stop holding if that changed.
3. **All golden-course input thresholds sit on even substep indices** (180, 300, 360, 450,
   510, 780, 840), so applying input once per frame is identical to applying it per
   substep. Verified by inspection of `FixedStepEquivalenceTests.ApplyCourseInput`, and
   asserted structurally by the substep-length test. If a future course adds an odd
   threshold, the per-frame application in the PlayMode test stops being equivalent.
4. **`SimulationProtocol.MovementSubsteps == 2`.** `SimStage` declares two movement stages,
   so a third substep is a stage-enum change, not a config change. The host does not loop
   on the config value, and `SimMovementSubstepSystem` rejects any other stage.
5. **The composition-layer static (`SimulationHostBootstrap.Instance`) is acceptable in
   C1.** §C4 forbids the *tick* reading global singletons; nothing inside the tick reads it.
   The transport callback that needs the ingress queue has no scene reference. It carries a
   `SubsystemRegistration` reset because domain reload is disabled in this project.
6. **`Assets/Scripts/SimulationUnity/**` is outside the Roslyn gate's roots**, so until
   A2-009 lands the new assembly is ungated. This is why §3.8 says the gate lands first.
7. **Unity's C# level accepts `in` parameters, expression-bodied members and tuple
   deconstruction in tests** — all already used in the tree.

---

## 7. Compile risks

Ranked by how likely they are to be the first red line in the console.

1. **Assembly reference cycle.** `Tarsiege.Runtime` → `Tarsiege.Simulation.Unity` →
   `Tarsiege.Simulation` is acyclic, but only while SimulationUnity references nothing
   else. Adding `Tarsiege.Runtime` to its asmdef to make something compile creates a cycle
   Unity reports as a hard error — and `SimulationUnityBoundaryTests` exists to catch the
   version of this that *doesn't* cycle.
2. **`Tarsiege.Simulation.Unity` as a namespace.** The candidates use
   `namespace Tarsiege.SimulationUnity` with `"rootNamespace": "Tarsiege.SimulationUnity"`,
   deliberately: a namespace segment literally named `Unity` shadows the root `Unity`
   namespace inside that scope and turns `Unity.Mathematics` and friends into resolution
   puzzles. The **assembly** is named `Tarsiege.Simulation.Unity` as the map specifies.
3. **Test assemblies.** All three asmdef edits (§3.3–§3.5) must land together with the
   test files, or `SimulationHost` is not visible from either test assembly and every test
   in this bundle fails to compile — which is a compile error, not a red test.
4. **`SceneForge` and Editor references.** Relies on
   `[RequireComponent(typeof(SimulationHost))]` so the Editor assembly needs no new
   reference. If that attribute is dropped, `Tarsiege.Editor.asmdef` needs
   `"Tarsiege.Simulation.Unity"` too.
5. **`PlayerMotor` private field names.** `BeginExternalTick` writes `_simPosition`,
   `_prevSimPosition`, `_simInitialized`, `_discardDeltaThroughFrame` and `_accumulator`.
   All five are verified present at `PlayerMotor.cs:164-169`; they are private, so the patch
   must land inside that class and not in a partial elsewhere.
6. **`UnroutedCommandCount` is a symptom, not a failure.** It is non-fatal by design — a
   command for an unregistered entity is dropped and counted rather than throwing inside a
   tick. If it is nonzero after a session, the spawn/registration wiring is wrong, and no
   test in this bundle will tell you: check it in the C1 MCP play-mode step.
7. **NUnit `Assert.That(..., Has.None.Zero)`** in `SimulationUnityBoundaryTests` is used
   against a `ushort[]`; if the constraint resolves awkwardly, replace with an explicit
   `foreach`. Low impact, easy fix, but it is the one construct here not already used
   elsewhere in the tree.

---

## 8. Unity MCP validation order

The MCP client is registered for `/Users/koshy/Tarsiege`, not `/Users/koshy/Tarsiege-URP`
(execution map §3.1). **Register the `UnityMCP` server for this project directory first**,
or every step below silently does nothing.

Run in this order. A failure at any step stops the gate — a test result from a stale
assembly is not evidence.

| # | Call | Pass condition |
|---|---|---|
| 0 | *Install in this order:* A2-009 + its two fixtures → asmdef + `SimulationUnity/**` → `SimCommandQueue.cs` + `SimHostContracts.cs` → Runtime bridges → `PlayerMotor` edits → `NetworkPlayerOwnership` edits → tests → `SceneForge` + re-forge | the gate exists before the assembly it gates |
| 1 | `read_console {action: "clear"}` | clean slate |
| 2 | `refresh_unity` | compilation completes |
| 3 | `read_console {action: "get", types: ["error"], format: "detailed", includeStacktrace: true, count: 200}` | **zero entries** — this is where risks 1–5 of §7 surface |
| 4 | `run_tests {mode: "EditMode", groupNames: ["Tarsiege.Tests.Simulation"], includeFailedTests: true, includeDetails: true}` → poll `get_test_job {job_id}` | zero failed, zero errored, and **count ≥ 34** (11 + 8 + 5 new, plus the 11 pre-existing `SimulationDurabilityTests`). Assert the count: a filter that matches nothing reports "0 failed" |
| 5 | `run_tests {mode: "PlayMode", groupNames: ["FixedStepEquivalenceTests", "AttachmentDeterminismTests"], …}` | **green with those files unmodified.** Run this *before* the new tests: it is the acceptance test for the `PlayerMotor` edit, and if it moved, nothing downstream means anything |
| 6 | `run_tests {mode: "PlayMode", groupNames: ["SimulationHostTickTests"], …}` | zero failed, count = 5 |
| 7 | `manage_scene {action: "load", name: "TarsiegeSandbox"}` then `find_gameobjects` for `SimulationHost` | **exactly one, enabled.** Two double-tick; zero means every test above passed vacuously |
| 8 | same scene, `find_gameobjects` for `SimulationHostBootstrap` | exactly one, on the same GameObject |
| 9 | `manage_editor {action: "play"}`, ~10 s of movement, `read_console {filterText: "SimulationHost"}`, `manage_editor {action: "stop"}` | no warning about a missing host; no `SimulationDiagnostics` overrun log during ordinary play |
| 10 | `read_console {action: "get", types: ["error", "warning"], format: "json", count: 500}` | zero errors; warnings compared to `a2/evidence-baseline.tsv`. **G9 applies — this step is recorded, not gating, and the bundle report must say which it was** |

Then, outside MCP:

```bash
Tools/boundary/boundary check                   # at or below baseline; no new file appears
Tools/check-simulation-boundary.sh --self-test  # 28 fixtures once A2-009 lands
Tools/check-simulation-boundary.sh              # A2-001…A2-009 all OK
Tools/check-simulation-boundary.sh --print-fingerprint   # still 49f5818e60e2a26b, version still 1
```

That last command is the cheap proof that this bundle changed no protocol: same
fingerprint, same version, no `protocol-history.tsv` row.

**What the MCP gate does not prove** (execution map §3, verbatim in effect): it runs one
Editor on one machine. It is not the dedicated-server evidence §C11 requires, and it is not
the Linux CI gate. `SimPipeline.SystemCount == 3` after this bundle; Phase C's done
criterion of ≥ 4 with a sealed pipeline ticking in the headless Linux build arrives with
C2–C5 and is proven by `Tools/smoke-linux-server.sh`, not here.

---

## 9. Deliberately absent

Not oversights — each is assigned elsewhere by the plan, and building it here would be
this bundle inventing policy it does not own.

- **Command acceptance windows, rate limits, byte limits, missing-command policy, held-input
  repetition rules, fuzzing** — §C16, Phase D. The queue bounds itself and discards
  duplicates within the pending window; it decides nothing about whether a command is
  *acceptable*.
- **Owner prediction, reconciliation, rollback** — Phase D. Nothing here captures or
  restores; `SimulationExecutionMode` is always `Live`.
- **Real world queries, lifecycle, event log, adapters** — C2/C3/C4. The null objects here
  are the seams those bundles fill, and they count their calls so a silent dependency on
  them shows as a number rather than as plausible-looking wrong behaviour.
- **`GoldenCourse.cs` unification** — C6. The PlayMode course is duplicated with a comment
  pointing at it, rather than edited into a shared file this bundle does not own.
- **G1 (`StructureShatter` reclassification)** — a prerequisite with its own audit and patch.
- **G3 (role-table review)** — a judgement over 8 files; a review deliverable, not code.
- **G6 (`ResetNormal` destroying `_smoothedNormal`)** — C3, and the map is right that it
  should be found before anything replays.
- **`Tarsiege.Presentation` extraction (G4)** — not Phase C scope at all.
