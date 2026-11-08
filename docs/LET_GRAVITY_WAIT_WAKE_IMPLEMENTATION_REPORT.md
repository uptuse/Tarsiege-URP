# LET GRAVITY WAIT — Wake Implementation Report

**Date:** 2026-08-23

**Unity:** 6000.5.3f1, URP

**Editor instance:** `Tarsiege-URP@47449e40`

**Scenes used for final validation:** `Assets/Scenes/TarsiegeSandbox.unity` and
`Assets/Scenes/Presentation/WakeTeaserBowl.unity`

**Status:** Runtime implementation, class-specific Wake art direction, shared particle language,
forge ownership, the reusable 32-bot teaser scene, its clean and annotated video cuts, focused
tests, production Player proof, and recorded 64-Rider CPU/render/memory evidence are complete.
The goal is **not owner-approved**, and the client performance budget has not been accepted
against a standalone GPU capture. Those remaining gates are listed under **Open blockers**.

## Executive result

The existing `RibbonTrail` system now records high-speed coast, Dive, Drift and Fly from a
single presentation-safe motion snapshot. It uses forge-owned state/quality tuning, retains
Gale/Forge authority, adds a team-preserving Key cue, segments discontinuities, follows
arbitrary and registered dynamic Drift surfaces, including exact local wall/ceiling collider
identity, and degrades from layered Hero/Near ribbons
to two genuine physical emitters at Mid and one at Far out to 180 m. Mechanical pose, movement
physics, energy, collision
authority and replicated gameplay state were not changed.

## Physical-wing and expressive-Wake evolution — 2026-08-23

The post-teaser architecture pass made the owner decisions enforceable in both gameplay and
the shipping teaser:

- Light and Medium resolve exactly four real `JetEmitter_*` main ribbons; Heavy resolves two.
- Hero/Near, Mid, Far and Culled strand budgets are 4/4/2, 2/2/2, 1/1/1 and 0 respectively.
  LOD selects existing physical origins and never fabricates a center rail.
- The teaser director's former pair of free-floating cloned ribbons was removed. Its 32 bots
  now drive 112 real forged wing emitters: 8×4 Light + 16×4 Medium + 8×2 Heavy.
- Per-point Wake Memory records signed turn, braking, launch, energy, critical damage and local
  crossing interference. Old history is not repainted when current Rider expression changes.
- Light is more elastic and brief, Medium balanced, and Heavy compressed with longer persistence
  and stronger pressure pulses.
- Low-pass surface coupling reuses existing per-nozzle contact samples. Particle systems and
  their neutral colors remain universal across both teams and all classes.
- Jetpack hardware geometry was deliberately not redesigned. The rejected donor-shell rebuild
  was removed from the project and is recoverable at
  `/tmp/tarsiege-donor-wing-recovery.VgSlEp` for forensic comparison only.

The final canonical re-forge completed successfully. A post-forge Unity inspection reported:

```text
profile=True, player=True, motion=True, controller=True, profileBound=True,
ribbons=20, mainRibbons=10, farHz=10, farMax=180, envelopeBoost=0.85
```

## Baseline — 2026-08-23

- Unity MCP preflight was clean and the active scene was not dirty.
- Existing `RibbonTrailTests` passed 7/7 before implementation.
- Existing approved-Wake captures showed a thin green helical line and did not provide the
  required state, team, Key, surface or scale comparisons.
- The existing controller coupled primary ribbon emission to Fly/Drift hardware state and
  hard-capped presentation near 90 m.
- Surface response stored a downward ground height rather than an arbitrary contact plane.
- No reproducible pre-change 64-Rider fixture existed. Consequently, pre-change GPU/draw and
  Wake-only scaling numbers could not be captured without first building the fixture; this is
  an evidence gap, not a claimed improvement percentage.
- The workspace was already heavily modified by concurrent work. Only the Wake-scoped files
  listed below were intentionally changed for this implementation.

## Reused

