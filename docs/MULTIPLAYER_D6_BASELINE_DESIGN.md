# Multiplayer D-6 baseline/state channel — implementation design

**Status:** implementation-ready source census and design; no runtime or protocol change is made by
this document.  **Current protocol:** v10.  **Authority:** `MULTIPLAYER_DESIGN.md` §C2/§C3/§C5/
§C15.3/§C16, `MULTIPLAYER_B2_D_EXECUTION_MAP.md` D-6, and the R26 amendment in
`docs/proposed/phase-d-pre/CHARTER.md`.

## 1. Disposition

D-6 is unblocked by D-2, but the old two-message sketch is not sufficient for the contract it claims.
It names `BaselineFull` and `BaselineRequest` while also requiring live delta rejection and replacing
`NetworkTransform` with `RemoteSnapshotBuffer`.  A full baseline and a replaceable delta require
different delivery policies: **full is Reliable; delta is Unreliable; request/control is Reliable**.
Encoding full and delta as a discriminated union merely to preserve a two-row forecast would hide that
policy difference and violate §C16.  The implementation should therefore amend the forecast to **three
messages in one D-6 version transaction**.  This is one version spend, not three.

The landed seven-component avatar capture is the correct mutable-state body, but it is not yet a
complete network baseline. `WeaponControllerState` carries only `LoadoutFingerprint`; no captured
record carries the authoritative armour ID or ordered weapon IDs. Consequently D-6 must add a small
configuration prefix before it may perform R26's required deletions. Deleting `_replicatedHealth` or
`MirrorServerLoadoutForPresentation` before that prefix is live would reintroduce permanent-death and
client-loadout lies.

Recommended complete vertical slice:

1. land canonical full/delta/control codecs and their stores/limiters;
2. build and consume them only at named simulation stages;
3. seed a remote snapshot buffer, then disable/remove `NetworkTransform`;
4. prove authoritative armour, ordered kit, health and selected weapon on a real client;
5. perform the three R26 supersession deletions in that same transaction;
6. bump/bless once through the staged protocol script.

## 2. Current source census

| Concern | Landed source | D-6 consequence |
|---|---|---|
| Tick and ingress discipline | `SimulationPipeline.cs`; `OwnerPredictionController` consumes at `AcceptAndValidateCommands` order -1 | Baseline consumption must be a registered system at the same named boundary, before owner reconciliation. RPC bodies only decode, validate envelope bounds and enqueue. |
| Server snapshot boundary | `OwnerCorrectionSendSystem` at `BuildSnapshots` | Add one sibling send system; do not sample from `Update` or from an RPC. |
| Avatar aggregate | `AvatarStateAdapterSet` + `ComposedStateAdapterRegistry` | Seven canonical components already exist in stable `ComponentTypeId` order. Reuse `CaptureAll`; do not invent a parallel serializer. |
| Aggregate body sizes | movement 77, ground probe 2, energy 39, health 27, weapon 31, ammo 72 at the current 7-slot table, pack 367 | Current full mutable body is **615 bytes**. The full envelope remains below the 1200-byte ceiling, but must use a literal checked maximum and a golden. |
| Configuration missing from aggregate | `Loadout`, `PlayerAvatar.ApplyLoadout`, `WeaponControllerState.LoadoutFingerprint` | Full baseline must additionally carry armour identity and ordered weapon identities. Pack identity is already in `PackControllerState`. |
| Content resolution | `ContentManifestIds`, `WeaponTypeIds`, `PackTypeIds`, `CanonicalManifestSource` | Armour uses the manifest-space armour ID; weapons use existing append-only `WeaponTypeIds`. A Runtime catalog resolves IDs to Resources assets and validates before mutation. Names never ride the wire. |
| Owner prediction | `OwnerCorrection`, `OwnerPredictionHistory`, `OwnerPredictionController` | A full baseline is stronger than a correction: it resets history, staged command/frontier state and adopts the authoritative aggregate atomically. Ordinary deltas must not overwrite owner movement; message 5 remains the owner movement channel. |
| Remote motion | server-authoritative `NetworkTransform`; `PredictedOwnerTransformPolicy` suppresses it only for the predicting owner | D-6 owns `RemoteSnapshotBuffer`; remote gameplay remains disabled. Remove `NetworkTransform` only after every remote has a seeded buffer and a presentation writer. |
| Demo state scaffolding | `_replicatedHealth`, `MirrorServerLoadoutForPresentation`, `NetworkSpawnLoadout` derivation | R26 requires `_replicatedHealth`, armour derivation, and the residual kit mirror/method to disappear together with their working successor. Server `NetworkSpawnLoadout()` may remain as the authority's default policy. |
| Recovery diagnostics | `BaselineMissing=19`, `BaselineInvalid=20`, `BaselineRecoveryRateExceeded=21` | Reuse all three. No diagnostic enum append is needed. Register the corresponding reason strings/events if not already emitted. |
| Event/frontier reset | `CommittedEventLog.ResetToBaseline`, `SimulationEventRouter.ResetToBaseline` | Invoke through an optional baseline-reset participant when a client session owns such a log. Do not create a second ledger. Current predicting-client composition has no committed-event ingress. |
| Predicted artifacts | `PredictedArtifactRegistry.ClearAfterBackendReset` | D-5 later supplies the cancel/merge participant. D-6 exposes the reset hook now but must not clear a live backend behind its back. |
| Late join | D-7 is blocked by D-6 and D-9 | Publish an applied `(generation, tick)` receipt locally and reserve the control-message acknowledgement shape now; D-7 consumes it without changing the D-6 codec. |

