# D-5 Predicted Projectile Scope Result

Date: 2026-08-14

## Verdict

D-5 is not landed. Its generic C4 substrate is substantially present and tested, but no
production projectile uses the predicted-artifact path and no projectile replication channel
exists. The currently bound projectile path is authoritative-only. There is therefore no live
way for a locally predicted projectile to merge with an authoritative spawn, no live coded
rejection/cancel path, and no wire evidence for the 200-projectile budget.

## What is already landed

| Requirement substrate | Landed implementation | Evidence |
|---|---|---|
| Bounded pending-artifact storage | `Assets/Scripts/SimulationUnity/PredictedArtifactRegistry.cs` uses a fixed array, rejects capacity exhaustion, detects prediction-ID conflicts, and clears only after an atomic backend reset. | `Assets/Tests/EditMode/Simulation/C4LifecycleAndEventTests.cs` |
| Tick-based merge timeout | `PredictedArtifactRegistryConfig.TimeoutTicks` and `TryCancelExpired(SimTick, ...)` use simulation ticks, never wall time. | `LifecycleIdempotenceTests.PredictedSpawnMergesAndTimeoutCancelsByTick` |
| Generic merge and cancel lifecycle operations | `Assets/Scripts/SimulationUnity/EntityLifecycleService.cs` implements `Spawn`, `MergePredicted`, `CancelPredicted`, and `Despawn`, with bounded idempotence history and authority checks. | `Assets/Tests/EditMode/Simulation/C4LifecycleAndEventTests.cs` |
| Production pooling backend | `Assets/Scripts/Networking/Simulation/PooledEntityLifecycleBackend.cs` rents predicted artifacts locally, promotes the same pooled object to an authoritative `EntityId`, cancels it back to the pool, and never NGO-spawns the predicted arm. | `Assets/Tests/EditMode/Simulation/C4ProductionBackendTests.cs` (`PredictedSpawnMergePromotesTheIdentity`, pooled reuse/reset tests) |
| Shared production composition | `Assets/Scripts/Runtime/Simulation/SimulationSessionCapabilities.cs` and `Assets/Scripts/Networking/Simulation/SessionCapabilitiesInstaller.cs` compose one backend for the lifecycle service and registry, using protocol-bounded capacities. | `Assets/Tests/EditMode/Simulation/C4SessionCapabilitiesTests.cs`; `Assets/Tests/PlayMode/C4ProductionLifecyclePlayModeTests.cs` |
| Replay-stable projectile identity | `Assets/Scripts/Simulation/ProjectileEventIdentity.cs` derives both projectile `EntityId` and matching `PredictionId` from shooter, action sequence, and pellet index. | `Assets/Tests/EditMode/Simulation/C5ProjectileIdentityTests.cs` |
| Deterministic authoritative projectile lifetime | Migrated non-homing player projectiles spawn and despawn through `IEntityLifecycle`, are captured in the owning `PackControllerState`, and step in `ProjectileSystem`. | `Assets/Scripts/Runtime/Weapons/ProjectileWeaponDef.cs`; `Assets/Scripts/Runtime/Packs/PackController.cs`; `Assets/Tests/EditMode/Simulation/C5ProjectileCollectionTests.cs`; `Assets/Tests/PlayMode/C5ProjectilePlayModeTests.cs` |
| Generic layer-2b cue suppression | `SimulationEventRouter`, `LocalCuePolicy`, and `LocalCuePumpSystem` suppress replay and duplicate local cues. | `C4LifecycleAndEventTests.RouterSuppressesLocalCueDuringReplay` and `LocalCuePlaysOnceAndNeverOnReplayOrConfirmation` |

These pieces prove that in-place pooled promotion can avoid a second object. They do not prove
the D-5 outcome because they are not connected to a predicted projectile or a transport arrival.

## Exact production wiring gaps

1. **No projectile replication producer or consumer exists.** The planned
   `Assets/Scripts/Networking/Players/ProjectileReplication.cs` is absent. The current protocol
   registry contains only message IDs 1–5 and has no deterministic spawn, sparse correction, or
   reliable impact member.

