# Sol C3 proposal — avatar aggregate and restore completeness

This directory is the complete C3 proposal source. It changes no `Assets` file and makes no claim
that Unity tests have run. The `.cs.proposed` files are compilation units intended to be renamed and
split at their target comments during integration; `integration/REQUIRED_CHANGES.md` contains the
mechanical edits to the current components.

## Resulting contract

- The avatar aggregate has exactly seven explicit component IDs: motor 1, probe 2, energy 3,
  health 4, weapons 5, ammo 6, pack 7. Every adapter has a nonzero schema version.
- GroundProbe owns ID 2 and schema 1 but serializes only its two-byte schema header. Gameplay probe
  results are `DerivedCache`; `_smoothedNormal`/`VisualNormal` are `Presentation`. The PlayMode poison
  replay is the decision gate. Do not add the visual cache to state merely to make a test convenient.
- `AvatarStateCapture` carries a layout fingerprint over protocol version plus ordered
  `(ComponentTypeId, SchemaVersion)`. A mismatch is rejected before the first component restore.
- Each state owner implements capture, restore, exact hash, diagnostic digest, and validation.
  Component digests identify the first differing component and print typed hash/validation values.
- Energy regen, active-pack drain/repair, weapon spin/bloom, trigger-edge consumption, and cooldowns
  run once per 60 Hz tick at `WeaponsAndActions`. Cooldowns and regen gates are `SimTick` deadlines;
  integrated values remain floats advanced by fixed tick delta.
- Ammo runtime identity is `StableContentId`; storage is fixed arrays in registered ID order. Strings
  exist only as a one-time import bridge.
- The poison test asserts it found fields, restores, then compares each field with the failure text
  `Type.Field was not restored`. The replay test records 240 ticks and reports the first differing
  tick/component. No hash-only failure is accepted as diagnosable.

## Files

- `Simulation/AvatarComponentState.cs.proposed` — IDs, ammo table, versioned records and codecs.
- `Runtime/AvatarStateAdapters.cs.proposed` — six new adapters, seven-way aggregate, capture envelope,
  per-component diagnostics. Existing `PlayerMotorStateAdapter` remains component 1.
- `Runtime/C3ComponentContracts.cs.proposed` — component capture/restore seams and complete fixed-tick
  energy/pack/weapon methods.
- `Runtime/AvatarGameplaySystem.cs.proposed` — stable-entity, once-per-tick driver.
- `Tests/EditMode/AvatarStateContractTests.cs.proposed` — T1, T3, T4, IDs/layout/schema/defaults/ammo.
- `Tests/PlayMode/AvatarRestoreReplayTests.cs.proposed` — T2 and the GroundProbe visual-cache poison.

## Protocol and content implications

This is a protocol break, not a local refactor:

1. Bump `SimulationProtocol.Version` from 1 to 2 when integrating. Existing captures/snapshots are
   rejected; there is no ambiguous upgrade from string-keyed dictionary order.
2. Regenerate the golden vectors for all six new codecs and the composed layout. The GroundProbe
   payload is two schema bytes and still changes the aggregate from the interrupted six-adapter
   shape to the required seven-adapter shape.
3. Add the ammo table version and ordered IDs, every weapon/pack stable ID, their simulation fields,
   tick rate, and rounded duration ticks to `SimulationContentHash`. Any mismatch rejects connection
   approval under §C8.
4. At 60 Hz, current delays canonicalize as: energy drain 0.2 s → 12 ticks, empty delay 0.35 s →
   21 ticks, and minimum fire interval 0.05 s → 3 ticks. `ceil(seconds * tickRate)` is protocol
   behavior. Changing rounding or tick rate is a protocol/content change.
5. Ammo IDs 1001–1007 and component IDs 1–7 are append-only and never reused. Adding an ammo type
   bumps `AmmoTypeCatalog.TableVersion`, `AmmoInventoryState.CurrentSchemaVersion`, protocol version,
   content hash, and golden vector.
6. Weapon and pack names/paths never enter state or hashes. Stable definition IDs must be populated
   before a live aggregate is built; zero is allowed only for “no ammo pool” and “no pack equipped.”
7. Presentation callbacks are not emitted by restore. C5 still owns suppression during replayed live
   mutations, death/despawn commitment, and the conversion of current deployable GameObject handles
   to stable lifecycle handles.

## Exact integration and Unity MCP order

Run this order against the checkout that will receive the C3 PR. The currently connected Editor in
the proposal worktree session points at `/Users/koshy/Tarsiege-URP`, not this worktree, so it is not
valid evidence for these unintegrated files.

1. Through Unity MCP, read `mcpforunity://instances`, set the exact active instance, then read
   `mcpforunity://project/info` and require its `projectRoot` to equal the integration checkout.
   Stop if it does not.
2. `read_console {action:"clear"}`.
3. Integrate `Simulation/AvatarComponentState.cs.proposed` first. `refresh_unity`; poll editor state
   until `is_compiling=false` and domain reload is complete; read detailed errors. Zero errors is a
   prerequisite for continuing.
4. Apply the component seams and classifications from `integration/REQUIRED_CHANGES.md`, then add
   `Runtime/C3ComponentContracts.cs.proposed`. Refresh/poll/read errors again.
5. Add/split `Runtime/AvatarStateAdapters.cs.proposed`. Refresh/poll/read errors. Only now may the new
   adapter types be referenced.
6. Add `Runtime/AvatarGameplaySystem.cs.proposed`; register actor set/system 20 in the bootstrap and
   avatar register/unregister paths. Refresh/poll/read errors. Load `TarsiegeSandbox` and verify
   exactly one enabled `SimulationHost` before entering Play mode.
7. Migrate weapon/pack stable IDs and ammo IDs through Editor/import tooling, regenerate the canonical
   content manifest, bump protocol to 2, and validate that no zero/duplicate/unregistered ID remains.
   Refresh and read errors. No raw YAML editing.
8. Add the EditMode test proposal. Run Unity MCP `run_tests` in EditMode with group
   `AvatarStateContractTests`; poll the returned job to terminal state. Require a nonzero test count,
   zero failed, and zero errored.
9. Prove T3 detects omissions: in a temporary local change only, remove one assignment from a
   component restore, rerun `PoisonedFieldsAreAllRestoredAndFailureNamesTypeDotField`, and record the
   failure containing the exact `Type.Field`. Restore the assignment, rerun the full EditMode group,
   and require green. Do not commit the deliberate defect.
10. Add the PlayMode test proposal. Run group `AvatarRestoreReplayTests`; require both tests discovered
    and green. The replay is 240 ticks. A CharacterController/PhysX residual is reported, not asserted
    bit-identical across processes; same-process exact trace is the contract here.
11. `manage_editor {action:"play"}` for 10 seconds, read restore diagnostics, then stop. Require no
    `movement.*` or `energy.*` validation codes and an aggregate report of exactly seven adapters.
12. Run the boundary gate and its self-test, then use MCP to read errors/warnings. Require zero errors;
    compare warnings by text/count with `Tools/boundary/a2/evidence-baseline.tsv`. Only after those
    checks may the C3 PR claim green.

Unity MCP is a local fast loop, not dedicated-server, Linux CI, or cross-process evidence. The C3 PR
must say which of the above actually ran and attach job counts; “0 failed” with zero discovered tests
is not evidence.
