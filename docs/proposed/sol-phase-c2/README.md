# Sol phase C2 — deterministic Unity world-query proposal

This directory is an integration-ready proposal only. Nothing here is under `Assets/`, and
Unity does not import `*.cs.proposed`. The production and test C# candidates are complete
sources; the `*.patch.proposed` files are the intentionally small edits to existing C1 or
large Runtime files.

## Contract

- Every returned prefix is ordered by `QuantizedDistance`, then `StableColliderId`.
  Quantization is `floor(distanceMetres * 1000 / quantumMillimetres)`. The quantum is a
  required, nonzero `SimulationConfig` value and must also be serialized into the canonical
  `MapColliderRevision` manifest payload. There is no fallback quantum.
- Negative, NaN, and infinite query or hit distances are rejected. A zero or non-finite
  direction and a non-positive/non-finite sphere radius are rejected.
- `SimQueryResult.Count` names the only valid prefix. `Count == effectiveCapacity` with
  `Overflowed == false` is **exact-full**. The same count with `Overflowed == true` is a
  deterministically selected closest prefix of a larger result set.
- The Unity adapter allocates `candidateCapacity + 1` PhysX slots. Exactly
  `candidateCapacity` source hits are representable; filling the extra slot proves source
  overflow. Source overflow throws because PhysX may have omitted a nearer candidate before
  ordering. No prefix is returned in that case.
- Missing/zero IDs, duplicate IDs, multiple colliders on one authored GameObject, invalid
  classes, and invalid dynamic entity IDs abort registry construction. An unknown collider
  encountered later throws a named `SimWorldQueryException`; it is never converted to a
  reserved/sentinel `StableColliderId`, and the caller's result array is cleared before work.
- The registry uses Unity object references only for local lookup. They never participate in
  sorting or serialization. No Unity instance ID appears in the proposal.
- Collider visibility is explicit at adapter construction. Predictors pass
  `SimColliderClassMask.PredictorDefault`; authority passes `ServerAll`. A server-only hit is
  still resolved first (so unknown identity fails) and is then excluded on predictors.
- `GroundProbe.Normal` remains the spatial gameplay normal. `VisualNormal` remains recursive,
  presentation-only state and is not captured, ordered, or fed back into motor physics.

Output overflow is a reported, usable closest prefix. Registry invalidity, unknown hits,
invalid PhysX distances, and source candidate overflow are hard failures with no usable
prefix. Those two classes must not share one generic “overflow” flag.

## File placement and integration order

1. Apply `SimulationCapabilities.c2.patch.proposed` and
   `SimulationPrimitives.c2.patch.proposed` in `Tarsiege.Simulation`.
2. Add `SimQueryOrdering.cs.proposed` as `Assets/Scripts/Simulation/SimQueryOrdering.cs`.
3. Apply `FailClosedSimCapabilities.c2.patch.proposed`.
4. Add `SimQueryMetrics.cs.proposed`, `SimColliderAuthoring.cs.proposed`,
   `SimColliderRegistry.cs.proposed`, and `UnityPhysicsWorldQuery.cs.proposed` under
   `Assets/Scripts/SimulationUnity/`.
5. Replace `GroundProbe.cs` with `GroundProbe.cs.proposed`, then apply
   `PlayerMotor.c2.patch.proposed`. The postcondition is no `Physics.*` occurrence in either
   file.
6. Apply `SimulationHostBootstrap.c2.patch.proposed`. The registry build and all probe
   bindings must complete before the host's first tick.
7. Author exactly one `SimColliderAuthoring` on exactly one GameObject per collider for every
   layer in the explicit simulation query mask, and pass the role's explicit collider-class
   mask when binding the session. IDs are externally assigned content IDs;
   do not derive them from hierarchy paths, names, GUIDs, YAML, or instance IDs. Update the
   canonical map/collider revision whenever this table changes.
8. Copy `SimQueryOrderingTests.cs.proposed`, `SimColliderRegistryTests.cs.proposed`, and
   `UnityPhysicsWorldQueryTests.cs.proposed` to new EditMode test files. Copy
   `WorldQuerySharedSceneTests.cs.proposed` to a new PlayMode test file.

`C1UnavailableWorldQuery` intentionally continues throwing until step 6. Do not add an
empty-world fallback to keep legacy fixtures alive; fixtures must inject an explicit test
world or bind the real adapter.

## Required validation after integration

```bash
Tools/boundary/boundary check
Tools/check-simulation-boundary.sh
rg -n 'Physics\.' Assets/Scripts/Runtime/Movement/GroundProbe.cs \
  Assets/Scripts/Runtime/Movement/PlayerMotor.cs
rg -n 'GetInstanceID' Assets/Scripts/SimulationUnity
```

Then, in the Editor connected to this exact checkout, wait for compilation, require a clean
allowlisted console, run EditMode filters `SimQueryOrderingTests`,
`SimColliderRegistryTests`, and `UnityPhysicsWorldQueryTests`, and run the PlayMode filter
`WorldQuerySharedSceneTests`. The existing fixed-step, attachment, and motor parity suites
must also remain green. No test result is claimed by this proposal directory.

### Proposal-only verification performed

On 2026-08-01, the six production `*.cs.proposed` sources and four test
`*.cs.proposed` sources were compiled with Unity's bundled Roslyn C# 9 compiler against
the Unity 6000.5.3f1 managed reference set. A temporary contract stub mirrored the two
documented C1 patches. Both compilations completed with zero diagnostics. This is a static
shape check, not an Asset import, Unity Console, EditMode, PlayMode, or patch-application
claim.

## Exact residual risks

1. Unity 6000.5 documents the non-alloc sphere-cast signature and count, but not parity of
   initial-overlap behavior with the current single-hit `Physics.SphereCast`. The adapter
   does not silently discard distance-zero hits. A real `MotorTraceIsIdenticalThroughTheAdapter`
   golden-course test is still required before landing; if initial overlaps differ, the fix
   needs an explicit, tested query policy rather than an undocumented `distance == 0` skip.
2. The default candidate capacity of 256 is a bounded engineering choice, not proof that a
   400 m dive cast can never exceed it. Saturation is safe (hard failure) but can abort a
   match; scene measurement must set and gate a justified capacity.
3. `BuildFromLoadedObjects` seals the loaded-scene set. Late-spawned query-visible dynamic
   colliders require lifecycle-owned deterministic registration before C4 enables them.
4. Stable IDs and the quantum only protect ordering/content agreement. PhysX itself is not
   cross-process bit-identical (§C10); contract 2 remains bounded divergence, not equality.
5. The supplied Unity MCP Editor is connected to `/Users/koshy/Tarsiege-URP`, not this
   `/Users/koshy/.codex/worktrees/6141/Tarsiege-URP` snapshot. Its console/tests cannot be
   evidence for these files. Static compilation can catch C# shape errors, but only an Editor
   opened on this exact worktree can validate import, scenes, authoring coverage, physics
   behavior, and PlayMode results.
