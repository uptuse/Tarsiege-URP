# Project Jetpack — Pole Motion, Ribbons, Detail, Skiing

> **Status:** historical mechanical-jetpack exploration. This document is not the
> product or implementation authority for player movement ribbons. Use
> `docs/LET_GRAVITY_WAIT_WAKE_IMPLEMENTATION_PLAYBOOK.md` for the approved Wake system.
> Pole articulation, actuators, socket travel, backpack remodeling, outriggers, and
> wingtip vortices remain unapproved unless separately directed by the owner.

## Context

The four-pole "X-jet" pack (`Jetpack_X`) is well-built structurally — bone-mounted to the chest,
tier-aware, team-tinted, test-covered — but it reads as *static* and *indie* rather than alive and
AAA. Four root causes, each of which this plan addresses:

1. **Poles are driven by `moveInput` (WASD), not by motion.**
   [`JetpackVisualController.cs:306`](Assets/Scripts/Runtime/Movement/JetpackVisualController.cs:306)
   builds the exhaust vector from the input stick. Input is *intent*, not movement, and it has only
   nine states — hold W and the pose is mathematically constant. There is no "micromovement mix in
   between" available to the system because the system cannot see micromovement.
2. **First-order damping only.** `Quaternion.Slerp(current, target, ExpDamp(...))` cannot overshoot,
   so there is no follow-through, settle, or flourish.
3. **`TrailRenderer` physically cannot deliver the ribbon brief.** It bakes vertices at emission and
   never touches them again — no post-emission swirls, and an existing ribbon can never be recolored,
   so "faster = more rainbow" would only affect newly-emitted segments.
4. **Triangle budget is spent in the wrong place.** Each pod uses Unity primitive spheres/capsules
   (~768 tris each) for bearings, axle caps, glow and accent — roughly 3.8k tris per pod in blobs —
   while the lofted vane that actually defines the silhouette is ~120 tris. Every lofted surface is
   also fully smooth ([`MeshBuilder.cs:39`](Assets/Scripts/Editor/Build/MeshBuilder.cs:39) calls bare
   `RecalculateNormals()`), so there are no hard edges and therefore no specular highlight lines.

**Locked design decisions** (from the user):
- Rainbow saturates at `ArmorDefinition.absoluteSpeedCap` (120 / 110 / 100 m/s by tier). Tier-relative,
  so Light armor is visibly the flashiest. There is no literal "200" in the project; do not invent one.
- **Elastic X**: the X is a strong attractor, not a cage. Remove the hard 18° clamp; replace with a
  soft-knee compression + spring pull-back so large excursions are possible but visibly resisted.
- **Custom `RibbonTrail`** replaces `TrailRenderer` on the jetpack. Single-threaded C# is the target;
  structure the hot loop so a Burst job can be dropped in later without an API change.
- **All four skiing directions** are in scope: ground-effect coupling, swept-delta reconfigure,
  terrain-hugging ribbons, outriggers + landing absorb.

**Structural constraint for the implementer:** the rig is *forge-baked*, not runtime-spawned. Geometry
and hierarchy changes mean editing `PrefabForge` and re-running the forge — hand-editing
`Player.prefab` gets overwritten. `JetpackVisualTests` locks the current structure hard and must be
updated in lockstep (see "Tests" below).

---

## Phase 0 — Foundations

### 0.1 Fix the live NRE
[`JetpackVisualController.cs:318`](Assets/Scripts/Runtime/Movement/JetpackVisualController.cs:318)
dereferences `jetpackRoot` in the airbrake branch with no null guard, while every other path in the
class guards it. Diving with an unassigned root throws every frame. Guard it.

### 0.2 `MathsUtil.SpringDamp` — second-order springs
Add to [`Assets/Scripts/Runtime/Core/MathsUtil.cs`](Assets/Scripts/Runtime/Core/MathsUtil.cs) next to
the existing `ExpDamp` (line 62). Semi-implicit Euler, stable at large `dt`:

```csharp
// omega = 2*PI*frequency; zeta = damping ratio (0.6 = graceful overshoot, 1 = critical)
public static float SpringDamp(float current, float target, ref float velocity,
                               float frequency, float zeta, float dt)
public static Vector3 SpringDamp(Vector3 current, Vector3 target, ref Vector3 velocity, ...)
public static Quaternion SpringDamp(Quaternion current, Quaternion target,
                                    ref Vector3 angularVelocity, ...)  // via axis-angle delta
```

Clamp `dt` to `1/30` internally so a hitch cannot explode the spring. **`zeta < 1` is the point** —
overshoot is where the elegance lives. Default the pole layer to `zeta ≈ 0.55–0.65`.

### 0.3 `JetpackMotionState` — one signal bus, sampled once per frame
New file: `Assets/Scripts/Runtime/Movement/JetpackMotionState.cs`.

A struct + a sampler that reads `PlayerMotor` once and derives everything the visuals need. This keeps
visual state out of `PlayerMotor` per the simulation boundary in `docs/MULTIPLAYER_DESIGN.md` §C1,
and gives ribbons, poles, actuators, and future audio a single source.

Fields to compute (all in `jetpackRoot` local space unless noted):
- `localVelocity`, `localAccel` (finite-differenced `motor.Velocity`, low-pass filtered ~25 Hz to kill
  CharacterController step noise), `jerk`
- `speed01 = clamp01(motor.Speed / armor.absoluteSpeedCap)` — **this is the rainbow driver**
- `carve` — signed lateral load; use filtered `localAccel.x`
- `verticalLoad` — filtered `localAccel.y`
- `posture` enum + `postureBlend` (see 1.1)
- `nozzleGroundProx[4]` — filled by Phase 4.1
- `landingImpulse` — one-shot on the `Grounded` rising edge, `(1 - motor.LastLandingQuality)`

Filtering matters: raw `Δvelocity/Δt` off a `CharacterController` is spiky. One-pole low-pass, and
expose the cutoff as a serialized field so it's tunable in play mode.

---

## Phase 1 — Cat 1: Layered pole solver

### 1.1 `JetpackPostureSet` ScriptableObject
New file: `Assets/Scripts/Runtime/Presentation/JetpackPostureSet.cs`, asset forged to
`Assets/Resources/Data/Presentation/JetpackPostures.asset` (follow the `ArtDirection.asset` pattern in
[`AssetForge.cs`](Assets/Scripts/Editor/Build/AssetForge.cs)).

Replaces the hardcoded `flightAngles = { -135f, 135f, -45f, 45f }` float array at
[`JetpackVisualController.cs:145`](Assets/Scripts/Runtime/Movement/JetpackVisualController.cs:145).

Per posture × per pod (4): `Quaternion restRotation`, `Vector3 socketOffset`, `float springFrequency`,
`float springZeta`, `float authorityScale` (how much counter-vectoring this posture permits).

Five postures:

| Posture | Read | Trigger |
|---|---|---|
| `Stowed` | Folded flat against the back, nozzles inboard, minimal silhouette | `!Jetting && !Diving && !Skiing` |
| `Armed` | The X — but *hunting*: slow counter-rotating drift, never quite settling | `Jetting`, low thrust load |
| `Thrust` | Full counter-vectoring authority | `Jetting`, high load |
| `Ski` | Swept delta, back and outboard (Phase 4.2) | `Skiing` |
| `Airbrake` | Existing dive pose, folded in as data | `Diving && !Jetting` |

### 1.2 `JetpackPoleSolver`
New file: `Assets/Scripts/Runtime/Movement/JetpackPoleSolver.cs`. Keeps
`JetpackVisualController` from becoming 1200 lines; the controller owns wiring, team color, and armor
fit, the solver owns per-frame pose.

Pole rotation is a **composition of independent layers**, not one blended target:

```
final = Posture ⊕ CounterVector ⊕ Sweep ⊕ Idle   →  spring toward it (follow-through)
```

- **Posture** — slerp between `PostureSet` entries on the posture blend. Deploy/stow is **staggered**:
  lower pair leads, upper pair lags 60–80 ms, with a small terminal snap-lock (a short high-frequency,
  low-zeta spring burst on arrival). All four unfolding simultaneously reads as a toggle; staggered
  reads as mechanism.