## 3. Canonical wire records

All integers are little-endian. Every top-level payload has a two-byte schema header. No wire record
contains a managed string or an unbounded collection.

### 3.1 `AvatarBaselineFull` / `AvatarBaselineFullCodec`

Place in `Assets/Scripts/Simulation/AvatarBaselineState.cs`.

```text
ushort schemaVersion (=1)
ulong  entityId
uint   authoritativeTick
uint   generation                 // increments for spawn/reconnect/config replacement
ulong  layoutFingerprint          // AvatarStateAdapterSet's protocol+component schema layout
uint   armourManifestContentId
byte   weaponCount                // 0..4
uint[4] weaponProtocolContentIds   // ordered; unused slots MUST be zero
float  headingDegrees             // canonical [0,360); remote rotation has no other authority
byte   componentMask              // v1 full requires bits 0..6 set, bit 7 zero
byte[615] componentPayloads        // seven canonical payloads, ComponentTypeId order
```

The v1 byte size is **667**: 2+8+4+4+8+4+1+16+4+1+615. The implementation must not trust prose
arithmetic alone: derive the current component sum in a planted test and place the resulting **literal**
in the codec before preregistration. Full decode validates length, schema, nonzero entity/generation,
known layout, armour/weapon IDs, canonical zero-fill, all component schemas and all component values
before returning an accepted record.

### 3.2 `AvatarStateDelta` / `AvatarStateDeltaCodec`

Place beside the full record. This is a component-sparse delta: changed components are transmitted as
their complete canonical component payload, not as field arithmetic. That keeps every existing codec
and validation rule authoritative.

```text
ushort schemaVersion (=1)
ulong  entityId
uint   authoritativeTick
uint   generation
uint   baselineTick
ulong  layoutFingerprint
float  headingDegrees             // canonical [0,360); present even for sparse component deltas
byte   componentMask              // nonzero, bits 0..6 only
ushort payloadLength              // <= 615
byte[payloadLength] payloads       // selected components in ComponentTypeId order
```

No config fields occur in a delta. Armour, ordered kit, component layout or generation change forces a
new full baseline. Decode requires the length to equal the exact sum selected by the mask; trailing,
missing and out-of-order bytes are rejected as `BaselineInvalid`.

Heading is explicit because none of the seven landed component captures contains avatar yaw. Omitting
it would make `RemoteSnapshotBuffer` a position-only successor and leave `NetworkTransform` as a second
rotation authority forever. This amendment was made before the v11 history/golden transaction.

