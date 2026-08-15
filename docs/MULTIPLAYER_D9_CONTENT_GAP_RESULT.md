# Multiplayer D-9 content-gap result

**Frozen:** 2026-08-14  
**Disposition:** **CANONICAL CONTENT CLOSED; LIVE ACTIVATION DEFERRED.** The complete hash and
34-byte decision seam now exist, but the live controller remains on its two-byte version-only
payload until the separately owned protocol/version/history transaction activates it.

This result records the implemented D-9 content transaction against
`MULTIPLAYER_B2_D_EXECUTION_MAP.md`. It does not spend a protocol version, alter history/goldens,
or activate the live `NetworkSessionController`.

## What already landed

- `SimulationContentManifestBuilder` already produces a stable-ID-sorted SHA-256 manifest over
  format, protocol/RNG versions, kind, schema, length, and canonical payload. Builder order
  independence is already tested.
- `CanonicalManifestSource.Build()` supplies the production rows from
  `content-manifest.tsv` plus registered network-prefab IDs 7001–7003 from
  `network-prefabs.tsv`. `C4CanonicalManifestTests` pins the built ID set exactly to both source
  inventories and tests deterministic builds, gameplay-field sensitivity, and presentation-field
  exclusion.
- The planned `ContentManifestForge.cs` plus `SimulationContentIndex.asset` responsibility has
  already landed in a different, sufficient form: `gen_manifest_ids.py` generates
  `ContentManifestIds.g.cs`, its `--check` path detects drift, and
  `GeneratedTablesMatchTheInventory`/`CoverageIsTheExactInventory` verify both directions. Do not
  add a redundant ScriptableObject index.
- Map row 6101 schema 3 contains 685 strictly ordered static-collider records and the canonical
  25-entity initial-population digest. The collider forge, population forge, registry-drift guard,
  and sensitivity tests are present.
- `ConnectionApprovalGate` already rejects malformed payloads and mismatched
  `SimulationProtocol.Version` with registered reason codes. `NetworkSessionController` already
  enables NGO connection approval for host, client, and server, supplies `ConnectionData`, installs
  the callback, returns the coded reason, and records `connection_approval_rejected`.
- The old D-9 assumption that this required a new Tarsiege application message is false for the
  current design: approval uses NGO's existing connection blob and does not add an RPC/custom
  message row. The controller wiring is therefore already landed; no second `ConnectionApproval`
  class is needed.
- ADR-0007 already settled that dynamic entity-instance and lifecycle-derived collider IDs are not
  content. They must not be added to the manifest. D-7's acknowledgement mechanism does not settle
  what initial scene population a complete late-join baseline represents.

## Canonical hash closure

### 1. Static map collision semantics (row 6101) — CLOSED 2026-08-14

Row 6101 now uses payload schema 3. `MapColliderRevisionEntry`, `MapColliderIdentity`,
`MapColliderCanonicalData`, `ColliderIdentityForge`, and
`CanonicalManifestSource.EncodeMapColliderRevision` explicitly encode:

- box, sphere, and capsule centres/dimensions/direction;
- canonical SHA-256 source-geometry digests for mesh vertices/topology/indices and terrain
  height/hole data, plus mesh convexity and cooking options;
- gameplay layer, active/enabled/trigger/contact state, contact offset, per-collider layer
  overrides, and contact-modification flags;
- assigned physics-material AssetDatabase GUID identity and every Unity 6 simulation value/combine
  mode;
- the pre-existing permanent ID, collider class, and quantized world transform; and
- the canonical 25-entity map initial population digest described in item 4.

The source digest never hashes a platform-specific cooked PhysX blob. The forge supports exactly
`BoxCollider`, `SphereCollider`, `CapsuleCollider`, `MeshCollider`, and the shipping scene's required
`TerrainCollider`; another subtype, an attached rigid/articulation body, a missing/unreadable source
mesh, unsupported topology, missing material GUID, invalid union field, or a changed public Unity
collider-property surface fails closed. The 685-entry shipping artifact was regenerated twice in
the live editor with byte-identical SHA-256
`a832c1ce6391601b60c07e923eb86669b0bc09a8b4a893fd328210f625a1be96`.

Focused field-sensitivity and fail-closed tests live in
`D9MapColliderCanonicalContentTests`.

### 2. Registered network prefabs — CLOSED 2026-08-14

`gen_manifest_ids.py` now mirrors the exact 7001–7003 inventory from
`network-prefabs.tsv` into `ContentManifestIds.NetworkPrefab`. The network-prefab forge emits
three deterministic `NetworkPrefabRevision` rows. Their canonical data includes gameplay
component composition, `activeSelf`, presentation-insensitive gameplay hierarchy paths, world
transforms, layers, colliders, CharacterController/Rigidbody properties, physics material identity
and values, stable referenced-content IDs, and every serialized `SimConfig` field.

Whole-prefab validation scans every component. A component is either gameplay, explicitly
presentation, or rejected; any serialized field on a gameplay component is `SimField`-classified
or explicitly excluded. A newly added component carrying `SimConfig` is discovered without the
gameplay allowlist. Missing scripts, unknown content IDs, unclassified components/fields, and
unsupported codecs fail closed.

### 3. Player-prefab serialized movement/query tuning — CLOSED 2026-08-14

All 58 serialized `PlayerMotor` `SimConfig` fields are enumerated and sensitivity-tested:

- definition/base motion: `armor`, `gravity`, `jumpSpeed`, `walkableAngle`,
  `overspeedFriction`, `steepSlideFrictionMult`, `verticalTerminal`, `jetDetachGrace`, `hopGrace`,
  `tickRate`, `maxTicksPerFrame`;
