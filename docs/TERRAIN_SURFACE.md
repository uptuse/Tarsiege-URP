# Terrain surface: rock, cliffs and the whole world

How Tarsiege gets surface relief, and how to reproduce or change it.

Status: working, **not tuned**. Rock amplitude is a diagnostic value and frame time
has never been measured — and the parallax pass below adds per-pixel cost to the largest
surface in frame. See [Open questions](#open-questions).

---

## The idea

A tiling material already describes its own surface at every scale: the **depth map**
holds metres, the **normal map** holds centimetres, the **albedo** holds colour. Drive
the heightmap from that same depth map and the ground agrees with the paint by
construction — instead of being an unrelated noise field the texture happens to sit on.

That is the whole technique. Everything below is consequence.

## Two mechanisms, split at 4 metres

There is one hard number behind the whole design: **the heightmap has a post every 2 m**,
so nothing finer than roughly 4 m can exist as geometry at any amplitude. Relief therefore
comes from two separate places, and knowing which one you are changing matters:

| | Macro, >4 m | Micro, <4 m |
|---|---|---|
| Where | `TerrainSurfaceForge` — offline, C#, editor | `Tarsiege/TerrainTriplanar` — per-pixel, runtime |
| Writes | `TerrainData.SetHeights` | nothing; shifts a UV |
| **Collision** | **YES — this is the surface you ski on** | **No. Cannot be.** |
| Cost | forge time, 243 MB asset | GPU, every terrain pixel in the fade band |

**The macro pass is not visual-only and never was.** `SceneForge` puts a `TerrainCollider`
on the same `TerrainData` that `TerrainSurfaceForge` writes, and `GroundProbe` spherecasts
against it. Every cliff facet is physical. Changing `LayerAmplitude` changes how skiing
plays, and `PlayerMotor` is tuned around heightfield triangle seams — treat it as a
gameplay change, not a lighting one.

The micro pass is the opposite: it moves no vertex and writes no height, so skiing is
bit-identical with it on or off. That is why close-range facets live there.

---

## Pipeline

All of it runs inside `TerrainForge.Run()`. Order is load-bearing:

```
BuildHeightmap → ThermalErosion → CreateTerrainData → SetHeights
  ↓
PaintSplats                    ← pass 1: tells the surface pass which material is where
  ↓
TerrainSurfaceForge.Run        ← displaces heights, returns a cavity field
  ↓
PaintSplats                    ← pass 2: slopes changed, so the paint must be re-derived
TerrainSurfaceForge.BiasSplat  ← vegetation into hollows, rock onto ridges
  ↓
TerrainSurfaceForge.BakeOcclusion → Assets/Settings/TarsiegeTerrainAO.png
  ↓
PaintDetails → WriteRockScatter
  ↓
MaterialForge.CreateTerrainTriplanar   ← chained at the TAIL, see below
```

**The material is re-derived at the tail of `ForgeTerrain`.** `ForgeMaterials` runs *before*
`ForgeTerrain` in the canonical chain, so the terrain material would otherwise always trail
one forge behind — missing the AO map this run just baked, and carrying a `_TriplanarScale`
from the previous layer table. The documented workaround used to be "remember to run
`ForgeMaterials` again afterwards", which is exactly the manual step that gets forgotten.
It is chained inside `TerrainForge.Run`, not in `Pipeline.cs`, because `PipelineSteps`
bypasses `Pipeline` entirely.

**Why splats are painted twice.** The surface pass needs a painted map to know which
material is where. But displacing changes the slopes the paint is derived from. Paint,
displace, re-derive. `PaintSplats` builds a fresh map each call, so the second pass
replaces rather than accumulates.

### Reproducing

```bash
python3 Tools/terrain/disp_coverage.py && Tools/forge.sh --force ForgeTerrain ForgeScene
```

Check depth-map coverage first — a missing `_disp.png` is silent, and forging without it
just bakes a flat map you then have to diagnose. Never hand-write a `-batchmode
-executeMethod` incantation; `Tools/forge.sh` is dependency-aware and runs N steps in one
boot, `Tools/unity-batch.sh <Step>` is the single-step wrapper. Both need the editor closed
(batch mode takes the project lock) and the editor lease held.

`--force` matters: dirty-tracking keys off the input globs in `Tools/forge-graph.tsv`, so
changing a forge's *behaviour* without touching a declared input skips the step as clean and
reports a false pass.

`ForgeMaterials` no longer needs a second run — `ForgeTerrain` re-derives the terrain
material at its tail.

Deterministic: seed 1337. Same inputs give the same terrain every time.

---

## The three outputs

### 1. Displacement — `TerrainSurfaceForge.Run`

For every heightmap point, sum each layer's depth map weighted by that layer's **splat
share**, centred on zero so ground moves both up and down.

```csharp
LayerAmplitude = { 1.2f, 2.0f, 62f, 2.5f }   // forest, grass macro, ROCK, mud-scree
ScaleRatios    = { 1.0f, 0.42f, 1.9f }       // each layer's tile size × these
ScaleWeights   = { 0.50f, 0.30f, 0.20f }
```

**Splat weighting replaced a slope gate**, and it is strictly better: the splat already
knows rock lives on cliffs and grass on flats, so each layer's displacement lands exactly
where that material is painted. No slope check needed.

It also costs amplitude — rock is rarely 100% of a mix, usually 0.6–0.8 — which is why
rock reads 62 here but was 40 under the old gate. Same visual result.

**Three scales, not one.** A single 112 m tile repeats visibly across a 250 m cliff.
Three patterns at different rates don't realign for a very long way.

**Mip selection is mandatory.** Sampling a small tile on a 2 m grid steps hundreds of
texels per point and aliases into noise. `PickMip` picks the smallest mip whose texels
are no finer than a terrain sample.

**Bases are protected.** `SiteProtectRadius` 190 m + 90 m feather around SiteA/SiteB.
SceneForge seats buildings on the terrain afterwards; an undulating plateau puts a base
hall on a slope.

### 2. Splat bias — `TerrainSurfaceForge.BiasSplat`

Green layers gain weight where the surface is concave; rock and scree gain on ridges.
`SplatBiasStrength` 0.35, `HollowLayers {0,1}`, `RidgeLayers {2,3}`.

This is how "grass in the crevices" is expressed, and it is worth doing in the splat
regardless of what geometry stands on top of it.

**Geometry grass is back** — that line used to say it was disabled. `PaintDetails` paints
three detail layers (dry straw, green valley, a sparse oversized far ring) for ~2.29 M
instances over 4 m cells at `MaxPerCell = 8`.

⚠ **The per-cell count must stay over-dispersed.** `cover × field × MaxPerCell` lands near
2.2 across most of the meadow, and stochastically rounding 2.2 always gives 2 or 3 — a point
process that regular *is* a grid, and it showed up as rows of shrubs marching across every
hillside. The fix is distributional, not a density change: a per-cell `Exp(1)` multiplier
(mean exactly 1, so every calibrated density and the instance total survive) faded to 1 as
the cell approaches its ceiling. That fade is load-bearing — a multiplicative burst on a cell
already at `MaxPerCell` has to overshoot half the time, and clamping there threw away **19%
of all instances**, precisely in the clump cores. 4 m cells cannot express finer structure
any other way; raising `DRes` doubles the detail maps on an asset already at 783 MB.

### Which material goes where — `TerrainForge.PaintSplats`

Displacement is weighted by splat share, so the paint decides where shape lands. The paint
itself is slope, curvature, aspect, distance-to-valley, distance-to-site, two FBM fields —
and a **geological province field**, which is what supplies large-scale variety.

**Elevation does not weight the splat, deliberately.** It used to: base cover thinned with
height and the macro layer's weight rose with it. That paints the same material at the same
height all the way around every hill — contour stripes, a snowline without snow — and it was
the single biggest reason the world read as repetitive.

FBM alone is not the replacement either; it produces soft blobs. Real geology changes in
**regions with definite boundaries**, so provinces are a cellular field: ~700 m cells, jitter
from the existing `Hash01`, parameters interpolated between the two nearest cells so crossing
a border is gradual with no separate feather pass. The lookup is domain-warped ±180 m, or the
edges read as recognizably Voronoi — straight segments meeting at vertices.

Each province carries a rock / worn / macro bias in −1..+1. A rocky province breaks into
cliff at a shallower angle than a vegetated one (`rockEdge` is *subtracted* from the slope
thresholds), sheds more scree, and carries thinner cover.

### 3. Baked occlusion — `TerrainSurfaceForge.BakeOcclusion`

Horizon sampling: from each point, look out in 8 directions and record how high the land
rises. Writes `Assets/Settings/TarsiegeTerrainAO.png` (1024², single channel, linear).

```csharp
AoResolution = 1024;  AoDirections = 8;  AoSteps = 12;
AoReachMetres = 35f;  AoStrength = 0.3f;
```

**Keep the reach short.** A first pass used 90 m at 0.75 strength; inside a cliff bowl
every point saw rising land in most directions and the whole face went muddy. Long-range
darkening also duplicates work the sun already does with real shadows. This wants to
catch gullies and the foot of a wall, nothing bigger.

---

## The shader — `Tarsiege/TerrainTriplanar`

A fork of URP's `TerrainLit` in `Assets/Shaders/Terrain/`, three files. Two changes:

**Triplanar rock.** Terrain UVs are a top-down projection of world XZ, so on a vertical
face the UV barely advances and the texture smears into vertical streaks. On steep ground
the rock layer (index 2) is sampled projected on all three world planes and blended by
the face normal. Only layer 2 — it is what gets painted on cliffs, and doing all four
would quadruple the sample count for surfaces that are never steep.

**Baked occlusion.** One texture read with the main terrain UV, multiplied into occlusion.

**Per-pixel parallax** (`_TARSIEGE_PARALLAX`). Ray-marches the surface height — the mask map's
B channel, i.e. the same `_disp.png` the offline pass uses — and shifts the sampling position
along the view ray before any layer is read. This is where close-range facets come from, since
the 2 m heightmap cannot hold them.

⚠ **It marches in two different spaces, one per sampling path, and that is not cosmetic.** The
layer-array path derives every layer UV from `positionWS`, so the offset is a **world-XZ
displacement in metres** there; the four-texture fallback offsets a **terrain UV**. Getting this
wrong is silent: the pass spent several commits writing its offset into `IN.uvSplat01/23`, which
only the four-texture branches read, so from the moment `_TARSIEGE_LAYER_ARRAY` was enabled the
whole march was dead code, the compiler deleted it, and close-range facets vanished **at no cost
and with no error**. `MaterialForge` derives `_ParallaxAmplitude` (terrain UV) and
`_ParallaxDepthMetres` (metres) from one constant so they cannot drift.

**It marches ONE slice — the dominant role's — not four.** The four-mask blend predates the role
index: there was no per-pixel notion of which material's relief a pixel shows. There is now, so
the march follows it, which is the 4× fetch cut named under *Cost dial* below. The cost is a seam
wherever dominance flips (the offset jumps by up to the full amplitude across a static world-space
line); picking stochastically instead would trade that for per-pixel noise in a shading term with
no TAA to resolve it.

Three things worth knowing before touching it:

- **The tangent frame is exact**, unlike the swizzle that sank triplanar normals. Terrain
  UVs parameterise a heightfield over world XZ, and for `h(x,z)` the normal is proportional
  to `(-dh/dx, 1, -dh/dz)` — so both tangents fall straight out of the normal, with no
  per-vertex tangent needed.
- **It fades out as the ground steepens**, handing off to triplanar. That parameterisation
  degenerates as `ny → 0`, which is exactly the band triplanar covers, so the two do not
  fight over the same pixels. Cliffs keep displacement + triplanar; the ground gets parallax.
- **The distance fade is load-bearing, not a nicety.** `basemapDistance` is 4000, so there
  is no cheap distant path anywhere on this map and every visible terrain pixel would
  otherwise pay for the march. Default band is 35 → 70 m.

| property | default | note |
|---|---|---|
| `_ParallaxAmplitude` | `0.45 / 4096` | depth in TERRAIN UV = metres ÷ terrain size. Four-texture path only. **float, not half** — 1.2e-4 quantises visibly in half |
| `_ParallaxDepthMetres` | `0.45` | the same depth in metres. Layer-array path — the shipped one |
| `_ParallaxMinSteps` / `MaxSteps` | 4 / 12 | fewer looking down, more at grazing angles |
| `_ParallaxFadeStart` / `End` | 35 / 70 m | shorten before reaching for anything else if it is slow |

Cost dial, in order: the march is now **one** mask-array fetch per step (the dominant slice), so
the step count is what is left to cut, then the fade. Widening it back to all four layers is the
thing NOT to do — that was the pre-array design and it is what the 5–16% figure below measured.

Material defaults (`MaterialForge.CreateTerrainTriplanar`):

| property | value | note |
|---|---|---|
| `_TriplanarScale` | `1/112` | **must match** the rock TerrainLayer's tileSize |
| `_TriplanarStrength` | 1.0 | |
| `_TriplanarSlopeStart` / `End` | 0.25 / 0.55 | where world-projection fades in |
| `_TriplanarSharpness` | 5.0 | plane blend hardness |

Shipped as a **separate** material from `M_Terrain`. `SceneForge` prefers it but checks
`ShaderUtil.ShaderHasError` first — a shader that fails to compile still produces a
perfectly valid material asset, and assigning it renders all 4 km of terrain magenta.

**Normals are NOT triplanar.** See rejected approaches.

### Diagnosing shader errors

Batch mode reports only `All subshaders removed`, which is useless, and it also emits
that warning spuriously when running without a graphics device. Use:

```bash
Unity -batchmode -quit -projectPath . -executeMethod Tarsiege.EditorBuild.Pipeline.ReportShaderErrors
```

That dumps `ShaderUtil.GetShaderMessages` for everything under `Assets/Shaders`.

---

## Hard limit

**The heightmap has a point every 2 m** (2049 across 4096 m). Nothing finer than roughly
4 m can exist as shape, at any amplitude. Close-range rock detail is the normal map's
job, not this pass's.

An attempt at 13 m and 31 m bump sizes proved it: those resolved to 4×4 and 8×8 pixels of
source data — no information — while still consuming half the height budget, so the
result came out **flatter** than larger sizes despite a higher amplitude ceiling.

Raising the heightmap to 4097 (1 m) is the only way to get finer geometry. That is 4× the
heightmap data and more terrain rendering work, and it has not been costed.

---

## The material palette — roles, clusters, and the layer array

**Unity's terrain shader binds four materials. This map has twenty-one.** How that works, and
which parts are load-bearing.

### Roles, not materials

The four splat channels are **roles**, not materials: base cover · dry soil · cliff face · worn
ground. A separate **role index map** says *which material fills each role* at each texel.

This framing is the whole reason the change was cheap. `PaintSplats`' placement rules,
`PaintDetails`' grass gate (which reads `splat[,,0]` as base cover) and `TerrainSurfaceForge`'s
four per-role displacement amplitudes all keep working untouched — none of them ever meant
"material 0", they meant "role 0". `TerrainData.terrainLayers` also stays at exactly **4**, so
Unity never switches to its stock add-pass (`Dependency "AddPassShader"`), which would render the
terrain a second time.

The alternative — MicroSplat-style "top 4 of N by weight" — would have broken every one of those
consumers. Two independent adversarial reviews flagged it before any code was written.

### Why it is not slower

The stock shader already samples **all four** layers at every pixel — 12 fetches — even where
three weights are zero. Sampling four slices of a `Texture2DArray` costs the same. You are not
adding work, you are choosing which four. Measured cost is ~+5% (see *Frame time* above).

### Clusters kill the repeat

Inside one role, several materials of the **same family** are selected by a noise field at
310/254/437/188 m — scales deliberately non-harmonic and unrelated to any tile size
(26/38/112/90 m). A cluster field sharing a period with the texture it selects trades one visible
pattern for a worse one.

This is why the palette carries four rocky-ground variants and a *yellow* cliff rather than six
more distinct families: same-family variety is the raw material for anti-tiling, and distinct
families cannot do that job.

### Four things that are load-bearing

1. **The index map must be POINT-sampled, uncompressed, unmipped.** These are indices. Bilinear
   invents material 7 between 6 and 8; block compression corrupts them; a mip averages distinct
   materials into one that does not exist.
2. **Therefore boundaries are hard, and must be blended in the SHADER.** Dithering the selection
   at bake time only moves the seam. `TarsiegeRoleSlices` jitters the *lookup UV* per pixel with a
   world-space hash, so neighbouring pixels near a boundary pick different materials and the seam
   becomes a stipple that reads as a gradient. Costs a hash, no extra fetch. World-space, not
   screen-space: there is no TAA here to resolve a crawling pattern. `_TarsiegeIndexBlend = 0`
   restores the blocky patches, which is the useful A/B.
3. **Sample with explicit gradients.** Neighbouring pixels can select slices with *different tile
   sizes*, so the UV jumps and hardware `ddx/ddy` spike — the sampler drops to a far mip and the
   ground smears along every boundary. `SampleSliceGrad` scales `ddx(positionWS)` (smooth
   regardless of what each pixel picked) by this pixel's own 1/tile.
4. **The triplanar cliff sample must follow the selected cliff material**, not `_Splat2`, or steep
   faces show the original rock while the flat ground around them changes. `_TriplanarScale` stays
   derived from `rock_face_03`'s 112 m tile, which is why slice 17 is tiled at 110 m.

### Two traps that cost real time here

Both are the same shape — **bind data that was never declared, get defaults, get no warning**:

- `Material.SetVectorArray` does **not** serialize into a material asset. Values survive in memory
  and read back as zeros on load.
- A texture that is not declared in the shader's `Properties` block **cannot** be serialized onto
  a material. `Material.SetTexture` silently no-ops and the sampler falls back to its default.

Both render as flat average colour with **no shader error and no magenta**, which is
indistinguishable at a glance from "the UVs are wrong". Verify a terrain change by looking at
pixels; "it compiled" proves nothing here.

### Where it lives

| Piece | Where |
|---|---|
| Palette, tile sizes, array packing | `TerrainLayerArrayForge` (step `ForgeTerrainArrays`) |
| Role clusters + altitude rules, index bake | `TerrainForge.RoleClusters`, `PaintRoleMaterialIndices` |
| Binding + keyword | `MaterialForge.BindLayerArrays` |
| Sampling | `TarsiegeTerrainPasses.hlsl`, behind `_TARSIEGE_LAYER_ARRAY` |

Slice order **is** the material index written into the map, so `Palette` is append-only in spirit:
reordering it silently repaints the terrain. `ForgeTerrainArrays` must run before `ForgeTerrain`.

The arrays are ~280 MB on the GPU and gitignored — rebuilt from sources that are themselves
gitignored and refetched.

### Within-material repeat — the tile warp and the macro field

Clusters break the pattern *between* regions. A material still tiles at its own size wherever it
is selected — `rock_face_03` every 112 m, `dirt_floor` every 38 m — and on open ground that reads
as a lattice of identical squares that no amount of material variety fixes. Two mechanisms
attack it, both essentially free:

**The tile warp** (`_TarsiegeTileWarp`, 10 m) displaces the sampling position by a smooth
long-wavelength field (363/690/400/587 m) before the per-slice scale is applied. Within one tile
that is very nearly a translation, so nothing distorts visibly; across many tiles it accumulates
past a full tile and the rows stop lining up. Amplitude is bounded by the **stretch** it implies,
not by taste: the steepest term is `amplitude × 0.0173 rad/m`, so 10 m is ≤17% local stretch —
about a quarter of a mip, which is why `SampleSliceGrad`'s derivatives deliberately ignore it.
ALU only, no fetch. `0` restores the straight grid, which is the useful A/B.

**The macro field** (`_TarsiegeMacroStrength`, 0.22) is baked into the occlusion map's **B**
channel by `TerrainSurfaceForge.BakeOcclusion` and multiplies albedo — the third rider on a
texture the shader already samples, after AO (R) and wetness (G), so it costs nothing at the
sampler. What makes a repeat legible at range is recognising the same light and dark blotches
over and over; a field that *cannot* repeat, because it is one baked map across the whole 4096 m,
modulates them apart. Four octaves at 287/131/57/23 m — non-harmonic with the tiles, the cluster
scales and each other; the 16 m floor is set by the map's 4 m texels, not by taste.

⚠ That channel is **centred on 0.5**, so a map baked before it existed (B = 0) reads as
"darken by the full strength", not as neutral. `MaterialForge` therefore only sets a non-zero
strength when it has an occlusion map to attach, and the shader default is `0`. `ForgeTerrain`
chains the material re-derive at its tail, so bake and strength move together; a bare
`ForgeMaterials` against a pre-macro map is the one way to desync them.

**Still open:** the warp bends the lattice and the macro field breaks its signature, but neither
removes the repeat — the same texels still recur every tile. Stochastic (hex-grid) sampling is
the only thing that actually removes it, and it costs 3× the fetches on every layer.

---

## Rejected approaches

Both are still in the repo, intact and uncalled, because a height field cannot do
overhangs and these are the fallbacks if that ever matters.

**Mesh ribbons** — `CliffRibbonForge.Build`. Placed 438 Poly Haven scans along contour
chains. Retired because it bought silhouette only where meshes stood, cost draw calls,
and added 252 MB to the build. Re-enable by uncommenting the call in `TerrainForge`.

**Contour-course sculpting** — `CliffRibbonForge.Sculpt`. Cut stepped terraces into the
heightmap along the same chains. Retired because evenly spaced benches read as an
**open-pit quarry**, not a cliff.

**Rock-only roughing** — `CliffRoughForge`. The direct ancestor of `TerrainSurfaceForge`:
same idea, rock layer only, slope-gated. Superseded.

**Triplanar normals** — attempted, reverted. World-space normals were combined with a
whiteout blend and returned to tangent space by swizzling components. That is not a valid
transform. Every steep pixel got a wrong normal, lighting went dark and flat, and the
cliff looked worse than the stock shader. Doing it properly needs the terrain's actual
tangent frame plumbed into `SplatmapMix`.

---

## Gotchas

**A layer with no `_disp.png` fails silently, and it has happened twice.** Nothing errors:
`GetOrBakeTerrainMask` substitutes diffuse luminance into the mask's height channel and
`TerrainSurfaceForge` contributes no shape for that layer. The forge reports OK and the map
is quietly flat.

```bash
python3 Tools/terrain/disp_coverage.py      # 0 pass · 1 fail · 2 could-not-run
```

Run it *before* a forge — it is a filesystem pre-flight and needs no Unity. Pass `--log` to
additionally assert a run reached `[TerrainSurface] Displaced from N/N`. Anything less than
N/N and the premise is not under test. Fix by adding the slug to `AssetFetcher.TerrainSlugs`
and running `Pipeline.FetchAssets`.

**Two texture roots, resolved per FILE.** Layers were historically built from
`Assets/ThirdParty/Textures/Terrain/` while `AssetFetcher` wrote to
`Assets/Textures/Terrain/`, and resolving the *folder* once meant three of four layers took
the luminance fallback above — their colour was under one root and their depth under the
other. All three consumers now go through `TerrainTextures.Resolve(slug, suffix)`, which
searches both roots for each file independently. Do not reintroduce a folder-level lookup.

**Textures are gitignored.** Both roots are excluded (re-fetchable, ~2.8 GB), as is
`TarsiegeTerrain.asset` (179 MB, rewritten every forge). A fresh clone needs fetch +
forge before the scene is usable.

---

## Open questions

**Frame time is unmeasured.** Since the last real reading — 40 FPS / 26.0 ms / gpu
26.1 ms, taken in-game facing the cliff — this has added triplanar sampling, four-layer
displacement, a splat bias pass, and a per-pixel occlusion lookup across the whole
terrain. Nobody has re-measured. Read the in-game HUD at that same cliff; a headless
benchmark measures the spawn point instead, which is not the interesting case.

If it is slow, the cheap A/B is: swap the terrain to stock `M_Terrain`, rebuild, re-read.
Same geometry, no triplanar, no AO — the gap is exactly the shader cost, which separates
"shader too expensive" from "craggy geometry too expensive".

**Parallax frame cost — MEASURED 2026-08-13, on the PRE-ARRAY four-mask march. 5–16% of frame
on terrain-facing views, about 4–8 ms.** ⚠ Do not quote this as the current cost: it measured a
march that samples four mask maps per step, on the four-texture path, and it was taken before the
layer array shipped. The array made that march dead code (see *The shader* above); restoring it as
a one-slice world-space march measured **+5 to +6.5% on near-ground views** against a same-session
control (2026-08-14, `phase6-control-head` vs `phase8-grass-clumped`, `night_sky` corrected).
Run-to-run spread on this harness is ±3–5%, so two distant bookmarks came out *faster* than the
control arm — treat anything inside that band as noise, not as a saving.

Per-bookmark, GPU-synced, at 2560×1440, `_TARSIEGE_PARALLAX` on vs off (off also pinned fade 0 /
steps 2 so the march cannot run):

| bookmark | on | off | Δ |
|---|---|---|---|
| `night_sky` (least terrain — **control**) | 22.52 | 22.27 | −0.2% |
| `weapon_pov` | 47.20 | 39.53 | −16.2% |
| `turret_hero` | 49.78 | 42.25 | −15.1% |
| `primary_route` | 47.30 | 41.53 | −12.2% |
| `thirdperson` | 56.87 | 50.94 | −10.4% |
| `landmark` | 48.56 | 44.11 | −9.2% |
| `base_wide` | 53.91 | 49.86 | −7.5% |
| `vista` | 47.20 | 44.81 | −5.1% |

The control matters: the frame with the least terrain does not move, so the deltas are
parallax and not drift.

⚠ **The old `warmup_ms_per_frame` number in `Screenshots/visual_regression.csv` was never
a frame time.** It timed a bare `cam.Render()` loop, which queues and returns, so it
measured CPU submit and was blind to the GPU — it reported 0.8–2.5 ms at 2560×1440, and a
FULL parallax disable moved it by noise (vista 2.0→1.8, base_closeup 2.2→**2.4**). The
column is now `gpu_synced_ms_per_frame` and the loop forces a 1×1 readback per frame so the
pipeline drains. **Do not plot the two series together.**

These are editor-camera numbers — no gameplay, no UI, fixed camera — so treat them as a
REPEATABLE RELATIVE instrument for "did this change cost us?", not as the in-game figure.
The in-game HUD at the cliff is still the number to quote for absolute performance.

**Rock amplitude 62 is not a settled value.** It was reached by cranking to an absurd
setting to prove the mechanism was working at all, then partially backing off. It has
never been judged on foot, and craggy terrain changes how skiing plays. It is now also a
candidate to come *down*: parallax carries the close-range read that 62 was compensating
for, and every metre of it is collision.

**Ground-layer amplitudes are still at their pre-swap values** (1.2 / 2.0 / 2.5 m), chosen
when those layers were grass and mud. With mossy rock painted there they are candidates to
rise — but each step changes the ski surface, so raise incrementally and re-test.

**Ground layers are unjudged.** Forest floor, grass macro and mud displace at 1.2–2.5 m,
which is invisible from any distance. Only a walk will show whether they help.
