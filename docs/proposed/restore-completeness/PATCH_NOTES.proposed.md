# Anchored patch notes — restore completeness (G6 and neighbours)

Every hunk below targets a file this correction **does not own** under
[`MULTIPLAYER_C_EXECUTION_MAP.md`](../../MULTIPLAYER_C_EXECUTION_MAP.md) §1.3. They are written
as review-ready hunks rather than applied, and each names its owning bundle. The three new
files (`GroundProbeState.cs`, `GroundProbeStateAdapter.cs`, `AvatarStateAdapterSet.cs`) have no
existing owner and ship whole in the `.cs.proposed` candidates beside this note.

Anchors are quoted verbatim from the working tree at commit `32b2318`. Line numbers are
navigation aids only — match on the quoted text.

---

## Ownership conflict, stated before anything is changed

§0.3 assigns **G6 to C3** ("the sharpest concrete finding for C3"). §1.3 assigns the file the
fix lives in — `Runtime/Movement/GroundProbe.cs` — to **C2**, and `Runtime/Movement/PlayerMotor.cs`
to **C1 then C2**, with "**No third bundle touches this file.**"

So the G6 fix spans three ownerships:

| Change | File | Owner per §1.3 |
|---|---|---|
| `[SimField]` classification + capture/restore methods | `GroundProbe.cs` | **C2** (§1.3 already says "`_smoothedNormal` classification lands here as part of the G6 fix, coordinated with C3's adapter") |
| Stop the motor resetting the probe on restore | `PlayerMotor.cs` | **C1 or C2** |
| State record, codec, adapter, adapter set, tests | new files | **C3** |

§1.3's own wording ("coordinated with C3's adapter") anticipates this, but the coordination is
not schedulable as written: C3 is in wave 1 alongside C2, and C3's contract-1 proof cannot pass
until C2's hunk lands. **Either C2 takes hunks 1–3 as a wave-1 prerequisite for C3, or the
GroundProbe hunks move to C3 and §1.3's file table is amended.** Pick one in the C3 PR; do not
let a wave-1 agent discover it at merge time.

---

## `Assets/Scripts/Runtime/Movement/GroundProbe.cs` — owner C2

### Hunk 1 — usings (file head, line 1)

The file has exactly one using today.

```diff
-using UnityEngine;
+using System;
+using UnityEngine;
+using Tarsiege.Simulation;
```

`Tarsiege.Runtime` already references `Tarsiege.Simulation` (`Tarsiege.Runtime.asmdef`), so this
adds no assembly edge. `System` is for `ArgumentException` in hunk 4.

### Hunk 2 — classify the tuning fields (anchor: `public float probeDistance = 0.55f;`, ~line 21)

```diff
-        public float probeDistance = 0.55f;
+        [SimField(SimFieldClass.SimConfig)] public float probeDistance = 0.55f;

         [Tooltip("Presentation-only slerp rate for VisualNormal. Physics reads Normal.")]
-        public float normalSmoothing = 12f;
+        [SimField(SimFieldClass.SimConfig)] public float normalSmoothing = 12f;

         [Tooltip("Horizontal spread of the normal samples, in metres. Around capsule " +
                  "radius: wider averages out terrain seams, narrower tracks tight terrain.")]
-        public float normalSampleRadius = 0.7f;
+        [SimField(SimFieldClass.SimConfig)] public float normalSampleRadius = 0.7f;
```

`normalSmoothing` becomes content-hash-relevant **only if** `_smoothedNormal` is `SimState` —
see README §5. `probeDistance` and `normalSampleRadius` are gameplay-relevant either way and
belong in the §C8 manifest regardless; that is C6's inventory, not this hunk's.

`static readonly Vector2[] SampleOffsets` is **not** touched. It is a static, so it is outside
the instance sweep, and it is listed by exact string in
`Assets/Tests/EditMode/StaticResetTests.cs:179` (`"GroundProbe.SampleOffsets"`). Renaming it or
adding a sibling static breaks that audit.