- attachment: `detachLookahead`, `detachClearance`, `reattachLockout`, `surfaceSnapMaxGap`,
  `surfaceSnapDeadband`;
- ski/carve: `skiGripSteep`, `skiGripFlat`, `skiGripCurve`, `skiFloorSpeed`, `skiFloorWidth`,
  `skiGravResidual`, `skiGravResidualSteep`, `skiAccelScale`, `skiWishdirPush`,
  `skiCleanlineGripRelief`, `skiExitGrace`, `skiExitFriction`, `carveTurnRate`, `carveLatAccel`,
  `carvePumpGain`, `carveMinSpeed`, `skiLowSpeedAssistEngage`, `skiLowSpeedAssistRelease`;
- flight/dive: `jetForwardAccel`, `jetUphillKick`, `jetForwardSoftCap`, `jetVerticalSoftCap`,
  `airControlSpeed`, `airControlMultiplier`, `dragFreeSpeed`, `airDrag`, `diveGravityMult`,
  `diveRampTime`, `diveSteerRate`, `diveTraverse`, `diveLookahead`, `diveProbeUp`,
  `diveProbeDown`; and
- landing/pound: `landingRedirectEfficiency`, `landingRedirectMaxSin`,
  `landingRedirectMinSpeed`, `landingRedirectMinImpact`, `groundPoundForceThreshold`,
  `groundPoundMaxDamage`, `groundPoundMaxRadius`, `groundPoundImpulse`,
  `groundPoundForceCap`.

`GroundProbe.probeDistance` and `normalSampleRadius` are encoded and sensitivity-tested.
`GroundProbe.normalSmoothing` is classified Presentation and tested not to move the digest.
The nonserialized `_world` binding is composition, not content. `PlayerMotor.enableRenderInterpolation`
remains Presentation and excluded.

### 4. Map spawn-seed/initial-population ruling — CLOSED 2026-08-14

The shipping scene derives an initial population locally, so the negative ruling was rejected.
`MapInitialPopulationForge` emits a stable ordered digest for 25 Health-owned scene entities:
2 generators, 6 base turrets, 2 vehicles, and 6 target dummies among the complete entity set.
It encodes stable scene/entity keys, activation/layer/transform, gameplay composition and initial
state, stable content references, special turret/vehicle/dummy data, and physics surfaces. Row 6101
schema 3 appends the entity count and digest, avoiding an unowned new protocol inventory atom.

## Exact approval gap

The live payload remains exactly two little-endian bytes (`PayloadBytes = 2`) and the existing
controller still calls that lane. A separate, non-live seam now exposes
`VersionAndHashPayloadBytes = 34`, `BuildPayload(version, hash)`, and
`Decide(payload, localVersion, localHash)`. It encodes the version at offset 0 and four
little-endian `ContentHash256` words at offset 2, rejects every wrong length, gives version
mismatch precedence, and returns typed `ContentHashMismatch` on a hash mismatch. Tests pin every
byte and both decision paths. A 34-byte payload passed to the existing live overload still fails
closed as malformed.

Remaining activation work is intentionally outside this content transaction: freeze one manifest
per session, wire the explicit overloads into `NetworkSessionController`, spend the owned protocol
lane, update history/goldens/reason emission, and archive the two-build negative control.

## Smallest safe transaction

Do not append the hash first. The smallest safe transaction is one ordered closure, with no live
hash comparison until its final stage:

1. **Close row 6101 — DONE 2026-08-14.** Extend `MapColliderRevisionEntry`, `MapColliderIdentity`, and
   `ColliderIdentityForge`; regenerate `MapColliderRevision.g.cs`; explicitly encode the shape,
   source-mesh canonical geometry digest, convexity, gameplay layer, and physics material data in
   `CanonicalManifestSource`. Advance the row's payload schema. Add field-sensitivity tests for
   every supported collider shape, layer, and material, plus deterministic mesh, unsupported-type
   fail-closed, and presentation-only negative tests.
2. **Close prefab inventory and step 5 — DONE 2026-08-14.** Extend the existing generated-C#
   inventory pipeline to
   mirror IDs 7001–7003 from `network-prefabs.tsv` (do not introduce the obsolete index asset).
   Forge or explicitly encode normalized simulation values for each registered prefab as
   `NetworkPrefab` rows, using stable IDs for referenced content. Add a source-driven coverage test
   that fails on any unclassified serialized gameplay field, field-sensitivity tests for the
   PlayerMotor/GroundProbe surface above, collider/layer/material tests, and presentation-only
   immunity tests.
3. **Settle item 8 — DONE 2026-08-14.** The stable map initial-population digest is appended to
   row 6101 schema 3 and regenerated/tested.
4. **Expose the non-live decision seam — DONE 2026-08-14.** Extend `ConnectionApprovalGate` with
   the fixed 34-byte codec and decision overload (version at 0, four `ContentHash256` words at 2
   in explicitly tested endianness). Match, mismatch, malformed-length, version-precedence,
   exact-code, and exact-byte-codec tests are present. The live two-byte API remains unchanged.
5. **Spend and activate the protocol lane deliberately — REMAINING.** Freeze one canonical
   manifest/hash before session start, pass the same local hash to payload creation and server
   evaluation, and add the controller-level refusal proof. Although NGO carries the blob and no new
   `protocol-messages.tsv` row is warranted, changing the accepted payload from 2 to 34 bytes is a
   connection contract change; `ConnectionApprovalGate` itself requires a version spend. Current
   v10 is frozen and POSTURE assigns the next protocol lane elsewhere, so D-9 must take the next
   lane owner-approved version/history/golden transaction rather than choosing a number or editing
   goldens opportunistically.

The content side is now complete; enforcing the longer payload without the coordinated version
transaction would still reject every existing peer as malformed.