- **CounterVector** — *this is the core fix*. Desired exhaust direction = `-normalize(localAccel +
  gravityCompensation)`. Move up → net accel up → exhaust swings down. Carve → lateral accel → poles
  fan. Physically motivated, and micromovement falls out for free because acceleration in this game is
  genuinely noisy (terrain, drag, carve). **Delete the `moveInput` path entirely.**
- **Sweep** — from `localVelocity`: at high speed poles trail backward like hair in wind, independent
  of thrust. Speed reads in the silhouette even when coasting.
- **Idle** — low-amplitude 3D noise per pole with a **per-pole phase offset**. This is what makes the
  pack breathe when stowed and hunt when Armed. Never zero, in any posture.
- **Spring** — `MathsUtil.SpringDamp` with `zeta ≈ 0.6`.

**Per-pole desync is the single biggest beauty lever and it is nearly free.** Give each pole a
deterministic ±12% jitter on spring frequency, ±8% on zeta, and a distinct noise phase (derive from
pod index, not `Random`, so it's stable across sessions). Four poles *fanning* into place instead of
snapping in unison is the whole difference.

### 1.3 Elastic X
Replace the hard clamp at
[`JetpackVisualController.cs:348-349`](Assets/Scripts/Runtime/Movement/JetpackVisualController.cs:348)
with a soft-knee compression on the excursion angle from the posture rest pose:

```
softKnee = 35°, hardMax = 85°
if (angle > softKnee)
    angle = softKnee + (hardMax - softKnee) * tanh((angle - softKnee) / (hardMax - softKnee))
```

Easy motion up to the knee, increasingly resistant beyond, never exceeds `hardMax`. Combined with the
spring this reads as the X stretching under load and snapping back — which is exactly the brief.

### 1.4 Socket travel, twist, and landing absorb
Currently sockets never translate; only rotation is used, so half the expressive vocabulary is idle.

- **Travel**: each pod slides ±2–3 cm along its local `-Y` rail, spring-driven from `verticalLoad`.
  Under hard thrust they push out; on landing they compress.
- **Twist**: slow counter-rotating roll about each pole's own axis (opposite signs on the diagonal
  pairs), amplitude scaled by `speed01`. Catches specular and reads alive for ~free.
- **Landing absorb**: on the `Grounded` rising edge, inject `landingImpulse` directly into the socket
  spring's *velocity*. It compresses and springs back naturally. ~5 lines, and it uses
  `motor.LastLandingQuality`, which is already computed at
  [`PlayerMotor.cs:234-265`](Assets/Scripts/Runtime/Movement/PlayerMotor.cs:234) and currently read by
  no visual at all.

---

## Phase 2 — Cat 2: Custom ribbon system

### 2.1 `RibbonTrail`
New file: `Assets/Scripts/Runtime/Presentation/RibbonTrail.cs`. Ring buffer of points + a mesh rebuilt
each `LateUpdate`. This replaces the eight `TrailRenderer`s under `Jetpack_X`.

**Point struct:** `worldPos`, `birthTime`, `emitVelocity`, `groundY` (Phase 4.3), `seed`.

**Emission** — append at the nozzle tip when `distance(last, current) > minVertexDistance` (0.03 m) or
`time - lastEmit > maxInterval` (so hovering still lays ribbon). Lifetime **5.0 s** (up from the
current 4.2 s smoke / 0.48 s heat).

**Advection — this is what `TrailRenderer` cannot do.** Every frame, every live point moves:
- **Curl noise**: drift through a divergence-free 3D noise field. This is what produces *real* swirls —
  turbulence, not sine waves. Amplitude scales with normalized age, so the tail churns while the head
  stays crisp.
- **Traveling wave**: sine along the ribbon binormal whose phase propagates down the length, so the
  whip visibly runs nozzle → tail. Amplitude also age-weighted.
- **Buoyancy + drag**: slight rise, exponential velocity decay.

Add `Assets/Scripts/Runtime/Core/NoiseUtil.cs` — 3D value noise + analytic curl (curl of a potential
field built from three offset noise samples). `Mathf.PerlinNoise` is 2D-only and will not do.
Deterministic, no `UnityEngine.Random`.