### Hunk 3 — classify the instance state (anchor: `CharacterController _controller;`, ~line 40)

```diff
-        CharacterController _controller;
-        Vector3 _smoothedNormal = Vector3.up;
-        Vector3 _normal = Vector3.up;
+        [SimField(SimFieldClass.DerivedCache)] CharacterController _controller;
+
+        // THE G6 FIELD. Temporally recursive (see Probe below): tick N's value is a function
+        // of tick N-1's, so it is not recomputable from any other captured state and cannot be
+        // DerivedCache. Captured by GroundProbeStateAdapter (ComponentTypeId 2).
+        [SimField(SimFieldClass.SimState)] Vector3 _smoothedNormal = Vector3.up;
+
+        // Rewritten unconditionally by Probe() before any consumer reads it, so it is genuinely
+        // derived — proved by RestoreCompletenessReplayTests.Probe_RewritesEveryDerivedOutput,
+        // not asserted here.
+        [SimField(SimFieldClass.DerivedCache)] Vector3 _normal = Vector3.up;

-        public bool Grounded { get; private set; }
+        [field: SimField(SimFieldClass.DerivedCache)]
+        public bool Grounded { get; private set; }
```

and, further down the same block:

```diff
-        public float GroundAngle { get; private set; }
-        public Collider GroundCollider { get; private set; }
+        [field: SimField(SimFieldClass.DerivedCache)]
+        public float GroundAngle { get; private set; }
+
+        // DerivedCache and additionally UNCAPTURABLE: a Collider reference is a process-local
+        // identity. §C6 requires "stable entity/collider role ID" and §C8 says identity is
+        // never a path or a name, so if this ever needs to survive a restore it needs a
+        // StableColliderId from C2's SimColliderRegistry — not this field.
+        [field: SimField(SimFieldClass.DerivedCache)]
+        public Collider GroundCollider { get; private set; }
```

**`[field:]`, not `[SimField]` directly.** `SimFieldAttribute` is `AttributeTargets.Field`
(`SimulationState.cs:15`), so it cannot sit on a property. The `field:` target puts it on the
compiler-generated `<Name>k__BackingField`, which is what the classification sweep reflects
over. Without the prefix the file does not compile; with `[SimField]` on the property it would
not compile either. This is the single most likely way this hunk gets applied wrongly.

### Hunk 4 — capture and restore (anchor: `/// <summary>Snap both normals instantly (used on spawn/teleport).</summary>`, ~line 115)

Insert immediately **above** that summary, so `ResetNormal` stays adjacent to the field block it
resets:

```csharp
        /// <summary>
        /// §C10 contract-1 capture. The smoothed normal is the only value this component owns
        /// that a restore cannot reconstruct; everything else is rewritten by the next
        /// <see cref="Probe"/>.
        /// </summary>
        public GroundProbeState CaptureSimulationState() =>
            new GroundProbeState
            {
                SmoothedNormal = new SimVec3(
                    _smoothedNormal.x, _smoothedNormal.y, _smoothedNormal.z)
            };

        /// <summary>
        /// Restore the recursive normal. Deliberately does NOT touch <see cref="Normal"/>,
        /// <see cref="Grounded"/>, <see cref="GroundAngle"/> or <see cref="GroundCollider"/>:
        /// they are DerivedCache and <see cref="Probe"/> rewrites all four before any consumer
        /// reads them. Writing them here would be inventing state, and it would hide the day
        /// that invariant stops holding.
        /// </summary>
        public void RestoreSimulationState(in GroundProbeState state)
        {
            StateValidationResult validation = state.Validate();
            if (!validation.IsValid)
                throw new ArgumentException(
                    $"Invalid ground probe state: {validation.Code}", nameof(state));

            _smoothedNormal = new Vector3(
                state.SmoothedNormal.X, state.SmoothedNormal.Y, state.SmoothedNormal.Z);
        }
```

