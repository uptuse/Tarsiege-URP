# FPS opportunities — aesthetics-neutral only (2026-08-20)

Status: **static analysis, author-only.** The editor was in use for the whole of this pass, so
**nothing here is measured** — every number below is a count derived from reading the code, and
every one of them needs the bookmark harness to confirm before it is worth acting on. Counts assume
the 16v16 working figure (ADR-0004): **32 avatars**, render at 60 fps, sim at 120 Hz.

**Hard constraint honoured throughout: nothing here changes how the game looks.** Where an idea
*could* change a pixel, it is filed under "measure first" and says exactly what the risk is. No
shadow-distance cuts, no LOD bias, no resolution scaling, no effect removal, no draw-distance
trims — none of that is in this document.

**What is already right, so nobody re-litigates it:** SRP Batcher on, dynamic batching off,
`enableInstancing` set across ~20 forged material families, `Terrain.drawInstanced = true`,
`heightmapPixelError 3`, ribbons pre-allocating every array and using `MarkDynamic` +
ranged `SetVertices`/`UploadFlags`, `RibbonTrail` already carrying a 50 m / 150 m subdivision LOD,
`Physics.autoSyncTransforms` off, and `HudScreen` carrying no per-frame `Update` of its own. This
project has had a competent perf pass already; what follows is the residue.

---

## P1 — Presentation raycasts fire for avatars nobody is looking at

**`JetpackMotionState.SampleGroundEffect()` — 4 raycasts per avatar per frame, unconditional.**

`Update()` → `Sample()` → `SampleGroundEffect()` with no gate of any kind
(`JetpackMotionState.cs:108, 189, 231`). One `Physics.Raycast` per nozzle, and the prefab builds
four nozzles (`MovementTests` asserts `nozzleGroundProx.Length == 4`).

    4 rays × 32 avatars × 60 fps = 7 680 raycasts/s

They feed one term: `1 − clamp01(distance / groundEffectDistance)` with `groundEffectDistance = 4`,
which drives the nozzle ground-glow and wash. It is **zero** for any nozzle more than 4 m off the
deck, and it is invisible for any avatar not being rendered.

**Why gating it is provably neutral:** the sample is stateless. It is recomputed from scratch every
frame and keeps no history, so an avatar that becomes visible again gets a correct value on its
first rendered frame. Gate on "any renderer on this avatar is visible" (`Renderer.isVisible`, which
is what the culling system already computed for free) and the result is pixel-identical by
construction. In a real match a player has line of sight to perhaps a fifth of the roster, so this
is a large fraction of 7 680 rays/s for a change that cannot alter a frame.

Second, cheaper gate, also neutral: skip when all four nozzles returned proximity 0 last frame *and*
the motor reports airborne above the probe range — but the visibility gate alone is simpler and
strictly safer.

**`RibbonTrail.Append()` — one raycast per emitted trail point.** (`RibbonTrail.cs:401-406`)

The prefab builds **eight** `RibbonTrail` components per avatar — four main plus four vortex
(`PrefabForge.cs:1852-1853`, a loop over UL/UR/LL/LR). Emission is one point every
`minVertexDistance = 0.35 m`, so at 50 m/s each ribbon appends ~143 points/s:

    8 ribbons × 143 pts/s × 32 avatars ≈ 36 600 raycasts/s at full roster in motion

**This one is NOT provably neutral** and should be measured before it is touched: `groundY` is
stored per point and consumed later for ground-hugging (`:455, :471, :492, :565`), so it is history,
and skipping the ray for an off-screen ribbon changes that ribbon's shape when it comes back into
view. Worth measuring first — if the ray is a meaningful share of frame time, the safe fix is to
skip it per ribbon *role* (a vortex ribbon in the air that never reaches the `_groundEffect > 0`
branch does not need a ground sample at all), not per visibility.

## P2 — 27 000 simulation queries per second at roster, and one `Debug.Log` on the path

`GroundProbe.Probe()` runs once per motor tick at **120 Hz** and fires **one spherecast plus four
raycasts** — the spherecast for the contact, then `SampleNormal` casting from ±0.7 m in world X/Z to
average the normal (`GroundProbe.cs:203-217`). `PlayerMotor`'s attached tail adds two more per tick
(the merged detach/snap cast, plus the ballistic look-ahead), and the glue branch adds up to four.

    (5 + 2) × 120 Hz × 32 avatars ≈ 26 900 sim queries/s, before bots or projectiles

Every one of them funnels through `UnityPhysicsWorldQuery`, which per query does an
`Array.Clear` of the result buffer, a `ResolveOrThrow` registry lookup **per hit**, and a
`SimQueryOrdering.OrderAndCopy` sort.

**The zero-risk piece first.** `GroundProbe.NoteDynamicGroundContact()` (`:97-112`) builds a
concatenated string and calls `Debug.Log` on this path. It dedupes against the last collider id, so
it is quiet on terrain — but a player riding or fighting near two dynamic colliders alternates the
id and logs **every tick, at 120 Hz**. Its own docstring calls it "TRACE-SIDE evidence, not
gameplay". It belongs behind the trace flag that owns the rest of the NDJSON evidence, not in an
unconditional gameplay path.