**Mesh build** — parallel-transported frame along the point list plus an age-increasing roll, so the
ribbon **twists** and has a real normal. Do *not* use a flat camera-facing strip; the twist with a
normal is the difference between "streak" and "ribbon". Width from a curve over normalized age.

**Coincident core + envelope.** You already have two trails per nozzle. Rebuild both off **one shared
point buffer**: `heat` becomes a thin blazing additive core, `smoke` a wide soft alpha envelope,
perfectly registered. Enormous readability win at near-zero extra cost — one buffer, two meshes.

**Implementation notes that will bite otherwise:**
- Points are **world space**; build the mesh relative to `transform.position` so vertex coords stay
  small (≤ ~600 m at cap over 5 s — fine for float).
- **Set `mesh.bounds` manually.** A ribbon extends far beyond its transform and will be culled wrong
  otherwise.
- `mesh.MarkDynamic()`; re-upload triangles only when the point count changes.
- Keep the per-point update in a flat `struct[]` with no allocations and no `Transform` access inside
  the loop, so it converts to a Burst `IJobParallelFor` later without an API change.
- Budget: 4 ribbons × ~300 points × 2 layers ≈ 4.8k verts per player. Trivial solo; gate by distance
  LOD for 16-player MP.

### 2.2 Rainbow — spectral dispersion, not a hue cycle
Do **not** HSV-rotate the whole ribbon; that reads as a flag. Per-vertex color, recomputed every frame
(only possible because the ribbon is ours):

```
rainbow01 = smoothstep(rainbowStart, 1.0, speed01)     // rainbowStart ≈ 0.45
hue       = teamHue + arcLength01 * dispersion * rainbow01
```

At low speed dispersion is zero and the ribbon is solid team color. As speed climbs it smears through
the spectrum **along its length**, and the smear travels. Add an opposing hue shift on the ribbon's
inner vs outer edge so it reads as iridescent oil-slick rather than Skittles. Full saturation at
`speed01 == 1`, i.e. at `absoluteSpeedCap`.

### 2.3 Shader + bloom
New `Assets/Shaders/VFX/TarsiegeRibbon.shader`, modeled on the existing
[`TarsiegeTeamParticle.shader`](Assets/Shaders/VFX/TarsiegeTeamParticle.shader) (which already
multiplies vertex color — the mechanism the rainbow rides on). Add: `_EmissionBoost` (HDR), a
normal-based wrap/rim term so the twist self-shades, and soft-particle depth fade.

Bloom must be raised or none of this glows.
[`Assets/Settings/TarsiegeVolumeProfile.asset`](Assets/Settings/TarsiegeVolumeProfile.asset) is
currently `threshold 1.2, intensity 0.22, highQualityFiltering 0`. Take intensity to ~0.45 and enable
high-quality filtering; keep the threshold, and drive the ribbon core emission to 2–8 HDR so it clears
it. Verify no other emissive in the game blows out — check the muzzle flashes and base force fields.

### 2.4 Unify the team palette
[`JetpackVisualController.cs:430-441`](Assets/Scripts/Runtime/Movement/JetpackVisualController.cs:430)
hardcodes its own Alpha/Beta colors, bypassing both `TeamUtil`
([`Team.cs`](Assets/Scripts/Runtime/Core/Team.cs)) and `ArtDirection.asset`. Route the ribbon base hue
through `ArtDirectionProfile.TeamAccent` with `TeamUtil` as fallback, matching
[`ArmorVisualController.ApplyTeamPaint`](Assets/Scripts/Runtime/Movement/ArmorVisualController.cs).
Otherwise the art-direction asset silently lies about the most visible effect in the game.

---

## Phase 3 — Cat 3: Detail pass

The budget is already AAA-sized (~18k tris per pack). It is spent in the wrong place. Rebalance to
~6–8k tris, moved onto the silhouette.

### 3.1 Hard/soft normals in `MeshBuilder` — the highest-value change
[`MeshBuilder.Build()`](Assets/Scripts/Editor/Build/MeshBuilder.cs:31) calls bare
`RecalculateNormals()`, and `Loft` shares one vertex ring per station, so **everything lofted is fully
smooth with no hard edges anywhere**. Chamfers will not read until this is fixed.