This mirrors `PlayerMotor.CaptureSimulationState` / `RestoreSimulationState`
(`PlayerMotor.cs:269-336`) including the validate-then-throw shape, which
`PlayerMotorStateAdapter` already depends on.

### Hunk 5 — `ResetNormal` gets the one sentence that keeps it out of restore (anchor: `/// <summary>Snap both normals instantly (used on spawn/teleport).</summary>`)

```diff
-        /// <summary>Snap both normals instantly (used on spawn/teleport).</summary>
+        /// <summary>
+        /// Snap both normals instantly. Spawn and teleport ONLY — those are genuine
+        /// discontinuities with no history to preserve. A state restore must call
+        /// <see cref="RestoreSimulationState"/> instead: resetting to Vector3.up there
+        /// discards the captured value and is G6.
+        /// </summary>
         public void ResetNormal()
```

---

## `Assets/Scripts/Runtime/Movement/PlayerMotor.cs` — owner C1 (or C2)

### Hunk 6 — the one-line G6 fix (anchor: the tail of `RestoreSimulationState`, line 329-336)

```diff
             _accumulator = 0d;
             _simInitialized = true;
             _discardDeltaThroughFrame = -1;
             _appliedStepOffset = float.NaN;
             _walkableCos = -2f;
             _collisionNormalCount = 0;
-            if (_probe != null) _probe.ResetNormal();
+            // The probe owns its own adapter (ComponentTypeId 2) and its own recursive state.
+            // Resetting it from here forced _smoothedNormal to Vector3.up on every restore,
+            // discarding a value no other field can reconstruct — G6.
+            //
+            // Do not "fix" this by keeping the call and letting the probe's adapter overwrite
+            // it afterwards. That happens to work only because ComposedStateAdapterRegistry
+            // restores in ascending ComponentTypeId order (SimulationState.cs:152, :200) and
+            // the probe is 2, so a renumbering would silently reintroduce the bug. It also
+            // makes the omission SYMMETRIC — both the reference run and the replay would reset
+            // to Vector3.up, which is exactly the shape of failure the replay test is built to
+            // detect, so the test would go quiet at the same moment the bug returned.
         }
```

`Teleport` (`PlayerMotor.cs:258`) keeps its `_probe.ResetNormal()` untouched. Teleport is a
discontinuity; restore is a continuation. That is the whole distinction.

### Hunk 7 — not proposed here, but required before the aggregate is trusted

`CaptureSimulationState` reads `_simInitialized ? _simPosition : transform.position`
(`PlayerMotor.cs:271-272`), and `_simPosition` is maintained **only** by `Update`
(`PlayerMotor.cs:404, :410, :422`) — never by `Tick`. A host that drives `Tick` directly, which
is what §C1's `SimulationHost` does and what every existing PlayMode motor test already does,
captures a position frozen at the last `Teleport`/`Restore` while the body keeps moving.

This is README finding **R6**. It is C1's to fix (§1.3: C1 owns "the drive-mode entry points
(`Update`, `Tick` signature, accumulator)"), the fix is to move the `_prevSimPosition` /
`_simPosition` bookkeeping into `Tick` and leave `Update` owning only render interpolation, and
`RestoreCompletenessReplayTests.TickOnce` carries a labelled reflection shim in the meantime.
**No hunk is proposed** because designing that move is a drive-mode change, not a restore fix,
and getting it wrong changes what every existing motor test measures.

---

## Application order

1. Hunks 1–5 (`GroundProbe.cs`, C2).
2. Hunk 6 (`PlayerMotor.cs`, C1/C2).
3. The three new `.cs.proposed` files (C3), stripped of the `.proposed` suffix, with `.meta`
   files generated by the Editor on import.
4. The two test files.

Applying 3 before 1 does not compile — the adapter calls
`GroundProbe.CaptureSimulationState`. Applying 1–3 without 6 compiles and leaves
`RestoreCompletenessReplayTests.RestoreThenReplay_ReproducesBothChannels` failing on A1, which
is the correct signal, not a broken build.