- `RibbonTrail` world-space point history, mesh ownership, core/envelope renderers and camera
  fade remain the renderer foundation.
- `JetpackMotionState` remains the one presentation sampler and reads existing `PlayerMotor`,
  ground-probe and received remote-motion truth.
- `JetpackVisualController` remains the prefab-facing presentation controller.
- `TeamUtil` remains the gameplay team authority. The presentation profile now owns the intentional
  team-by-class Wake palette and its accents, so visual differentiation stays centralized and
  forgeable rather than being duplicated across runtime components.
- `CarryableFlag`/registry truth supplies the presentation-only Key-carrier cue.
- `PrefabForge` and `AestheticForge` remain the canonical owners of Player wiring, materials
  and presentation data.

## Changed

### Runtime and data

- Added `Assets/Scripts/Runtime/Presentation/WakePresentationProfile.cs` and forged
  `Assets/Resources/Data/Presentation/WakePresentation.asset`.
- Expanded `JetpackMotionState` with a compact Wake snapshot: position, velocity, displacement,
  speed, Dive/Drift/Fly/coast state, life/vehicle state, team, Key state, and Drift surface
  point/normal/registered Transform.
- Extended `PlayerMotor`'s read-only presentation seam with the exact validated glue hit point
  and `StableColliderId`. `JetpackMotionState` resolves that identity through the existing
  collider registry, so a locally ridden registered wall or ceiling can advect without another
  collision query. Movement decisions and collision authority are unchanged.
- Expanded `RibbonTrail` from downward `groundY` behavior to arbitrary tangent planes. Points
  on registered dynamic surfaces retain local position/normal and advect with the Transform.
- Added state styling, frame-width scaling, team envelope/field core separation, Key-only core
  treatment, bounded discontinuity clearing and public presentation-driving seams.
- Added Hero/Near/Mid/Far/Culled quality policy. Hero/Near retain the complete physical topology,
  Mid selects two real emitters, and Far selects one, while progressively reducing point rate,
  subdivisions, lifetime and braid and disabling surface advection, distortion and particles.
- Added staggered mesh cadence by stable entity identity: Hero 60 Hz, Near 30 Hz, Mid 20 Hz,
  Far 10 Hz. This removed the 64-Rider synchronous rebuild spike while keeping Hero continuous.
- Separated Wake emission from mechanical jet emission. Qualified coasting and inferred remote
  Dive now draw; death, vehicle entry, teleport/correction, respawn and relevancy loss retire or
  clear history without a false connector.
- Key presentation eligibility now also requires the Rider to be alive and out of a vehicle, so
  a one-snapshot Key-authority lag cannot leave a neutral filament on a dead/passenger Wake.
- Raised the coherent presentation policy from a 90 m hard cutoff to Near 35 m, Mid 90 m,
  Far 180 m, then Culled. Local Rider and Key carrier resolve to Hero before distance.
- Kept smoke disabled and retained restrained heat/vapor/surface-wash event driving.

### Forge and generated output

- `AestheticForge` now owns the complete `WakePresentationProfile` defaults.
- `PrefabForge.Run()` and the targeted
  `Let Gravity Wait/Frame Flight/Forge Approved Flight Assembly` menu path forge the profile
  before Player wiring.
- The forged Player contains `JetpackMotionState`, `JetpackVisualController` and a bound canonical
  Wake profile.
- `M_JetRibbon_Envelope` canonical emission boost was tuned from 2.0 to 0.85 so the team envelope
  stays colored instead of blooming toward white. The narrow core remains the bloom-leading layer.

### Tests and proof camera

- Added `WakePresentationTests.cs` with ten domain tests for state/hysteresis, importance/LOD,
  discontinuity, team/Key behavior, arbitrary normals, bounded storage, forge ownership and
  registered dynamic-surface tracking.
- Added `WakePresentationPlayModeTests.cs`, which drives Dive → Drift → coast → Fly through the
  production controller and verifies moving-surface following, teleport segmentation, death,
  respawn, relevancy retirement, live Gale/Forge swaps without material instances, Key lifecycle
  idempotency, camera-head fade and three-session mesh/particle cleanup.
