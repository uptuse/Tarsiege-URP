# Handoff — terrain look / visual pass

Written at the end of the session that produced commits `a8ac39a9` → `0887b5d7`. Read this
top to bottom before touching anything; several of the traps below cost that session real time.

---

## 1. Where things stand

Four commits landed on `claude/hud-playtest-fixes`, all gated:

| commit | what |
|---|---|
| `a8ac39a9` | sky survives domain reload; fog to Broadside density; colour LUT; team colour/emissive/marker fixes; stopgap team assignment |
| `3f2ff07f` (via `62f1b3c1`) | central hills from the glacial-rim ridged technique; crag guard on the ski line; per-post facet smoothing |
| `0887b5d7` | brighter daylight; circular bowl; four low passes through the rim |

Current measured terrain: **flat < 8° 16.5% · pump 25.8–47.2° 23.2% · steep 47–60° 5.6%**,
sites pinned at **180.00 / 239.99 m**. Build at `Builds/mac/Tarsiege.app`, 0 errors.

**Update 2026-08-13 — geometry grass landed (§4.1).** Terrain shape unchanged by it (same slope
bands to within 200×200 sampling, sites and ring deviation exact). Captures for every stage are
archived under `Artifacts/terrain-look/{pre-grass,grass-v1-sparse,grass-v2-oversaturated,
grass-v3-bright,grass-final}/` — pixel-diffable against each other, which is how the luminance
numbers in §4.1 were taken.

---

## 2. Environment protocol — read before running anything

- **Take the editor lease first**: `Tools/session/lease.sh acquire --owner <name>`, release when done.
  It needs `--owner`; without it you get `{"verdict":"tool-error"}`.
- **`tarsiege_*` MCP tools deregister** after enough domain reloads and only come back with a
  Python server restart. The working fallback for everything is:
  `PipelineSteps.RunOne("<Step>", false)` through `mcp__unityMCP__execute_code`.
  Steps used constantly: `ForgeTerrain`, `Screenshot`, `RunSmoke`.
- **`execute_code` runs as a METHOD BODY** — `using` directives at the top are a compile error.
  Fully qualify (`UnityEngine.Rendering.Universal.ColorLookup`). It also cannot see `internal`
  members of `Tarsiege.Editor` (e.g. `TerrainForge` directly) — go through public entry points.
- **MCP times out on long calls but the work still completes.** A `ForgeTerrain` or `Screenshot`
  that returns "Timeout receiving Unity response" has usually succeeded — confirm by file mtime
  (`Screenshots/vista.png`, `Assets/Settings/rock_scatter.json`) rather than re-running.
- **Editor does not auto-detect script edits** while unfocused. After every edit:
  `AssetDatabase.Refresh()`, then wait for `Library/ScriptAssemblies/Tarsiege.Editor.dll`
  (or `.Runtime.dll`) to be rebuilt, then `tarsiege_compile_settle`.
- **Keep loops small in `execute_code`.** Tight loops over `GetInterpolatedHeight` time the
  bridge out around a few dozen iterations. Split measurements into separate calls.
- **The test runner wedges.** `run_tests` can return `tests_running` / `busy` while the editor is
  provably idle. Wait it out (2–3 min) rather than clearing — and **never report green off a
  `clear_stuck` job**.

---

## 3. Live hazards

**The terrain revert is still uncommitted and still staged.** `TerrainForge.cs` and
`TerrainSurfaceForge.cs` carry the in-flight microrelief-lock removal alongside the committed
hills work, and **8 staged deletions** remain: `TerrainMicroreliefLock.cs`,
`TerrainReliefEvidence.cs`, `TerrainMicroreliefTests.cs`, `TerrainMicroreliefLock.asset` and
their `.meta` files. They were deliberately left alone — deleting tests is the user's call.
Consequence to respect: **any `ForgeTerrain` run re-rolls the map from the half-reverted file**,
so no terrain experiment can be attributed to its own change until this settles. That is exactly
how a "hydraulic erosion regression" was misdiagnosed — it reproduced identically at zero droplets.