### 3.3 `BaselineControl` / `BaselineControlCodec`

```text
ushort schemaVersion (=1)
byte   operation                   // RequestFull=1, AppliedAck=2
ulong  entityId
uint   generation
uint   baselineTick
```

`RequestFull` is live in D-6. `AppliedAck` is parsed, bounded and recorded but is consumed for
activation only by D-7. Reserving it is necessary for D-7's documented lane-free status; otherwise
D-7 secretly needs another protocol bump.

### 3.4 RPC declarations and delivery

Append message IDs after the landed 1..5 range; never reuse retired ID 4.

| ID | Member | Direction | Delivery | Maximum |
|---:|---|---|---|---:|
| 6 | `NetworkPlayerOwnership.BaselineFullRpc(BaselineFullMessage)` | server -> specified client(s) | Reliable | codec literal + 48-byte framing, rounded to the next declared ceiling below 1200 |
| 7 | `NetworkPlayerOwnership.StateDeltaRpc(StateDeltaMessage)` | server -> specified client(s) | Unreliable | maximum sparse-delta codec size + 48-byte framing |
| 8 | `NetworkPlayerOwnership.BaselineControlRpc(BaselineControlMessage, RpcParams)` | client -> server | Reliable | fixed control size + framing |

NGO wrappers live in `Assets/Scripts/Networking/Players/`, mirror `OwnerCorrectionMessage`, use fixed
bounded buffers, and convert malformed input to data (`DecodeCode`/validation code) rather than throw
from a transport callback.

## 4. Runtime mechanisms and exact seams

### `EntityBaselineStore`

New file: `Assets/Scripts/Networking/Players/EntityBaselineStore.cs`.

- fixed-capacity entity slots; no unbounded dictionary growth on ingress;
- key is `(EntityId, generation)` and value includes full-baseline tick, last state tick, layout,
  config IDs and the seven latest canonical component payloads;
- `TryStageFull` is latest-generation/latest-tick wins and idempotent for byte-identical repeats;
- `TryStageDelta` rejects before spawn/full (`BaselineMissing`), wrong generation/layout/base tick
  (`BaselineInvalid`), stale duplicate idempotently, and future/ambiguous tick with
  `BaselineInvalid`;
- a rejected delta does not change one byte of the stored baseline;
- accepted sparse components merge into a new complete staged snapshot, then publish atomically.

### `BaselineRecoveryLimiter`

New file: `Assets/Scripts/Networking/Players/BaselineRecoveryLimiter.cs`.

Use fixed per-client slots and simulation ticks. Initial declared policy: at most two admitted requests
per client in a 120-tick window, coalesced by `(clientId, entityId, generation)` so one abusive client
cannot enqueue duplicate full builds. A third returns `BaselineRecoveryRateExceeded` and performs no
capture/send. Unknown client/entity, non-observer, or generation mismatch returns `BaselineInvalid`.
The numbers live in Networking (not as Simulation const atoms), are constructor-injected for tests,
and must be measured/reviewed before retuning from evidence.

### `BaselineApplySystem`

New file: `Assets/Scripts/Networking/Simulation/BaselineApplySystem.cs`.

- register empty during client composition, then bind avatar targets at `OnNetworkSpawn`;
- `Stage = AcceptAndValidateCommands`, `OrderWithinStage = -2`, a new append-only stable system ID;
- drains bounded staged records only here, before `OwnerPredictionController` (-1) and command ingest
  (0);