- Added `WakeArtReviewPlayModeTests.cs`, a fixed-resolution/FOV/exposure deterministic PlayMode
  fixture that renders all eight required still categories and all four motion categories through
  the forged production `RibbonTrail` hierarchy and materials.
- Extended `SkiGlueTests` so real wall and ceiling rides assert nonzero stable collider identity
  and the exact measured contact point supplied to presentation.
- Updated `JetpackVisualTests` for the 180 m policy and canonical profile binding.
- Corrected the existing Heavy-Wake proof camera to an explicit 16:9 aspect so its pre-capture
  viewport assertion matches the 1920×1080 render target.

## Removed or deliberately disabled

- Removed the Wake renderer's downward-only secondary ground-height assumption.
- No additional movement raycast or collision truth was introduced. Added Wake surface queries:
  **0 per frame**; the presentation consumes existing validated contact data.
- Opaque smoke remains forced off.
- Wingtip-vortex strings remain disabled.
- Mid/Far extra nozzle rails, surface advection and distortion are disabled by quality policy.

## Canonical tuning

| Area | Final value |
|---|---:|
| Start speed | 7.5 m/s |
| Coast start | 12 m/s |
| Stop hysteresis | 6 m/s |
| Base discontinuity | 12 m |
| Velocity allowance | 2.5× expected frame travel |
| Near / Mid / Far | 35 / 90 / 180 m |
| Key core blend / pulse | 0.72 / 2.2 Hz |
| Light / Medium / Heavy width | 0.88 / 1.00 / 1.18 |
| Mesh cadence Hero / Near / Mid / Far | 60 / 30 / 20 / 10 Hz |
| Envelope emission boost | 0.85 |

State and quality multipliers remain inspectable in
`WakePresentationProfile.cs` and are reproduced deterministically by `AestheticForge`.

## Automated verification

All final runs were launched and inspected through Unity MCP after the final canonical re-forge.

| Mode | Scope | Result | Unity job |
|---|---|---:|---|
| EditMode | `WakePresentationTests`, `RibbonTrailTests`, `JetpackVisualTests` after physical-wing forge | **31/31 passed** | `73bc6ba5a52a46e387412d084a513100` |
| PlayMode | Wake lifecycle/policy plus 32-Rider shipping teaser physical-topology proof | **4/4 passed** | `20015da3754549efb26af5edd20502e5` |
| PlayMode | Final teaser-only physical 112-ribbon capture | **1/1 passed** | `d318c905272d47f99b56a6ad72c461a4` |

The art fixture also passed alone through the normal Test Runner (**1/1**, 7.564 s), job
`397f837eeb30444089a19b3cb3375264`.

Final Unity MCP preflight: compilation settled, asset update settled, Console verdict `clean`,
no new errors or warnings, active scene clean.

A macOS Player build also completed successfully during the work:
`Builds/Let Gravity Wait Feel Test.app`, 0 errors, 234 build warnings, 2631.42 MB,
650.486 seconds. The warnings were not reported as new Wake compilation errors; final Editor
preflight was clean.

## 64-Rider performance fixture

The fixture instantiates production `RibbonTrail` objects and forged materials, uses a realistic
mix of Coast/Dive/Drift/Fly, keeps four strands only at Hero/Near, and uses merged Mid/Far output.
Each row warms for 60 frames and measures 120 steady-state frames. CPU timing covers synchronous
Wake sampling/tick/mesh work only. GC is the current-thread managed-allocation delta after warm-up.