**`dusk` renders flat grey.** The bookmark pins sun elevation 7° at 4200 K and comes out with a
noon sky over a near-black foreground. Cause looks like the uncommitted `instantDayNight = true`
in `SkyDirector`: `day01` hard-steps so ambient snaps to night while the skybox stays a daylight
HDRI. It is the user's in-flight reviewer ruling — do not "fix" it unasked. `dusk` is unusable
as a judging frame until it resolves.

**Commit with an explicit pathspec, always.** The primary worktree is full of user work;
`git commit -a` would sweep the terrain revert and the staged deletions. Every commit this
session used `git commit -F <msg> -- <explicit paths>` and verified afterwards that the 8
deletions were still staged.

---

## 4. Remaining work, in priority order

### 4.1 Grass — LANDED 2026-08-13

Geometry grass is live. `TerrainForge.PaintDetails` is a real implementation: three prototypes
(`DryTuft` dominant, `GrassTuft` on the moist valley belt, `FarTuft` as a sparse oversized
silhouette ring), detail resolution 1024 (4 m cells, 1:1 with the alphamap), density gated on the
base-cover splat weight, slope and rock/scree share, then multiplied by a two-scale clumping
field. `GrassForge` gained the straw palette back. `SceneForge` no longer zeroes
`detailObjectDistance`/`detailObjectDensity` (now 300 m / 1.0 authored; the quality tiers still
override per tier at runtime).

Measured on the shipped map: **2.27 M instances** (1.59 M dry / 0.47 M green / 0.21 M far),
**47.5 % of 4 m cells bare**, only **1.2 % of 40 m neighbourhoods empty**. Heightmap untouched —
sites still 180.00 / 239.99 m, ring deviation 0.00 m, ski-line rock share 0.0023.
Heightmap fingerprint (md5 of `GetHeights`, res 2049): `18a4582aab12824d3057b21526ba02ce`.

**Four things this cost that are worth not re-learning:**

1. **Unity 6 creates TerrainData in `CoverageMode`, not `InstanceCountMode`.** A detail-map entry
   is then a coverage *percentage*, not an instance count, so hand-calibrated integers silently
   mean something else. `PaintDetails` now sets the scatter mode explicitly.
2. **Gaps must live at clump scale, never at field scale.** The first version let a 190 m macro
   noise gate to zero; that carved bare holes bigger than the draw distance, and the
   `primary_route` viewpoint measured **zero instances within 40 m** with the first grass 100 m
   out. The macro term now only modulates 0.45–1.0.
3. **The Fbm here is much tighter than a wide ramp assumes — sigma ~0.06 about 0.5.** Solve it
   back out of the observed mean instance count (`StochasticRound` preserves the mean exactly)
   rather than guessing ramp widths. Wide ramps left 82.7 % of the map bare.
4. **"Author more saturated and let the LUT pull it back" is refuted.** Built that way, tip
   albedo landed at saturation 0.84 (green) / 0.79 (dry) against terrain remaps of 0.25 / 0.24,
   and read as fluorescent plastic. Value needs the same discipline: because `BuildTuftMesh`
   forces every blade normal to +Y, tufts take full overhead sun while the slope under them does
   not, and grass at terrain value measured **+68.2 % luminance** over the pre-grass plate on the
   vista hillside (against +0.1 % on a no-grass control region in the same frame). Authoring at
   0.65× value brings that to **+14.3 %**. Author AT the target, both axes.

**Still open here:** the +Y normal is the residual over-brightness on steep ground and cannot be
tuned out from the palette — it needs either ground-aligned normals or `CoverageMode`'s
`alignToGround`. Per-instance colour variation is also off, because `useInstancing = true` makes
Unity ignore `healthyColor`/`dryColor`; variation currently comes only from the two palettes.
Tier draw distances (High 120 m / 0.35) were deliberately **not** retuned — that needs a GPU
measurement nobody has taken.

**Poly Haven remains the source for better blade art** — CC0, and already where every terrain
layer comes from. The current blades are still procedurally baked by `GrassForge`.