2. **The runtime never creates a predicted projectile.**
   `PackController.TrySpawnBoundProjectile` always submits `EntityLifecycleKind.Spawn` with a null
   `PredictionId`. `ProjectileEventIdentity.DerivePrediction` has no runtime caller. Consequently
   the production `TrySpawnPredicted` arm is reachable only from tests.

3. **The runtime never requests merge or cancel.** No production caller constructs
   `EntityLifecycleKind.MergePredicted` or `CancelPredicted`. An authoritative spawn arrival cannot
   promote the local pooled object, and a server rejection cannot cancel it.

4. **Timeout cancellation is not pumped.** `PredictedArtifactRegistry.TryCancelExpired` has no
   production caller. Pending artifacts can time out only in the focused C4 test.

5. **Cancellation is not carried through the diagnostic registry.** The generic registry returns
   string codes and `Cancel(PredictionId)` does not accept a `SimDiagnosticCode`. The planted
   `PredictedArtifactMergeTimeout` and `PredictedArtifactCancelled` members in
   `Assets/Scripts/Simulation/SimulationDiagnosticCodes.cs` are not emitted by this path. D-5's
   “every cancel coded” requirement is therefore unmet even before transport wiring.

6. **There is no canonical spawn record.** The planned `ProjectileSpawnRecord` is absent. The
   current authoritative path sets the pooled object's Unity transform and calls `LaunchBound`
   from local `FireContext`; content, origin tick, origin, velocity, and optional prediction ID do
   not have one frozen wire representation.

7. **An NGO authoritative arrival is not intercepted for promotion.** The backend can promote an
   artifact when explicitly asked, but no network spawn handler resolves a prediction ID before a
   second visual is created. The no-double-visual property is thus a backend unit property, not an
   end-to-end property.

8. **Projectile content has no §C11 network policy.**
   `Tools/boundary/a2/network-prefabs.tsv` contains only Player and two vehicles, and projectile
   prefabs are not registered in `Assets/DefaultNetworkPrefabs.asset`. D-5 must choose and declare
   stable network identities/policies; homing and non-homing content cannot share an identity when
   their component sets differ.

9. **The migrated path is deliberately incomplete.** Only non-homing projectiles fired by a bound
   player `PackController` use deterministic lifecycle state. Homing missiles, turret/vehicle
   shooters, and unbound compositions remain on `ObjectPool`/legacy paths. This is acceptable as a
   staged content boundary only if D-5 explicitly limits its first policy row and tests to one
   migrated projectile family.

10. **Reliable projectile impact transport is absent.** Local committed damage/death events are
    landed, but there is no projectile-impact network message. `HitConfirmedRpc` is an owner hit
    confirmation and is not the general reliable impact channel required by §C11.

11. **Production speculative cues bypass the layer-2b policy.** For example,
    `Assets/Scripts/Runtime/Weapons/WeaponController.cs` rents muzzle-flash FX directly from
    `ObjectPool`. The generic cue policy is tested, but projectile muzzle flash/recoil/rumble are
    not routed through it, so `SpeculativeCues_PlayAtMostOnce_AndAreNotReplayed` is not discharged.

12. **The six named D-5 PlayMode outcomes are absent.** There is no
    `Assets/Tests/PlayMode/PredictedProjectileTests.cs`. Existing tests cover generic lifecycle
    mechanics and authoritative C5 projectile simulation, not predicted-disc merge, coded shot
    rejection, timeout reporting, predicted network-object death, projectile cue replay, or the
    200-projectile envelope.

## Protocol messages and IDs needed

The current highest message ID is 5. The execution map gives D-6 the single-writer protocol lane
before D-5. The reviewed D-6 design (`MULTIPLAYER_D6_BASELINE_DESIGN.md`) corrects the old two-message
forecast to three delivery-distinct members: reliable full, unreliable delta, and reliable control.
Preserving that order means IDs **6 through 8 belong to D-6**, and D-5 should consume the next three
permanent IDs:

| Proposed permanent ID | D-5 channel | Required semantic |
|---:|---|---|
| 9 | Projectile deterministic spawn | Spawn-once record containing stable content, origin tick, origin, velocity, and optional prediction ID. It must not create a second visual when the prediction ID is pending. |
| 10 | Projectile sparse correction | Replaceable authoritative projectile state, sent only at the frozen sparse cadence/condition; never per-tick state for every projectile. |
| 11 | Projectile reliable impact | Committed impact outcome delivered reliably and deduplicated through the landed D-4 event-key/commit path. |

Names, RPC directions, exact parameter types, delivery for the replaceable correction, maxima, and
the explicit server-rejection representation are not frozen anywhere in the repository. They must
be preregistered before code is written. In particular, “absence of a spawn until timeout” is not an
explicit coded rejection; the spawn response or another reviewed reliable outcome must carry the
server's rejection code without adding an undeclared fourth channel.

With protocol v10 current, the append-only lane order implies D-6 takes the next version transaction
and D-5 follows it. The historical version numbers printed in the old execution map are superseded;
the ordering and one-writer rule are not. D-5 must update `Tools/boundary/a2/protocol-messages.tsv`,
the E1 registry/views, protocol history, codec sizes, message/state goldens, and bandwidth rows as
one transaction. IDs must never be renumbered if lane scheduling changes.

## Measured-budget blocker

D-5 cannot satisfy its Definition of Done today:

- `Tools/boundary/a2/bandwidth-budget.tsv` has no rows for projectile entity policies or the three
  D-5 message types.
- Its per-client and server totals remain `not-allocated`; existing measured cells remain
  `not-measured`.
- No `projectiles-200` pcap/pcapng artifact exists under `Artifacts/`.
- Without actual transport messages, a capture cannot measure their framing, retransmission,
  packet rate, MTU fragmentation, serialization CPU, or server egress.

The 12-byte × 10 Hz arithmetic in `docs/MULTIPLAYER_PLAN.md` is explicitly refuted as evidence. A
synthetic capture may test the decoder but cannot close the bandwidth gate. Completion requires a
real dedicated-server/two-client capture with at least 200 concurrent projectiles, a provenance
sidecar, attribution through `Tools/wire`, preregistered allocations, and reported downstream plus
total server egress.

## Smallest safe implementation slice

1. **Finish the preceding D-6 wire transaction or explicitly reschedule it; do not take IDs 6–8
   concurrently.** Freeze D-5 IDs 9–11, message signatures, delivery, maxima, rejection encoding,
   projectile policy, and budget allocations before editing runtime code.
2. **Limit the first live slice to one migrated non-homing family (the Spinfusor disc).** Add its
   projectile policy/content entries and keep every excluded family on its named legacy path. This
   gives the required `LocalPredictedDisc...` end-to-end proof without pretending homing/turret
   migration happened.
3. **Add one canonical `ProjectileSpawnRecord` codec and one `ProjectileReplication` owner/server
   seam.** The predicting owner derives `PredictionId`, submits a predicted lifecycle spawn, and
   plays its cues through `LocalCuePolicy`. The server validates the command and emits either the
   authoritative spawn record or the frozen coded rejection. Spawn consumption must request
   `MergePredicted` before any new visual is created.
4. **Add the tick pump and diagnostics in the same slice.** Expiry and explicit rejection both
   request `CancelPredicted`, emit the registered `SimDiagnosticCode`, and leave no pending slot.
   Predicted cancellation must remain local-only and must never call NGO despawn.
5. **Land all three channels together.** Add sparse correction and reliable impact handling before
   advertising the projectile §C11 policy; a spawn-only network projectile would violate the
   contract's canonical three-channel policy.
6. **Prove the six named PlayMode outcomes with the production backend, then run the real
   `projectiles-200` capture.** Do not broaden to other projectile families until the no-double-
   visual, coded cancel, replay suppression, and measured budget gates are green.

This slice reuses the landed fixed-capacity registry, lifecycle service, pooled promotion backend,
event deduplication, confirmation frontier, and deterministic projectile state. It adds only the
missing production orchestration and the protocol surface required to make those mechanisms real.