| Riders | Ribbons | Live points | Visible vertices | CPU p50 | CPU p95 | CPU p99 | Steady GC |
|---:|---:|---:|---:|---:|---:|---:|---:|
| 8 | 32 | 3,172 | 66,276 | 6.4140 ms | 9.2695 ms | 9.7385 ms | 0 B |
| 16 | 52 | 5,235 | 105,272 | 9.3763 ms | 13.8036 ms | 14.4442 ms | 0 B |
| 32 | 68 | 6,345 | 118,560 | 10.2305 ms | 15.0417 ms | 15.9495 ms | 0 B |
| 64 | 100 | 7,448 | 127,512 | 10.2152 ms | 15.2126 ms | 16.9435 ms | 0 B |

Raw capture: `Assets/Screenshots/ApprovedWake/Final/wake_scale_metrics.csv`.

The total Editor allocated-memory sample was 1977.49 MB at 8 riders and 1981.52 MB at 64 riders.
This is process-wide memory, not a Wake ownership delta, so it is recorded but not used to claim
a 4.03 MB Wake footprint. Point and vertex counts are the bounded Wake-owned measurements.

### Isolated render evidence

A second 64-Rider PlayMode capture enabled only `ReviewCamera` among Game cameras, rendered only
the dedicated review layer, and used the Unity Frame Debugger plus a matched 40-frame
Wake-on/Wake-off profiler pair. The artistic population was 2 Hero, 10 Near, 20 Mid and 32 Far
Riders: 76 ribbons, 152 enabled Wake mesh renderers and 5,119 live points.

| Recorded item | Result |
|---|---:|
| Frame Debugger events | 171 |
| Wake transparent draw/batch events | **152** |
| Matched standard-draw delta | **152** |
| Wake-owned vertices | **77,764** |
| Wake-owned triangles | **77,460** |
| Matched profiler vertex / triangle delta | **77,764 / 77,460** |
| Matched SetPass delta | 2 |
| Physics raycast / cast query counters | **0 / 0** |

The three independent counts agree: 152 enabled Wake renderers, 152 ReviewCamera transparent
events, and a 152 standard-draw delta. Mesh vertex/index sums likewise equal the matched profiler
deltas. Raw data is in
`Screenshots/ApprovedWake/ReviewSet/wake_isolated_render_metrics.csv`.

Unity's Editor GPU counter was present but not isolatable: Wake-on p50/p95 was
27.386/37.952 ms and the matched no-Wake p50/p95 was 27.897/34.379 ms. The negative p50 delta and
positive 3.573 ms p95 delta show that Editor/SceneView timing noise is larger than the incremental
effect. These totals are recorded, but no Wake-only GPU-time claim is made.

### Repeated-session memory evidence

Six complete 64-Rider fixture create/destroy sessions were exercised in one PlayMode run. Every
cycle reported 76 active ribbons, then **0 retained review ribbons** and **0 retained review
roots**. After session 3 and session 6, Mesh count/memory stayed exactly 752 / 466,747,452 B,
Material count stayed 576, and GameObject count stayed 3,190. The repeated production-Player
test independently proved its runtime Wake mesh references and owned particles compare destroyed
after each of three sessions.

Process-wide Total/Gfx/GC used-memory counters moved as Editor/profiler/capture caches grew, so
they are recorded but not converted into a Wake footprint. Memory snapshots after sessions 3 and
6 were 449,687 B and 480,655 B; the MCP comparison is file-level metadata only. Raw counters are
in `Screenshots/ApprovedWake/ReviewSet/wake_repeated_session_memory.csv`, and the snapshots sit
beside it as `wake_cleanup_after3.snap` and `wake_cleanup_after6.snap`.

Before staggered mesh cadence, the same 64-Rider fixture measured p95 28.07 ms. The final p95 is
15.21 ms with 0 B steady managed allocation. This comparison isolates the cadence change within
the same fixture; it is not presented as a pre-project baseline.

These scale numbers predate the later Mid-tier change from one to two genuine physical strands.
They remain useful historical evidence for the renderer and cadence work, but are not claimed as
the final cost of the new 4/4/2 → 2/2/2 → 1/1/1 contract. A standalone budget capture remains in
the open performance gate below.

## Visual evidence produced

### Production Player / PlayMode