### 4.2 Enemy silhouette — finish the set

Already landed: team paint coverage 3.5% → 60% (17.1× separation), the two-property emissive fix,
and the `TeamMarkers` local-player bug. Still to do:

- **Rim light.** `SG_TarsiegeRobotArmor.shadergraph` has **no fresnel or rim term at all**. This
  is the real fix for the core problem: a medium armour at 200 m is a **7 × 3 pixel smudge** at
  1080p, with no LOD, no impostor, and no shadow past 90 m (`UrpSetup` shadow distance is
  60/90/250 m by tier).
- **Nothing ever blooms.** `AdultJetpackAccent` multiplies by 0.42 and `_accentHdr` by 0.68, so
  every emissive tops out around 0.33 — under 1.0, so bloom never triggers. The authored HDR
  accents `(0.05, 4.5, 6)` and `(6, 1.4, 0.08)` are unused.
- **`TeamMarkers` range** is a 200 m hard cut fading from 120 m, with no occlusion test. Pointless
  to tune until team assignment is real (see below).

### 4.3 Sky — scrolling clouds and a beautification pass

- **Cloud-shadow cookie on the directional light** is the cheap big win: drifting shadow bands
  across hillsides, no volumetrics, no temporal cost. A texture and a scroll speed.
- **Do not reach for volumetric clouds.** Enviro 3 and most raymarched cloud solutions use
  **temporal reprojection**, which is the exact technique rejected in
  `SceneForge.cs:1167` ("TAA's temporal accumulation visibly smears the fast ski/jet camera").
  `ScreenshotTool` needs 48 warm-up frames for temporal effects to settle — at 150 km/h that is
  ~33 m of travel, so they never converge in play.
- Sky knobs that matter, all now on `ArtDirectionProfile`: `daySkyCubeTint` (0.40, 0.50, 0.68),
  `clearFog`, `clearMeanFreePath` 650, `fogSkyStrength` 0.52, `fogBaseHeight` 165.
  `SkyDirector.daySkyTint` is **inert** — it writes `_SkyTint`, the procedural skybox's property
  name, which `Tarsiege/SkyboxBlend` does not expose.

### 4.4 Dead code sweep

- `SkyForge.AssignSpaceEmission` hunts a `PhysicallyBasedSky` component that cannot exist in URP —
  logs a warning on **every** sky forge and does nothing.
- `SkyForge.BakeCloudCoverageMaps` bakes three PNGs for HDRP volumetric clouds. Nothing loads them.
- `Assets/Meshes/Sky/sky_cloud_dome.asset` is an orphan.
- `SkyRig.prefab` has `Ribbon_0..Ribbon_4`; `SceneForge.cs:1081-1085` wires only three. Two aurora
  ribbons are never animated or faded.
- `SceneForge.BuildSkiCourse` uses the **hardcoded** valley path while `TerrainForge` uses the
  **authored** one from `EnvironmentAuthoring.asset` — up to ~100 m apart, so six practice gates
  sit beside the real valley axis.
- `TerrainSurfaceForge.LayerAmplitude[0] = 20` produces **exactly zero metres**: its mips cannot
  clear `LiftBaseline 0.45`. Layer 1 is nearly dead too (0.07 m mean against a 2.5 m amplitude).

### 4.5 Larger, needs a decision

- **Team assignment.** Currently `OwnerClientId` parity in `NetworkPlayerOwnership.OnNetworkSpawn`
  — zero wire cost, no schema change, no A2-006 bump. But it is **not balancing**: host is always
  Alpha, no rebalance on disconnect. A real roster service replaces it. Until then every
  cosmetic team fix above is invisible in multiplayer.
- **Player fog exemption.** The fog pass is a fullscreen blit with `depthBufferBits = 0`, so a
  true per-pixel exemption needs another fullscreen pass. Not worth it on an unmeasured budget —
  try emissive + rim first.