Add `Build(string name, float smoothingAngleDeg = 180f)` — weld by position, group each vertex's
incident faces by normal angle, split where the angle exceeds the threshold. ~80 lines, standard
algorithm. The default preserves current behavior, so **every existing forge call site is unaffected**.
Use ~35° for jetpack parts. This pays off across `MeshForge`, `ArchitectureForge`, and `SkyForge` too.

### 3.2 Chamfer every hard edge
A 2 mm rolled edge catches a specular highlight *line*, and that line is what the eye reads as
"expensive machined part." Add `MeshBuilder.LoftRolledEnds(...)` — inserts two extra stations at each
end, inset by the chamfer and scaled down proportionally. Apply to the vane housing, fairings, nozzle
collar, and every replacement lathed part.

### 3.3 Kill the primitive spheres and capsules
In [`PrefabForge.BuildJetpackPodModel`](Assets/Scripts/Editor/Build/PrefabForge.cs:722), replace:
`GimbalBearing`, `GimbalCapL/R`, `NozzleGlow` (spheres, ~768 tris each) and `JetAccent` (capsule).
Add `MeshBuilder.Hemisphere(...)` / `MeshBuilder.Capsule(...)` via `Lathe` — a 12-sided lathed
hemisphere is ~60 tris and looks *better* because the profile is controlled. Frees ~14k tris.

### 3.4 Actuator rods — the best idea in this category
Two thin pistons per pole, base → pole, that visibly extend and rotate as the pole gimbals. It converts
the motion from *magical* to *mechanical*, and it solves Cat 1 and Cat 3 with the same part.

- Forge: `<Tier>ActuatorAnchor{A,B}` under the tier base, `<Tier>ActuatorAttach{A,B}` under each pivot,
  plus barrel + piston meshes (lathed, chamfered).
- Runtime: ~40 lines in the solver — `barrel.rotation = LookRotation(attach.position - anchor.position)`,
  `piston.localScale.z = distance`, piston slides inside the barrel. No new animation data.

### 3.5 Remaining geometry
- **Vane spine 4 → 8 stations** with an easing profile so the taper reads as a curve, not a chamfered
  stick. (Currently 4 stations, [`PrefabForge.cs:818-832`](Assets/Scripts/Editor/Build/PrefabForge.cs:818).)
- **Real nozzle bell** — reuse [`MeshForge.VehicleJetNozzle()`](Assets/Scripts/Editor/Build/MeshForge.cs:1038)
  (lathed bell + torus lip + `RadialVanes()` at line 487 + hex bolt ring). Add a **dark interior
  cavity** so the glow reads as coming from *inside* something.
- **Panel-line inset strips and cooling fins** on the vane housing. Cheap geometry, large perceived cost.
- **Flex conduit** (*optional / stretch*): braided `Tube` along a Bezier re-solved each frame between
  base and pole so it visibly flexes. 4 × ~8 spine × 6 sides — cheap, but it is runtime mesh gen; defer
  if Phase 3 is running long.

---

## Phase 4 — Cat 4: Skiing

### 4.1 Ground-effect coupling (do this first — highest beauty per line)
Raycast down from each nozzle, `maxDistance 4 m`, terrain layer mask, 4 rays/frame. Fill
`JetpackMotionState.nozzleGroundProx[i] = 1 - clamp01(dist / 4)`.

Drives:
- Nozzle glow emission multiplier (via the existing `MaterialPropertyBlock` path)
- A ground-wash particle burst rate per nozzle
- The ribbon ground-attraction term (4.3)

When you carve, the inboard pole drops closer and glows harder — **the pack visually narrates your
turn**, asymmetrically, for free.

### 4.2 Swept-delta reconfigure
The `Ski` posture from 1.1, entered as a sequenced 0.5 s mechanical transform (the socket travel from
1.4 is what makes it possible):

