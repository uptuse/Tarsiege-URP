# Canonical runtime `SimulationContentManifest` composition proposal

This package closes the gap between the deterministic byte aggregator already in
`Assets/Scripts/Simulation/SimulationContent.cs` and a real, complete runtime manifest.
It is proposal-only: every file remains under this owned directory, and no live Unity
asset, scene, prefab, script, setting, or A2 table was changed.

## Finding

The current builder is a sound final aggregator, but it is not a composition root. It
sorts caller-supplied entries by `StableContentId`, prefixes manifest/protocol/RNG versions,
uses fixed little-endian integers, and SHA-256 hashes the result. It does **not**:

- discover the 46 rows in `Tools/boundary/a2/content-manifest.tsv`;
- add the one registered network prefab from `network-prefabs.tsv`;
- classify or serialize any ScriptableObject, project-setting, prefab, or scene field;
- reject empty payloads, incomplete coverage, or presentation data included by mistake;
- generate runtime content; or
- bind a production offline/server/client session.

`SimulationHostBootstrap` correctly refuses a missing/empty live manifest, and
`SimContextFactory` correctly refuses a zero live hash. No production caller currently
invokes `BindSession`. `NetworkSessionController` starts NGO without connection approval,
so neither peer transmits nor compares the content hash.

The A2 inventory currently contains 3 armor, 22 weapon, 11 pack, 2 vehicle, 5 turret
barrel, 2 project-settings, and 1 map row (46 total). Seven rows are `Unclassified`.
Eight ScriptableObject types are explicitly presentation-only and must stay outside the
hash. `DefaultNetworkPrefabs.asset` contains only `Player.prefab`, stable ID 7001, whose
serialized policy matches the A2 row (all enum values `1`: server/server-only/state
snapshots/match/public/server-spawned/always).

## Proposed data flow

1. A2 inventory tables remain the authority for coverage and permanent top-level IDs.
2. `canonical-fields.tsv` explicitly classifies every serialized field as `sim`,
   `presentation`, or `inert`, and gives every sim field one canonical encoding.
3. `stable-references.tsv` replaces string/path/object identity inside payloads with
   permanent IDs. Paths and Unity GUIDs are lookup inputs only; they are never emitted.
4. The Editor forge loads assets through Unity/`SerializedObject`, audits every visible
   property, serializes only `sim` fields, and refuses unknown types/fields/encodings.
5. Map collision is baked from source geometry and explicit `StableColliderAuthoring`
   IDs. Renderers, materials, lighting, names, hierarchy paths, YAML, cooked PhysX data,
   instance IDs, and GUIDs are excluded. Collider transforms, layers, enabled/trigger
   state, filtering, physics material values, primitive shapes, mesh vertices/indices,
   terrain heights, and terrain holes are included.
6. The forge feeds the existing `SimulationContentManifestBuilder`, then atomically
   emits generated C# containing the exact payload bytes and expected nonzero hash.
7. Offline, client, listen host, and dedicated server all read the one process-wide
   `CanonicalSimulationContent.Manifest`. There is no fallback builder or role-specific
   asset scan.
8. NGO approval sends exactly protocol `u16` plus the four hash `u64`s and rejects a
   malformed, protocol-mismatched, or content-mismatched peer before spawning a player.

The reviewable golden is a TSV of stable ID, kind, schema version, and canonical payload
hex. It is generated from Unity's object model—not from raw YAML. Ordinary CI runs
`Verify`, which regenerates in memory and byte-compares both generated C# and golden.
Only the explicit `UpdateGolden` command rewrites them.

## Canonical byte rules

- unsigned/signed integers: fixed width, little-endian, unchecked two's complement;
- booleans: exactly `00` or `01`;
- enums: declared numeric value as `i32`, with invalid enum values rejected;
- floats: finite IEEE-754 binary32 bits, little-endian; `-0` normalized to `+0`; NaN and
  infinities rejected;
- vectors/quaternions/bounds: component floats in named schema order;
- references: `StableContentId`, never path/name/GUID/instance ID;
- unordered ID sets: count then ascending unique IDs;
- arrays whose order is semantic: count then source order;
- manifest entries: ascending top-level stable ID (the existing builder contract).

Payload schemas are positional and protected by each row's `schema_version` plus the
checked-in golden. A field add/remove/reorder/retype requires a schema-version review and
golden update. Manifest format remains version 1 only if these encodings are accepted as
the intended original format; if format 1 shipped or was consumed elsewhere, introducing
this composer requires format 2.

`ContentHash256.ToString()` is the project's established four-little-endian-`u64` display
of the SHA digest, not conventional byte-by-byte SHA-256 hex. This proposal preserves that
wire/text contract.

## Field decisions

The proposed field table is exhaustive for the inventoried ScriptableObject schemas seen
in this worktree. Notable exclusions are narrowly justified:

- labels, reticles, viewmodels, sounds, muzzle/tracer/impact FX, beam color: presentation;
- `GroundProbe.normalSmoothing`: presentation because gameplay reads `Normal`, while only
  visuals read `VisualNormal`;
- `PlayerMotor.enableRenderInterpolation` and `NetworkTransform` interpolation controls:
  presentation;
- legacy `ArmorDefinition.diveEnergyDrain`, legacy internal motor cadence fields while C1
  owns the tick, inspector foldout state, and allocation/logging settings: inert.

All armor body/energy/movement/loadout values; all weapon cadence/ammo/damage/query/
projectile/beam/deploy values; all pack behavior values; all vehicle/turret values; physics
settings; gameplay layers; map collider source geometry; entity policy; motor/probe/health/
energy/ammo tuning; and replication authority/state-shape settings are included.