- `Assets/Screenshots/ApprovedWake/heavy_braided_wake_wide.png`
- `Assets/Screenshots/ApprovedWake/heavy_braided_wake_close.png`
- `Assets/Screenshots/JetpackPhase4/approved_heavy_rig_close.png`

The production Heavy proof validates two physical wings, two live main ribbons, a 4.8-second
route, renderable envelope meshes, and the Player remaining in the capture.

### Scale and presentation fixture

- `Assets/Screenshots/ApprovedWake/Final/scale_08.png`
- `Assets/Screenshots/ApprovedWake/Final/scale_16.png`
- `Assets/Screenshots/ApprovedWake/Final/scale_32.png`
- `Assets/Screenshots/ApprovedWake/Final/scale_64.png`
- `Assets/Screenshots/ApprovedWake/Final/key_and_teammate_gale.png`
- `Assets/Screenshots/ApprovedWake/Final/wake_scale_64_riders.mp4`

Internal implementation review: the final scale frame reads as separated green/orange currents
rather than a laser cage or fog bank; the retuned envelope retains team color. These are evidence
candidates only. No product/art owner approval is claimed.

### Complete deterministic PlayMode review package

All stills use 1280×720, a fixed camera/FOV, fixed review lighting/exposure and production forged
Wake rendering:

- `Screenshots/ApprovedWake/ReviewSet/gale_near_exterior.png`
- `Screenshots/ApprovedWake/ReviewSet/forge_near_exterior.png`
- `Screenshots/ApprovedWake/ReviewSet/dive_mid.png`
- `Screenshots/ApprovedWake/ReviewSet/drift_hill.png`
- `Screenshots/ApprovedWake/ReviewSet/interior_floor_wall_ceiling.png`
- `Screenshots/ApprovedWake/ReviewSet/key_and_teammate_gale_playmode.png`
- `Screenshots/ApprovedWake/ReviewSet/lod_hero_near_mid_far.png`
- `Screenshots/ApprovedWake/ReviewSet/battlefield_32v32.png`

Motion deliverables:

- `Screenshots/ApprovedWake/ReviewSet/wake_route_dive_drift_coast_fly.mp4`
- `Screenshots/ApprovedWake/ReviewSet/wake_crossing_chase.mp4`
- `Screenshots/ApprovedWake/ReviewSet/wake_scale_64_playmode.mp4`
- `Screenshots/ApprovedWake/ReviewSet/wake_lod_comparison.mp4`

The package is deterministic PlayMode art evidence, not a live networked 32v32 match. The wide
battlefield tableau proves the 64-Rider presentation mixture and Key-quality policy, but final
Station-pressure composition remains a product/art-owner review item.

## Teaser promotion — 2026-08-23

The later art-direction pass promoted the successful review work into a reusable production
teaser scene rather than leaving the result inside a test-only fixture.

- `WakePresentationProfile` now owns six deliberately related but readable class colors plus an
  accent for each: Gale Light/Medium/Heavy use mint, saturated green and teal; Forge
  Light/Medium/Heavy use amber, orange and vermilion. Neutral/Key accents remain separately
  tunable.
- Particle technique is deliberately shared across factions and classes. Smoke, heat and
  surface-wash use one neutral field palette; the ribbons carry team/class recognition. This
  avoids turning the battlefield into six unrelated VFX families.
- Hero and Near keep the full 4/4/2 braided signature. Mid uses 2/2/2 genuine emitters and Far
  one genuine emitter, with progressively reduced lifetime, braid and width.
- The standalone `WakeTeaserBowl` scene frames a foreground Gale Rider at the bottom of a 72 m
  bowl while exactly 32 Forge Riders descend through Fly → Dive → Drift. The formation contains
  8 Light, 16 Medium and 8 Heavy Frames, so the new palette reads as an army with internal class
  rhythm rather than a flat orange mass.
- The scene owns a cool key, restrained warm rim, local URP bloom/color/vignette treatment,
  universal field particles, pressure rings, and replaceable wind/rumble/jet/impact audio layers.
  It can loop for live review or be advanced deterministically for capture.