**The rest is a design question, not an optimisation.** Halving the normal-average rays (sample at
the 60 Hz authoritative tick rather than on both 120 Hz substeps) or dropping from four rays to two
(along and across velocity) would cut 4 000–8 000 queries/s per 32-player match — but both change
the averaged normal, which changes the ski surface constraint, which is the game. **Do not do
either as a perf change.** If it is ever wanted it goes through the determinism gates as a feel
change with its own A/B.

## P3 — 256 ribbon `LateUpdate`s per frame with a distance LOD but no visibility gate

Eight `RibbonTrail`s per avatar × 32 = **256 `LateUpdate`s per frame**, each owning two or three
`MeshRenderer`s (the vortex ribbons add a distortion pass) — roughly **640 dynamic ribbon renderers**
at full roster.

The good news is that the cheap cases are already handled: `BuildMeshes` early-outs at `_count < 2`,
so drained ribbons cost nothing, and there is already a subdivision LOD at 50 m and 150 m
(`:348-370`). What is missing is a **visibility** gate — the LOD is distance-only, so a teammate's
eight ribbons directly behind the camera rebuild their meshes at full subdivision every frame.

`isVisible` gating the mesh *rebuild* (not the point history — keep advecting) is pixel-identical
for anything that is not rendered. Estimated reach: whatever share of the roster is off-screen,
which in a 32-player match is most of it.

## P4 — GPU Resident Drawer is off on all four URP assets — MEASURE FIRST

    Assets/Settings/URP_High.asset:85        m_GPUResidentDrawerMode: 0
    Assets/Settings/URP_Performance.asset:85 m_GPUResidentDrawerMode: 0
    Assets/Settings/URP_Showcase.asset:85    m_GPUResidentDrawerMode: 0
    Assets/Settings/URP_M4_1080p.asset:85    m_GPUResidentDrawerMode: 0
    …and m_GPUResidentDrawerEnableOcclusionCullingInCameras: 0 on all four

Unity 6's GPU Resident Drawer moves per-object culling and draw submission onto the GPU. On a scene
shaped like this one — a mountain ring, cliff coverage meshes, a monolith base, scattered
structures, all instancing-enabled — it is normally a large CPU win, and it renders the same pixels
because it is a submission path, not a visual feature.

**It cannot be turned on blind.** The BatchRendererGroup path GRD uses does not honour per-renderer
`MaterialPropertyBlock`, and **16 files in this project set one** — `Team.cs`, `GlueBoostPad`,
`TargetHighlighter`, `TargetDummy`, `ViewmodelController`, `WeaponMechanicalAnimator`,
`JetpackVisualController`, `FlagShieldVisual`, `RepairableSwitch`, `PoweredObject`, `SkyDirector`
and more. Team colouring alone would be a visible regression if those renderers fall through.

So this is a *measured experiment*, not an edit: enable on one profile, run the bookmark set,
pixel-diff every bookmark, and specifically eyeball team colour, flag shields and powered-object
states. If the diff is clean and the ms/frame moves, it is the largest single item on this list. If
team colour breaks, it is dead and we know why in one run.

## P5 — small change, small win

`HudScreen` calls `Camera.main` at eight sites (`:1402, 2005, 2072, 2111, 2241, 2298, 2366, 2535`),
all inside world-to-screen refresh paths (waypoints, markers, nameplates). The class has no
`Update` of its own, so how often those run depends on its driver — which I did not trace, so
treat the size of this as unknown. A cached reference costs nothing either way and removes a tag
lookup from every HUD refresh.

---

## How to prove any of this

The instrument already exists and its trustworthiness has already been argued: the bookmark harness
in `Assets/Scripts/Editor/Build/ScreenshotTool.cs`, driven by `-bookmark <name>`, writing
`Screenshots/visual_regression.csv`. Commit `12c3879a` rebuilt it specifically because the old
number was CPU submit time and *"an instrument that cannot see a full parallax disable cannot see
anything"* — it now takes a GPU sync, so its ms/frame is a real frame time.

Two protocol rules carried over from the terrain-look A/B and worth restating, because both have
already produced a false result on this project once:

1. **Frame times compare only within one session.** The control drifted 15 % across sessions, so a
   before/after split across an editor restart measures the restart.
2. **Sky-strip check before any pixel diff** — a bookmark whose sky changed is not a comparison.

And one addition specific to this list: the bookmark set is a **static-camera scene** measurement.
P1, P2 and P3 all scale with roster and with motion, and a still camera in an empty sandbox will
show nothing for any of them. They need a populated measurement — a bot roster in motion — or they
will all read as free and get discarded for the wrong reason.

## Recommended order

1. **P2's `Debug.Log`** — zero risk, zero measurement needed, delete-or-gate.
2. **P1's `SampleGroundEffect` visibility gate** — provably neutral, biggest certain win, small diff.
3. **P3's ribbon visibility gate** — same argument, slightly more care around the point history.
4. **P4 GRD** — one measured experiment; largest upside, real chance of a visible regression.
5. **P5** — trivial, do it while touching HudScreen for something else.

Everything above needs the editor. Nothing above has been applied.