- **Hydraulic erosion.** Written, brush-radius, site- and valley-protected, emits a flow map.
  `HydraulicDroplets = 0`. Its own numbers are good (sites exact to 0.00 m, pump band 11.8 on vs
  11.9 off). Re-enable **only** against a baseline forged from a settled tree.

---

## 5. Verification loop — what "done" means here

**Measure, then look. Slope alone is not sufficient evidence.**

1. **Slope histogram**, 200×200 via `TerrainData.GetSteepness`, bands from
   `PlayerMotor.SteepFactor`: <8° / 8–25.8° / **25.8–47.2° (pump)** / 47–60° / 60–75°.
2. **Sites unchanged** — 180.00 / 239.99 m, and 0.00 m deviation in a 60 m ring.
3. **Rock share on the ski line ≈ 0** (was 0.002 across 713 samples) — proves the
   `TerrainSurfaceForge` valley guard still holds.
4. **Bookmark capture** via `PipelineSteps.RunOne("Screenshot", false)`:
   `vista` (fog/depth), `landmark` (base + wall), `primary_route`, `base_wide`, `thirdperson`.
   Archive each variant before changing anything — captures ARE byte-deterministic, verified by
   a control run, so pixel diffing is a valid test.
5. **Look at the frames.** The histogram cannot tell you whether hills read as hills.

**Gates before claiming done:**

```bash
# boundary ratchet — note the RG override, bash cannot see the rg shell function
RG=/Applications/Unity/Hub/Editor/6000.5.3f1/Unity.app/Contents/Tools/rg ./Tools/boundary/boundary check
```

```bash
python3 Tools/testledger/reddiff.py
```

Plus `RunSmoke` → `Ok=True` (**the gate that matters most for any heightmap change** — it
capsule-casts waypoint traversal through the bunker hall), and a rebuild:
`manage_build` → `StandaloneOSX` → `Builds/mac/Tarsiege.app` (the user wants Mac builds in
`mac/`, not `Builds/` root).

Expected: boundary **15 findings below baseline**; reddiff **SAME**, 837 total, `new_red: []`,
`detail_complete: true`. Assert nonzero total — a filter matching nothing reports a false green.

---

## 6. Traps this session actually hit

- **URP's `ColorLookup` wants the LUT as an sRGB texture.** With `sRGB = false` the identity LUT
  was *not* neutral (mean |Δ| 35–48 across the tonal range); with it true, byte-perfect. Always
  ship an identity LUT first as a self-test — "uncheck sRGB" is HDRP guidance and silently
  mis-grades everything in URP.
- **`ThermalErosion`'s talus is 30.96°, set 2° BELOW the 33° rock paint onset**, so it slumps
  exactly the faces that would have become crags. Beat it with amplitude, not by lowering
  thresholds (the user explicitly declined the "boosted" option).
- **`Ridged()` squares its output**, which pushes most of the field into troughs and leaves crests
  sparse. The rim's `A/λ = 0.132` is right for a 2500 m range but needs roughly doubling at hill
  scale — 800 m / 105 m moved the pump band only 17.1 → 19.0%; 600 m / 156 m got it to 31.2%.
- **Displacement is strictly linear in splat share**, plus an unaccounted **+8 m bulk lift**
  (the rock depth map means 0.575, not the 0.5 the centred formula assumes) — painted rock rises.
- **`GroundProbe.SampleNormal` averages over 0.7 m, narrower than the 2 m post spacing**, so
  single-post spikes are felt as catches, not smoothed. That is why the displacement field is now
  blurred (separable 1-2-1 ×2) before it reaches the heightmap.
- **Bowl circularity costs ski surface.** Pulling hills back to r=1126–1597 m so the wall reads as
  a circle dropped the pump band 29.9% → 22.2%; amplitude only bought back ~1 point because the
  binding constraint is **area, not height**. One line to revert: `HillMask`'s interior term,
  `Smooth(0.55, 0.78)` → `Smooth(0.75, 1.0)`.
- **Run the control before blaming your change.** A 0-droplet erosion run reproducing the same
  "regression" is what proved re-forging was the cause, not the erosion.