1. Poles **retract** into their sockets (`socketOffset` → −0.04, 0.18 s)
2. Rotate to swept-back / outboard angles (0.25 s, staggered per pole)
3. **Re-extend** (+0.03, 0.12 s) with a snap-lock

Reads as a diving falcon. Trigger on `motor.Skiing`; note `Skiing` and `Jetting` can be simultaneously
true (the HUD renders `SKI+JET`), so the posture selector needs an explicit priority order — recommend
`Airbrake > Ski > Thrust > Armed > Stowed`.

### 4.3 Terrain-hugging ribbons
Only possible because the ribbon system is ours. At emission, raycast down from the nozzle and store
`groundY` on the point. During advection:

```
if (p.worldPos.y - p.groundY < hugHeight)  { damp vertical velocity; boost horizontal curl }
```

Ribbons pool and roll along the snow behind you instead of floating. At 90 m/s down a slope this is the
money shot of the game. Cost: 1 raycast per emitted point (~60/s per ribbon, ~240/s per player) — fine
solo; gate by distance for MP.

### 4.4 Outriggers + landing absorb
- **Outriggers**: during a carve the outboard poles extend and cant like a speed-skater's trailing arm,
  and the whole `jetpackRoot` rolls into the turn (`roll = -carve * maxRoll`, spring-damped). Reads as
  the pack *helping* you. Use `JetpackMotionState.carve`.
- **Landing absorb**: already specified in 1.4 — it just becomes far more visible while skiing.

### 4.5 Wingtip vortices (*optional / stretch*)
At high ski speed, small spiral vortices shed off each pole tip — a second, much shorter `RibbonTrail`
with a strong helical bias. Real aerodynamic reference; sells velocity harder than anything else here.
Cut first if the schedule tightens.

---

## Critical files

**New**
- `Assets/Scripts/Runtime/Movement/JetpackMotionState.cs`
- `Assets/Scripts/Runtime/Movement/JetpackPoleSolver.cs`
- `Assets/Scripts/Runtime/Presentation/JetpackPostureSet.cs`
- `Assets/Scripts/Runtime/Presentation/RibbonTrail.cs`
- `Assets/Scripts/Runtime/Core/NoiseUtil.cs`
- `Assets/Shaders/VFX/TarsiegeRibbon.shader`

**Modified**
- [`Assets/Scripts/Runtime/Core/MathsUtil.cs`](Assets/Scripts/Runtime/Core/MathsUtil.cs) — add `SpringDamp` beside `ExpDamp` (line 62)
- [`Assets/Scripts/Runtime/Movement/JetpackVisualController.cs`](Assets/Scripts/Runtime/Movement/JetpackVisualController.cs) — delete the `moveInput` path and the 18° clamp; delegate pose to the solver; drive `RibbonTrail` instead of `TrailRenderer`; route team color through `ArtDirectionProfile`
- [`Assets/Scripts/Editor/Build/MeshBuilder.cs`](Assets/Scripts/Editor/Build/MeshBuilder.cs) — smoothing-angle `Build`, `LoftRolledEnds`, `Hemisphere`
- [`Assets/Scripts/Editor/Build/PrefabForge.cs`](Assets/Scripts/Editor/Build/PrefabForge.cs) — `BuildJetpackVisuals` (608), `BuildJetpackPodModel` (722), `BuildVaneHousingMesh` (818), `BuildJetTrail` (913); add actuators, replace primitives, swap trails for ribbons
- [`Assets/Scripts/Editor/Build/AssetForge.cs`](Assets/Scripts/Editor/Build/AssetForge.cs) — forge `JetpackPostures.asset`
- [`Assets/Settings/TarsiegeVolumeProfile.asset`](Assets/Settings/TarsiegeVolumeProfile.asset) — bloom intensity + HQ filtering
- [`Assets/Tests/EditMode/JetpackVisualTests.cs`](Assets/Tests/EditMode/JetpackVisualTests.cs) — see below