Two source observations deserve explicit review:

- `TimeManager` currently encodes approximately `0.02` seconds (50 Hz). Infantry's C1
  serial host is 60 Hz, but `FlyerMotor.FixedUpdate` consumes `Time.fixedDeltaTime`, so the
  50 Hz value remains simulation-sensitive and must be hashed until vehicles join C1.
- `UnityFrameClock` consumes `Time.deltaTime`; therefore time scale and maximum allowed
  timestep can affect tick accumulation and are included.

## Fail-closed behavior

Generation/verification aborts on any missing file, zero/duplicate ID, unknown kind,
unregistered reference key/object, missing or newly visible serialized field, absent
schema property, unknown encoding, invalid enum, non-finite float, duplicate set member,
unknown network-prefab component, repeated component schema without explicit instance IDs,
unknown collider type, unreadable mesh, missing terrain, collider without exactly one
stable ID, stale generated C#, stale golden, empty manifest, or zero/mismatched runtime
hash.

Presentation components are exempted by exact project type, or by Unity rendering/audio
base classes. Their gameplay anchors are not exempt: the camera/interaction origin and
weapon muzzle transform are serialized where referenced. A collider, gameplay layer, or
physics material under a visual hierarchy is still found by the scene/prefab collider
sweep and changes the hash.

## Blockers: fields not yet canonically representable

[`blockers.tsv`](blockers.tsv) is normative. The current tree cannot truthfully produce a
complete golden or a nonzero production hash yet:

- Map row 6101 has 258 colliders (255 mesh, 2 capsule, 1 terrain) and no explicit stable
  collider IDs. Hashing scene YAML, hierarchy paths, file IDs, GUIDs, or cooked PhysX data
  would violate §C8, so the forge must refuse it.
- Nineteen gameplay prefabs referenced by definitions are not in the content inventory.
  Their stable reference IDs can canonicalize links, but their own gameplay components,
  colliders, and physics materials remain unhashed.
- `Player.prefab` contains additional gameplay/NGO components and semantic child anchors.
  The proposed schema covers the observed high-risk fields, but the full component audit
  must pass in Unity before prefab 7001 can be emitted.
- Seven live content rows have kinds the runtime enum cannot represent. Mapping them to a
  convenient existing enum would be silent corruption.
- Runtime uses string keys (`weaponId`, `packId`, ammo and prefab names). The forge can map
  these strings to stable IDs without emitting strings, but runtime lookup should migrate
  to the same IDs to eliminate hashed/executed identity drift.
- Gameplay constants outside A2 content—currently including `GameLayers` masks/indices,
  pack satchel values, `HomingMissile` values, and `SpawnAllocator` constants—need
  immutable definitions or a canonical code-constants entry.
- This isolated worker had no connected Unity Editor instance. No generated hash in this
  proposal is claimed as evidence.

The placeholder generated runtime file deliberately has `IsComplete = false`. Applying
only part of this package stops all roles instead of letting an incomplete nonzero hash
masquerade as compatible content.

## Integration order for the main Unity-MCP writer

1. Review/add permanent `SimulationContentKind` values; copy the proposed TSVs into
   `Tools/boundary/a2`, and extend A2 global-ID validation to `stable-references.tsv`.
2. Copy proposed source files to their matching `Assets` locations. Add component schema
   IDs to a permanent registry if the hard-coded initial block is accepted.
3. Through Unity MCP, add `StableColliderAuthoring` bindings to all 258 scene colliders and
   add `SimulationSessionContentBinder` beside the C1 bootstrap. Do not edit scene YAML.
4. Inventory and classify referenced gameplay prefabs and remaining player-prefab fields.
5. Wait for compilation; inspect the Console; run the focused tests. The first expected
   failures should name blockers, never emit a partial manifest.
6. Run `UpdateGolden` once all classifications resolve. Review payload/generator diffs.
7. Run `Verify`, A2 boundary fixtures, EditMode tests, PlayMode C1 composition tests, and a
   dedicated server plus remote client negative-control mismatch.
8. Apply [`RuntimeBinding.patch.proposed`](RuntimeBinding.patch.proposed) and the approval
   integration before enabling any network role in a shipped build.

## Files

- `Runtime/CanonicalContentWriter.cs.proposed`: pure canonical primitive encoder.
- `Runtime/CanonicalSimulationContent.cs.proposed`: verified runtime singleton.
- `Runtime/GeneratedSimulationContentData.cs.proposed`: fail-closed placeholder.
- `Runtime/StableColliderAuthoring.cs.proposed`: explicit map collider identity.
- `Runtime/SimulationSessionContentBinder.cs.proposed`: common role binding.
- `Editor/ContentManifestForge.cs.proposed`: inventory, generation, golden, verify/update.
- `Editor/CanonicalSchemaRegistry.cs.proposed`: property audit and canonical encodings.
- `Editor/CanonicalMapColliderSerializer.cs.proposed`: source-geometry map bake.
- `Editor/StableIdPlanForge.cs.proposed`: append-only collider-ID authoring plan; Editor
  locators are never hash inputs.
- `Networking/ContentCompatibilityApproval.cs.proposed`: exact 34-byte approval payload.
- `Tests/ContentManifestForgeTests.cs.proposed`: writer, inclusion/exclusion, completeness,
  golden, and common-runtime-hash tests.
- `CI.proposed.yml`: verification/test commands and explicit update command.
- `canonical-fields.tsv.proposed`, `project-settings-fields.tsv.proposed`, and
  `stable-references.tsv.proposed`: reviewable schema/identity inputs.