- full owner application: preflight config and all seven payloads, apply config, restore aggregate,
  reset prediction/history/frontiers, then publish Applied; ordinary delta applies non-movement
  components only to the owner (movement remains message 5's responsibility);
- remote application: preflight/apply config and non-movement state, enqueue movement into the remote
  buffer; never register a remote motor/gameplay actor;
- on any unexpected application exception, restore the previously captured config+aggregate and latch
  the session fatal. Continuing from a partly restored aggregate is forbidden.

`IComponentStateAdapter` currently validates only live state, so D-6 must add a payload-preflight seam
(for example `ValidateCaptured(ReadOnlySpan<byte>)`) to all seven adapters or an equivalent typed
`AvatarBaselineValidator`. Sequential `RestoreAll` followed by `ValidateAll` is not acceptable: the
first components have already mutated if the seventh fails.

### `BaselineSnapshotSendSystem`

New file: `Assets/Scripts/Networking/Simulation/BaselineSnapshotSendSystem.cs`.

- sibling of `OwnerCorrectionSendSystem`, `Stage = BuildSnapshots`;
- captures each registered authoritative avatar once per selected send tick;
- sends Reliable full on first observation, spawn/generation/config change, and one admitted recovery
  request; sends Unreliable component-sparse deltas otherwise;
- owner still receives message 5 at 60 Hz for movement reconciliation. State deltas carry health,
  energy, weapon/ammo/pack changes; remote clients additionally consume movement deltas;
- D-6 starts every observer at the contract's near tier (30 Hz) unless an already-authoritative
  relevance tier is available. Mid/far 15/5 selection must not be inferred from an ad-hoc distance
  check; it belongs to the relevance owner. The send cadence and bytes are recorded for E2/E3.

### `RemoteSnapshotBuffer`

New file: `Assets/Scripts/Networking/Players/RemoteSnapshotBuffer.cs` (pure bounded data structure),
plus `RemoteSnapshotPresenter.cs` for render-time application.

- fixed ring, ordered with `TickMath`, duplicate-idempotent, rejects ambiguous/stale ticks;
- samples at server tick minus §C2's six-tick interpolation delay;
- initial slice uses interpolation only and clamps to the newest sample (declared extrapolation
  horizon **zero**). A nonzero extrapolation horizon is a later measured policy, never an accidental
  `velocity * unboundedTime`;
- presenter writes only the remote proxy's render transform; it never runs `PlayerMotor`, weapons,
  packs, collisions or remote gameplay;
- keep `NetworkTransform` enabled until the first valid full baseline seeds the buffer. Then suppress
  it per remote instance. Remove the prefab component through Unity MCP only after a two-client test
  proves every remote has exactly one writer.

## 5. Atomic configuration and the R26 deletion gate

Add `AvatarBaselineCatalog` in Runtime. It resolves the armour manifest ID and ordered
`WeaponTypeIds` to assets, verifies armour slot/forbidden-weapon rules, reconstructs a `Loadout`, and
preflights its fingerprint against `WeaponControllerState.LoadoutFingerprint`. Apply the reconstructed
loadout with `refill:false` before restoring the seven authoritative component payloads.

Only after the live client proves all four facts below may the old paths be deleted:

1. armour/movement tuning comes from the baseline's authoritative armour ID;
2. HUD/viewmodel kit order comes from the baseline's authoritative weapon IDs;
3. refused server weapon selection is corrected by authoritative `WeaponControllerState.Slot`;
4. death and revive arrive through `HealthState`, including a late observer's current health.

Then, in the same version transaction:

- delete `_replicatedHealth`, its subscriptions/callbacks and protocol message row 4 (ID stays
  retired forever);
- delete `MirrorServerLoadoutForPresentation` and its call;
- remove the client-side armour/kit derivation described by R26;
- remove `NetworkTransform` from the Player prefab through Unity MCP after the remote-buffer gate.

## 6. Dependencies

- **D-4:** not a prerequisite to state storage. If D-4's scope is skipped, record that disposition
  before choosing D-6's version. If a client committed-event log exists, baseline application calls
  its landed `ResetToBaseline`; D-6 neither duplicates nor redesigns event keys.
- **D-5:** follows D-6. D-6 defines `IBaselineResetParticipant` and invokes participants after a
  validated full restore. D-5 plugs predicted-artifact cancel/merge cleanup into it. Until D-5 is
  live, the client composition must continue to have no predicted gameplay artifacts.
- **D-7:** consumes the full-applied receipt and `AppliedAck` control operation. Activation remains
  blocked on D-9 content compatibility as well; D-6 does not claim late-join completion.
- **D-8:** owns ordering of spawn/final state/committed events/despawn. D-6 proves only that an entity
  cannot accept a reference/delta before spawn+full; it does not claim final-despawn ordering.

## 7. Protocol/golden transaction

Do not hard-code a version number until `MULTIPLAYER_D4_SCOPE_RESULT.md` records whether D-4 spent or
skipped its reserved slot. From current v10, D-6 takes the next actually free version (normally v11
if D-4 is a recorded zero-atom skip).

Predeclare every atom before code: the three RPC rows, top-level structs/enums/fields, literal codec
sizes, wrapper sizes, maxima/delivery, state-struct/array declarations, row-4 removal, and all R26
deletions. Update both A2 and E1 wire registries. Generate, independently decode, and append at least:

- full-minimum-valid;
- full-maximum/config-extremes (four weapons, all component payloads);
- delta-movement-only;
- delta-all-components;
- control-request and control-applied-ack;
- the three `ProtocolMessageSchema` rows.

The staged apply script must capture pre/post surface, require only the predeclared diff, regenerate
goldens from codecs, run an independent Python decode, update `SimulationProtocol.Version`, append one
history row, and rerun A2-006/A2-007 plus the E1 registry. No hand-edited golden bytes.

## 8. Validation matrix

### EditMode (new `BaselineStoreTests` and codec tests)

- `DeltaBeforeSpawn_IsRejected`
- `DeltaWithMissingBaseline_IsRejectedNotApplied`
- `DeltaWithInvalidGenerationTickOrLayout_YieldsBaselineInvalid`
- `RejectedDelta_LeavesEveryStoredByteUnchanged`
- `SpawnAndFullBaselinePrecedeAnyDeltaOrReference`
- `BaselineApplication_IsIdempotent`
- `FullAndDeltaCodecs_RejectLengthSchemaMaskAndZeroFillViolationsWithoutThrowing`
- `PayloadPreflight_RejectsTheSeventhComponentBeforeAnyLiveMutation`
- `RecoveryRequests_AreRateLimitedAndCoalesced_WithACode`
- `FullEnvelope_ByteSizeIsTheSumOfItsDeclaredParts`
- `SparseDelta_LengthEqualsSelectedCanonicalComponents`
- `RemoteBuffer_IsWrapSafeBoundedAndDuplicateIdempotent`
- `RemoteBuffer_ClampsAtZeroExtrapolationHorizon`

### PlayMode / Unity MCP

- dedicated server + two remote clients: one predicting owner, one remote observer;
- callback enqueue causes no immediate transform/state mutation; the next named stage does;
- owner baseline reset clears prediction history/frontier once and resumes prediction;
- remote gameplay components never tick and its transform has exactly one writer;
- armour, ordered kit, selected weapon, damage, death and revive agree on both clients;
- dropped delta causes a coded request and one bounded full recovery;
- abusive requests exceed the limiter without additional captures/sends;
- late-spawn observer sees current health and kit, not constructor/default state;
- full PlayMode/EditMode red sets are same or improved, console has zero unexpected errors, both
  boundary gates and wire/evidence suites pass.

Record wire captures for full burst and steady sparse delta. D-6 is behaviorally complete only after
the old paths are deleted and the two-client gate passes; a green store-only fixture is mechanism,
not completion.

## 9. Blockers and non-claims

1. **D-4 disposition must be recorded before the version number is chosen.** It does not block code
   design or non-versioned tests.
2. **The execution map's two-message forecast must be amended to three explicit delivery rows.** A
   union with one delivery mode is not an acceptable workaround.
3. **Authoritative armour/ordered-kit identity is absent from current captures.** The configuration
   prefix and resolver are mandatory for R26 deletion.
4. **Current adapter restore is not atomic against hostile payloads.** Payload preflight is mandatory.
5. D-6 does not complete content compatibility (D-9), late-join activation (D-7), committed-event/
   despawn ordering (D-8), predicted projectile merge/cancel (D-5), or measured scale budgets (E2/E3).