**Reuse, don't rewrite**
- `MathsUtil.ExpDamp` / `Horizontal` — still correct for non-springy signals
- `MeshBuilder.Loft` / `SuperEllipsePoints` / `Lathe` / `Tube` / `Torus` / `Bezier`
- `MeshForge.VehicleJetNozzle()` (1038), `RadialVanes()` (487)
- `TeamUtil` + `ArtDirectionProfile` accessors; `ArmorVisualController.ApplyTeamPaint` as the pattern
- `PlayerMotor.LastLandingQuality`, `DiveRamp`, `Velocity`, `Speed`, `ArmorChanged`
- `VehicleJetRig` as the simpler sibling — keep its API shape in mind if the solver is ever shared

---

## Tests

`JetpackVisualTests` locks the current structure and **will fail** — update in lockstep:

| Test | Why it breaks | Action |
|---|---|---|
| `FlightPoseIsTrueXAndSocketsStayFixed` (113) | Socket travel (1.4) violates "sockets stay fixed" | Assert authored *rest* positions unchanged and travel bounded to ±0.035 |
| `PlayerHasFourPodIntegratedJetpack` (25) | `Assert.AreEqual(4, TrailRenderer.Length / 2)` — trails are gone | Assert 4 `RibbonTrail` components with 2 layers each |
| `DormantPodsUseSteepUpperPairAndVerticalLowerPair` (86) | `Stowed` becomes folded-flat, not the double-V | Rewrite against the `PostureSet` `Stowed` entry |
| `ClanPaintIsBlueRedAndWhiteOnPbrShells` (148) | Palette now flows from `ArtDirection.asset` | Keep the blue/red/white intent, source expected values from the profile |

New tests to add:
- `SpringDamp` converges to target, never NaNs at `dt = 1.0`, and overshoots when `zeta < 1`
- `JetpackPostureSet` asset loads with 5 postures × 4 pods, all rotations normalized
- `RibbonTrail` respects lifetime and buffer capacity; points expire in FIFO order; no GC alloc in steady state
- Rainbow amount is 0 at rest and 1 at `absoluteSpeedCap`, per tier
- Elastic-X soft knee never exceeds `hardMax` for any input excursion

---

## Verification

1. **Compile + tests** — `mcp__unityMCP__refresh_unity`, then `read_console` for errors, then
   `run_tests` (EditMode + PlayMode). `MovementTests` and `ArmorTierTests` must stay green; the
   jetpack visual work must not touch `PlayerMotor` simulation.
2. **Re-forge** — run the prefab forge (`Tarsiege/Forge Prefabs`) after every geometry change; confirm
   `Player.prefab` regenerates and tier models still activate correctly.
3. **Tri-count check** — verify the pack lands ~6–8k tris (down from ~18k) with the tris on silhouette.
   Use `manage_profiler` or inspect the generated `.asset` meshes.
4. **Play-mode visual passes** — enter play mode via `manage_editor` and capture each state:
   stowed idle, deploy stagger, sustained hover (poles must visibly hunt, *not* freeze), hard direction
   changes on all six axes, dive/airbrake, ski entry transform, high-speed carve, hard landing.
5. **Rainbow ramp** — confirm solid team color below `rainbowStart`, and full dispersion at
   `absoluteSpeedCap` on all three tiers. Check that Light armor is visibly flashiest.
6. **Existing capture tooling** — `SkiDivePreviewRecorder` (`Tarsiege/Render Jet Animation Previews`)
   for the ski/dive loop, and `ScreenshotTool` for stills. Note `ScreenshotTool.cs:513` force-stops
   jetpack particles and trails for clean stills — **it must be updated to also stop `RibbonTrail`**,
   or every screenshot will have ribbons streaked through it.
7. **Bloom sanity** — after raising bloom, re-check muzzle flashes, base force fields, and HUD for
   blowout.

---

## Sequencing note for the implementer

Phases 0 → 1 → 2 → 3 → 4 in order. Phase 4 genuinely depends on Phase 1 (socket travel) and Phase 2
(ribbon advection field) — do not start it early. Phases 1, 2, and 3 are independently shippable and
each is worth a visual review checkpoint before moving on.

Cut order if the schedule tightens: 4.5 (wingtip vortices) → 3.5 flex conduit → 3.5 panel lines →
4.4 outriggers. Do **not** cut 3.1 (hard/soft normals); every other Cat 3 item depends on it.