- Unity MCP validated the scene in Play Mode and captured the live Game view. The production
  scene PlayMode test passed **1/1** (`e2b0d5e6f58b4068a032f21e40d79893`), asserting the Director,
  exactly 32 bots, active camera, runtime post volume and four wired audio layers while rendering
  the final 135-frame sequence.
- The exact selected Wake EditMode checks passed **8/8**
  (`e06d55865c9c4393a1404e00a2838108`), including class-palette separation, shared particle
  policy and quality-width behavior. After the final forge/import settled, the three most directly
  affected palette/quality/Key tests were rerun and passed **3/3**
  (`32e72b9feae146d39c3ff44b128ef31e`). A broader run currently encounters pre-existing/concurrent
  `JetpackVisual` triangle-budget failures in the dirty workspace, so it is not represented as a
  clean whole-project regression run.

Final teaser artifacts:

- `Screenshots/ApprovedWake/TeaserBowlProduction/wake_teaser_production_keyframe.png`
- `Screenshots/ApprovedWake/TeaserBowlProduction/unity_mcp_playmode.png`
- `Screenshots/ApprovedWake/TeaserBowlProduction/let_gravity_wait_teaser_production_32_bots.mp4`
- `Screenshots/ApprovedWake/TeaserBowlProduction/let_gravity_wait_teaser_production_32_bots_labeled.mp4`

The annotated cut lists the Fly, Dive and Drift ribbon uses, the Light/Medium/Heavy class palette,
the universal-particle rule, and the three composition beats directly in frame.

## Deferred and open blockers

These items prevent a truthful checkmark on the complete playbook Definition of Done:

1. **Owner artistic approval is external and pending.** The complete deterministic review package
   exists, but the product/art owner has not answered the six subjective review questions or
   approved the deterministic 32v32 tableau as the final Station-pressure composition. “Visually
   approved” cannot be self-certified.
2. **Standalone GPU/budget acceptance remains pending.** Wake draw events, triangles, vertices,
   CPU percentiles, allocations and repeated-session ownership are recorded. The Editor GPU
   counter could not produce a stable Wake-on/Wake-off delta, and no explicit current client
   presentation budget was found in the repository. A standalone target capture plus performance-
   owner acceptance is required before claiming the 64-Rider release budget fits.
3. **Remote dynamic-surface reconstruction is intentionally limited.** Local ground/wall/ceiling
   contact now carries exact point, normal and stable collider identity and resolves registered
   Transforms. Remote snapshots do not replicate surface identity/normal; Mid/Far correctly remain
   world-space rather than guessing. A Near remote Rider on a moving registered wall/ceiling will
   not advect with that surface unless an already-authoritative replication seam is added or the
   owner approves the fallback.
4. **Broader project regression suite.** The focused relevant suite is green, but the entire
   project test corpus was not run because the workspace contains substantial unrelated concurrent
   changes and generated work outside this goal.

## Definition of Done audit

### Proven

- Dive, Drift, Fly and qualified coast are driven from movement state.
- Low-speed hysteresis prevents walking scribble/flicker.
- Gale/Forge authority and team-preserving Key core treatment are wired.
- Every Frame class has a distinct profile-owned ribbon color/accent while particle technique and
  particle color remain universal across teams and classes.
- The production Player and shipping teaser both enforce physical 4/4/2 topology, with no
  free-floating main ribbon clones; the teaser owns 112 real wing-sourced ribbons across 32 bots.
- Wake Memory preserves turn, braking, launch, energy, damage and crossing expression per point,
  and the three classes have distinct motion character as well as color.
- A reusable 32-bot third-person bowl teaser exists with deterministic formation, lighting,
  post-processing, audio stems, clean video and annotated video.
- Death, respawn, teleport/correction and relevancy loss segment safely in focused tests.
- Hero/Near/Mid/Far/Culled policy reaches a useful 180 m Far tier.
- Surface response accepts arbitrary planes and follows a registered dynamic Transform where
  collider identity is available; real local wall/ceiling contacts now expose that identity.
- Added Wake surface queries are zero; movement/collision authority is unchanged.
- Steady fixture managed allocation is 0 B; live points and meshes remain bounded; six scale
  sessions and three production-Player sessions retain no Wake roots/ribbons/meshes/particles.
- The deterministic eight-still/four-motion review package exists and its normal Unity PlayMode
  test passes.
- Isolated ReviewCamera draws/vertices/triangles are recorded and cross-checked by the Frame
  Debugger, matched profiler deltas and Wake-owned mesh sums.
- Canonical re-forge preserves profile, material and Player bindings.
- Focused Unity tests pass and the final Console is clean.

### Not yet proven / not approved

- Product/art owner approval of the six review questions.
- Owner acceptance of the deterministic battlefield composition as the required Station-pressure
  view, or replacement with a live networked 32v32 capture.
- Standalone Wake-only GPU timing and acceptance against an explicit client presentation budget.
- Remote Near moving-surface reconstruction or an owner-approved world-space fallback.

## Files intentionally changed by this goal

- `Assets/Scripts/Runtime/Presentation/WakePresentationProfile.cs` (new)
- `Assets/Scripts/Runtime/Movement/PlayerMotor.cs`
- `Assets/Scripts/Runtime/Movement/JetpackMotionState.cs`
- `Assets/Scripts/Runtime/Presentation/RibbonTrail.cs`
- `Assets/Scripts/Runtime/Movement/JetpackVisualController.cs`
- `Assets/Scripts/Presentation/Camera/WakeTeaserBowlDirector.cs` (new)
- `Assets/Scripts/Editor/Build/AestheticForge.cs`
- `Assets/Scripts/Editor/Build/PrefabForge.cs`
- `Assets/Scripts/Editor/Build/WakeTeaserSceneForge.cs` (new)
- `Assets/Resources/Data/Presentation/WakePresentation.asset` (new, forged)
- `Assets/Materials/M_JetRibbon_Envelope.mat` (forged)
- `Assets/Resources/Prefabs/Player/Player.prefab` (forged)
- `Assets/Tests/EditMode/WakePresentationTests.cs` (new)
- `Assets/Tests/EditMode/JetpackVisualTests.cs`
- `Assets/Tests/PlayMode/WakePresentationPlayModeTests.cs` (new)
- `Assets/Tests/PlayMode/WakeArtReviewPlayModeTests.cs` (new)
- `Assets/Tests/PlayMode/SkiGlueTests.cs`
- `Assets/Tests/PlayMode/MovementTests.cs`
- `Assets/Tests/PlayMode/WakeTeaserShotPlayModeTests.cs` (new)
- `Assets/Tests/PlayMode/WakeTeaserScenePlayModeTests.cs` (new)
- `Assets/Scenes/Presentation/WakeTeaserBowl.unity` (new, forged through Unity)
- `ProjectSettings/EditorBuildSettings.asset` (Wake teaser scene registration through Unity)
- `docs/LET_GRAVITY_WAIT_WAKE_IMPLEMENTATION_PLAYBOOK.md`
- Wake screenshots, raw metrics, frame sequence and MP4 under
  `Assets/Screenshots/ApprovedWake`, `Assets/Screenshots/JetpackPhase4`, and
  `Screenshots/ApprovedWake/ReviewSet`, plus the final teaser package under
  `Screenshots/ApprovedWake/TeaserBowlProduction`.
- `docs/LET_GRAVITY_WAIT_WAKE_IMPLEMENTATION_REPORT.md` (new)

No direct serialized-YAML scene/prefab edits were made. Unity MCP was the primary Editor
interface for inspection, edits, forge, compilation, Console checks, tests and visual generation.
No additional video edit was performed during the physical-wing pass; the user explicitly moved
the scope back to the in-game Wake and jet presentation.
